import { roundEven } from './fixed-math.mjs';
import { pause } from './yield-slice.mjs';
import { LoudnessMeter } from './lufs-core.mjs';
import { limiterAudio } from './clientside-limiter.mjs';
import { floatAll, step16 } from './float-all.mjs';
import { mathOf, dbToLinear } from './sample-math.mjs';
const number = (value, fallback) => {
  const parsed = Number.parseFloat(String(value ?? '').replace(/dBFS|LUFS|dB/gi, '').trim());
  return Number.isFinite(parsed) ? parsed : fallback;
};

/**
 * The gain in dB that normalize applies to a sound, like the server (ExtraNormalize.cs): to a peak, or to an integrated loudness (BS.1770, lufs-core.mjs, never past -0.1 dBFS),
 * limited to -60 dB and `max_gain`; with `limit on` (loudness mode) the peak does not stop the gain, a limiter follows it. Returns { gainDb, peakDb, lufs, stop }
 * (lufs is null in peak mode or when the sound is too short or silent; gainDb is 0 for silence; stop is 'peak', 'max_gain' or null).
 */
export async function normalizeGain(audio, params, signal) {
  let maxPeak = 0;
  for (const channel of audio.channels) for (let start = 0; start < channel.length; start += 65536) {
    signal?.throwIfAborted();
    for (let i = start; i < Math.min(channel.length, start + 65536); i++) maxPeak = Math.max(maxPeak, Math.abs(channel[i]));
    await pause();
  }
  if (maxPeak === 0) return { gainDb: 0, peakDb: -Infinity, lufs: null };
  const m = mathOf(params), peakDb = 20 * m.log10(maxPeak);   // the block's maths (#2515)
  let gainDb, lufs = null, stop = null;
  if ((params.mode || 'peak') === 'loudness') {
    const channels = audio.channels.slice(0, 2), meter = new LoudnessMeter(audio.sampleRate, channels.length, m);
    // the server needs one block (400 ms) of sound to measure; a shorter sound is left at its level
    if (channels[0].length >= Math.floor(audio.sampleRate * 400 / 1000)) {
      for (let start = 0; start < channels[0].length; start += 65536) { signal?.throwIfAborted(); meter.process(channels, start, Math.min(channels[0].length, start + 65536)); await pause(); }
      const value = meter.integrated();
      lufs = Number.isFinite(value) ? value : null;
    }
    gainDb = lufs === null ? 0 : number(params.loudness, -18) - lufs;
    if (params.limit !== 'on' && gainDb > -0.1 - peakDb) { gainDb = -0.1 - peakDb; stop = 'peak'; }
  } else gainDb = number(params.peak, -1) - peakDb;
  const maxGain = number(params.max_gain, 48);
  if (gainDb > maxGain) stop = 'max_gain';
  return { gainDb: Math.max(-60, Math.min(maxGain, gainDb)), peakDb, lufs, stop };
}

/** The loudness of a sound in LUFS, or null when it is shorter than one block. */
function loudnessOf(audio, m) {
  const channels = audio.channels.slice(0, 2), meter = new LoudnessMeter(audio.sampleRate, channels.length, m);
  if (channels[0].length < Math.floor(audio.sampleRate * 400 / 1000)) return null;
  meter.process(channels, 0, channels[0].length);
  const value = meter.integrated();
  return Number.isFinite(value) ? value : null;
}

/**
 * `limit on`, in the integers of the server (ExtraNormalize.Limited): the gain on the 16-bit values, the look-ahead limiter of the server (LimiterCore, ceiling -0.1 dBFS,
 * 100 ms release, 5 ms look-ahead as the master; its output is floored to whole values as the server does) and a clip to 16 bit. The gain is corrected by what is still
 * missing, up to four times, until the result is within 0.05 LU of the target or max_gain stops it.
 */
async function normalizeLimited(audio, params, gainDb, signal) {
  const target = number(params.loudness, -18), maxGain = number(params.max_gain, 48), settings = { ceiling: '-0.1', release: '100', lookahead: '5' }, m = mathOf(params);
  const ints = audio.channels.map((channel) => Float64Array.from(channel, (v) => step16(v * 32768)));
  let out = audio;
  for (let round = 0; round < 5; round++) {
    const g = dbToLinear(gainDb, m), scaled = { sampleRate: audio.sampleRate, channels: ints.map((channel) => Float64Array.from(channel, (v) => (floatAll() ? v * g : roundEven(v * g)) / 32768)) };
    const limited = await limiterAudio(scaled, settings, signal, null, 120, 1, {}, true);
    const keep = (v) => (floatAll() ? v : Math.max(-32768, Math.min(32767, Math.floor(v * 32768))) / 32768);
    out = { sampleRate: audio.sampleRate, channels: limited.channels.map((channel) => Float32Array.from(channel, keep)) };
    const now = loudnessOf(out, m), missing = now === null ? 0 : target - now;
    if (round === 4 || Math.abs(missing) < 0.05 || (missing > 0 && gainDb >= maxGain)) break;
    gainDb = Math.max(-60, Math.min(maxGain, gainDb + missing));
  }
  return out;
}

/** Applies AMPLE normalization locally: to a peak or to an integrated loudness (the same gain as the server's). */
export async function normalizeAudio(audio, params, signal) {
  if (params.enabled === 'off') return audio;
  const { gainDb, peakDb, lufs } = await normalizeGain(audio, params, signal);
  if (peakDb === -Infinity) return audio;
  if ((params.mode || 'peak') === 'loudness' && params.limit === 'on' && lufs !== null) return normalizeLimited(audio, params, gainDb, signal);
  const gain = dbToLinear(gainDb, mathOf(params)), channels = [];
  for (const source of audio.channels) {
    const output = new Float32Array(source.length);
    for (let start = 0; start < source.length; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(source.length, start + 65536);
      for (let i = start; i < end; i++) output[i] = Math.max(-1, Math.min(1, source[i] * gain));
      await pause();
    }
    channels.push(output);
  }
  return { sampleRate: audio.sampleRate, channels };
}
