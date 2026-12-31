import { limiterAudio } from './clientside-limiter.mjs';
import { pause } from './yield-slice.mjs';
import { serverDb } from './server-int.mjs';
import { audibleLanes, balanceGains, panValue, roundedDb } from './live-mixer.mjs';
import { barBeats } from './meter.mjs';
import { faderGain, gainQ15Wide, volumeCurve } from './volume-auto.mjs';
import { exp10 } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)
import { gainFromCentiDb, hundredths } from './fixed-math.mjs';
import { panGainsQ15 } from './live-pan-auto.mjs';
import { floatMaster, floatMasterRender } from './float-take.mjs';
import { truePeaksOfFrames } from './true-peak.mjs';
import { floatAll } from './float-all.mjs';
import { cutTail } from './master-tail.mjs';
import { LISTED_INPUTS, channelCurves, channelList, panMoves, sendLevel } from './mix-channels.mjs';

/** The lanes to look at for mutes and solos: the 16 of the template, or more when an input is on a later lane. */
const lanesOf = (inputs) => inputs.reduce((most, item) => Math.max(most, item.index + 1), LISTED_INPUTS);
const gain = (text, fallback) => {
  const value = Number.parseInt(String(text ?? '').replace(/dB/gi, '').trim(), 10);
  return Number.isFinite(value) ? Math.max(-60, Math.min(48, value)) : fallback;
};
const linear = (db) => exp10(db / 20);
/**
 * The fader of a bus or mixer (twin of Renderers.Mixer.Faded): null when it is not written, sits at 100 % or the mix is muted; else a function of the sample
 * of the mix that takes the Q15 bus gain at that sample and gives it times the fader (fixed, or the knob at that song sample), as the build's integers.
 */
export function mixFader(options, sampleRate) {
  if (options.mute) return null;
  const timing = options.timing || { samplesPerBar: 1, firstBar: 1 };
  const fader = faderGain(options.fader, options['fader-curve'], timing.samplesPerBar, sampleRate, timing.firstBar);
  if (fader === null) return null;
  return typeof fader === 'number' ? (q15) => Math.trunc(q15 * fader / 32768) : (q15, i) => Math.trunc(q15 * fader(i) / 32768);
}
const softLimit = (value) => {
  const sign = Math.sign(value), magnitude = Math.abs(value), knee = 30000 / 32768;
  return sign * (magnitude > knee ? knee + ((magnitude - knee) * (1 - knee)) / (magnitude - knee + 1 - knee) : magnitude);
};

/**
 * The mix of an ample 2 song (twin of Mixer.FloatMix in Renderers.cs): each input times one factor (Q15 lane gain x Q15 pan scale / 2^30), summed in
 * doubles in the order of the inputs, the mono fold, times the bus gain, rounded to float; no soft knee (the master limits).
 */
function floatMixAudio(inputs, options, sampleRate, length, stereo) {
  const levels = channelList(options, 'gain'), pans = channelList(options, 'pan');   // gain2 and pan2 go before the items of the lists
  const audible = audibleLanes(options, lanesOf(inputs)), sum = new Float64Array(length), rightSum = stereo ? new Float64Array(length) : null;
  for (const { audio, index } of inputs) {
    const gain = audible[index] === false ? 0 : gainFromCentiDb(hundredths(levels[index] ?? '0', 0));
    const left = audio.channels[0], right = audio.channels[1] ?? left, n = Math.min(length, left.length);
    const moving = channelCurves(options, index + 1, options.timing || { samplesPerBar: 1, firstBar: 1 }, sampleRate);
    if (moving) {
      // the same factor as below, worked out at every sample (ChannelCurves in the build); a silent input stays silent
      const still = rightSum ? panGainsQ15(panValue(pans[index]), true) : null;
      for (let i = 0; i < n; i++) {
        const level = moving.gain && audible[index] !== false ? moving.gain(i) : gain;
        if (rightSum) {
          sum[i] += left[i] * ((moving.left ? moving.left(i) : still.left) * level / 1073741824);
          rightSum[i] += right[i] * ((moving.right ? moving.right(i) : still.right) * level / 1073741824);
        } else sum[i] += ((left[i] + right[i]) / 2) * (level / 32768);
      }
      continue;
    }
    if (rightSum) {
      const scale = panGainsQ15(panValue(pans[index]), true), leftFactor = scale.left * gain / 1073741824, rightFactor = scale.right * gain / 1073741824;
      for (let i = 0; i < n; i++) { sum[i] += left[i] * leftFactor; rightSum[i] += right[i] * rightFactor; }
    } else {
      const factor = gain / 32768;
      for (let i = 0; i < n; i++) sum[i] += ((left[i] + right[i]) / 2) * factor;
    }
  }
  const curve = options.mute || !options.timing ? null : volumeCurve(options.busGain, options.timing.samplesPerBar, sampleRate, options.timing.firstBar);
  const busGain = options.mute ? 0 : gainFromCentiDb(hundredths(options.busGain ?? '0', 0)), fader = mixFader(options, sampleRate);
  let folded = rightSum;
  if (rightSum && options.channels === 'mono') { for (let i = 0; i < length; i++) sum[i] = (sum[i] + rightSum[i]) / 2; folded = null; }
  // the bus gain per sample (Q15), times the fader when there is one (the build folds a fixed fader into the gain, a moving one per sample)
  const bus = fader ? (i) => fader(curve ? Math.round(curve(i) * 32768) : busGain, i) : (i) => (curve ? curve(i) * 32768 : busGain);
  const channels = (folded ? [sum, folded] : [sum]).map((side) => Float32Array.from(side, (v, i) => v * (bus(i) / 32768)));
  return { sampleRate, channels };
}

/** Mixes decoded mono/stereo buffers locally. Result is an approximate float mix, not a take (takes float: options.floatTakes, the float mix of the build). */
export async function mixAudioBuffers(inputs, options, signal) {
  if (!inputs.length) throw new Error('This mix has no enabled audio inputs.');
  const sampleRate = inputs[0].audio.sampleRate;
  if (inputs.some((item) => item.audio.sampleRate !== sampleRate)) throw new Error('Connected audio inputs use different sample rates and cannot be mixed locally yet.');
  // options.frames: the length the mix is made over at least (the song and the master's tail bars, MasterTail); the inputs are silent past their end
  const length = Math.max(options.frames || 0, ...inputs.map((item) => item.audio.channels[0].length));
  const levels = channelList(options, 'gain'), pans = channelList(options, 'pan');   // gain2 and pan2 go before the items of the lists
  // stereo as on the server: channels stereo, a stereo input, or a lane that is not in the centre
  const placed = panMoves(options) || pans.some((token) => panValue(token) !== 0);
  const stereo = options.channels === 'stereo' || options.channels !== 'mono' && (placed || inputs.some((item) => item.audio.channels.length > 1));
  if (options.floatTakes === true) {
    // a mono fold of a stereo mix: the server sums in stereo when any input is stereo or placed, then folds (channels mono)
    const sumStereo = placed || options.channels === 'stereo' || inputs.some((item) => item.audio.channels.length > 1);
    return floatMixAudio(inputs, options, sampleRate, length, sumStereo);
  }
  const count = stereo ? 2 : 1, channels = Array.from({ length: count }, () => new Float32Array(length));
  const audible = audibleLanes(options, lanesOf(inputs));   // mutes and solos of a mixer (a bus has none): silent inputs add nothing, as on the server
  for (let lane = 0; lane < inputs.length; lane++) {
    const { audio, index } = inputs[lane];
    if (audible[index] === false) continue;
    // the server rounds a lane gain to whole decibels (ReadRoundedDb: -10.44 is -10, 6dB is 6) and pans with its table (l, left, r, right, c or -32..32)
    const amount = linear(Math.max(-60, Math.min(48, roundedDb(levels[index]) ?? 0)));
    const { left: leftScale, right: rightScale } = balanceGains(panValue(pans[index]));
    const moving = channelCurves(options, index + 1, options.timing || { samplesPerBar: 1, firstBar: 1 }, sampleRate);
    for (let start = 0; start < length; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(length, start + 65536);
      for (let i = start; i < end; i++) {
        const left = audio.channels[0][i] || 0;
        const right = audio.channels[1]?.[i] ?? left;
        if (moving) {
          const level = moving.gain ? moving.gain(i) / 32768 : amount;
          if (stereo) {
            channels[0][i] += left * level * (moving.left ? moving.left(i) / 32768 : leftScale);
            channels[1][i] += right * level * (moving.right ? moving.right(i) / 32768 : rightScale);
          } else channels[0][i] += (left + right) * 0.5 * level;
        } else if (stereo) {
          channels[0][i] += left * amount * leftScale;
          channels[1][i] += right * amount * rightScale;
        } else channels[0][i] += (left + right) * 0.5 * amount;
      }
      await pause();
    }
  }
  // the gain of a bus as the build reads it (Decibels.Hundredths, GainFromCentiDb); a curve (auto, lfo, env, a fade) gives a gain per sample, read as a volume's
  // (options.timing: samplesPerBar and firstBar of the mix)
  const curve = options.mute || !options.timing ? null : volumeCurve(options.busGain, options.timing.samplesPerBar, sampleRate, options.timing.firstBar);
  const busGain = options.mute ? 0 : gainQ15Wide(serverDb(options.busGain, 0)) / 32768, fader = mixFader(options, sampleRate);
  const bus = fader ? (i) => fader(Math.round((curve ? curve(i) : busGain) * 32768), i) / 32768 : (i) => (curve ? curve(i) : busGain);
  for (const channel of channels) for (let start = 0; start < length; start += 65536) {
    signal?.throwIfAborted();
    const end = Math.min(length, start + 65536);
    for (let i = start; i < end; i++) channel[i] = softLimit(channel[i] * bus(i));
    await pause();
  }
  return { sampleRate, channels };
}

/**
 * ample 3 (twin of SendBus.RenderFloat): plain float sums, no limiter. A level is read in hundredths of a decibel (default -12 dB), kept to -60..+12 dB, and
 * -60 dB or lower sends nothing. The sums run in 32-bit floats as the build's do.
 */
async function floatSendBuffers(inputs, options, signal) {
  const length = Math.max(...inputs.map((item) => item.audio.channels[0].length));
  const sampleRate = inputs[0].audio.sampleRate;
  const stereo = inputs.some((item) => item.audio.channels.length > 1);
  const make = () => Array.from({ length: stereo ? 2 : 1 }, () => new Float32Array(length));
  const through = make(), send = make();
  for (const { audio, index } of inputs) {
    const now = sendLevel(options, index + 1, options.timing || { samplesPerBar: 1, firstBar: 1 }, sampleRate), moving = typeof now === 'function';   // level2 can follow a curve
    let level = moving ? 0 : Math.fround(now / 32768);
    for (let c = 0; c < through.length; c++) {
      const source = audio.channels[c] ?? audio.channels[0];
      for (let start = 0; start < source.length; start += 65536) {
        signal?.throwIfAborted();
        const end = Math.min(source.length, start + 65536);
        for (let i = start; i < end; i++) {
          if (moving) level = Math.fround(now(i) / 32768);
          through[c][i] = Math.fround(through[c][i] + source[i]);
          send[c][i] = Math.fround(send[c][i] + Math.fround(source[i] * level));
        }
        await pause();
      }
    }
  }
  return { through: { sampleRate, channels: through }, send: { sampleRate, channels: send } };
}

/** Builds both send outputs; through stays dry and send applies the per-lane levels. */
export async function sendAudioBuffers(inputs, options, signal) {
  if (options.floatTakes === true) return floatSendBuffers(inputs, options, signal);
  const through = await mixAudioBuffers(inputs, { channels: options.channels }, signal);
  const levels = channelList(options, 'level');
  const levelOf = (index) => { const now = sendLevel(options, index + 1, options.timing || { samplesPerBar: 1, firstBar: 1 }, inputs[0].audio.sampleRate);
    if (typeof now === 'function') return (i) => now(i) / 32768; const still = linear(gain(levels[index], -12)); return () => still; };
  const sendInputs = inputs.map(({ audio, index }) => ({ audio: {
    sampleRate: audio.sampleRate,
    channels: audio.channels.map((channel) => { const level = levelOf(index); return Float32Array.from(channel, (sample, i) => sample * level(i)); }),
  }, index }));
  return { through, send: await mixAudioBuffers(sendInputs, { channels: options.channels }, signal) };
}

/** Whether a master says true-peak on (MasterTruePeak.IsOn): its ceiling holds the peaks between the samples too. */
export const masterHoldsTruePeak = (params) => String(params?.['true-peak'] ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim() === 'on';

/**
 * The 16-bit limiter of the master (AudioEffects.LimitAudio): 5 ms look-ahead, 100 ms release. With truePeak the level of every frame is its true peak, rounded up to a whole step; it
 * rings a little into the silence after the sound, so the limiter runs on that far and the result is cut again.
 */
export async function wholeMasterAudio(audio, ceiling, truePeak, signal) {
  const params = { ceiling, release: 100, lookahead: 5 };
  if (!truePeak) return limiterAudio(audio, params, signal);
  const length = audio.channels[0].length, after = Math.max(1, Math.trunc(5 * audio.sampleRate / 1000));
  const padded = audio.channels.map((channel) => { const copy = new Float32Array(length + after); copy.set(channel); return copy; });
  const key = truePeaksOfFrames(audio.channels, after).map((level) => Math.ceil(level * 32768) / 32768);
  const limited = await limiterAudio({ sampleRate: audio.sampleRate, channels: padded }, params, signal, { sampleRate: audio.sampleRate, channels: [key] });
  return { ...limited, channels: limited.channels.map((channel) => channel.slice(0, length)) };
}

/**
 * Limits before slicing, like the server master; target is a loudness reference only. takes float (options.floatTakes): the float limiter and one dithered rounding.
 * options.tailEnd: the first frame after the last bar of a master with its tail on (tailPlays); the limited audio is cut where it is quiet after it (MasterTail.Cut).
 */
export async function masterAudioBuffer(audio, options, tempo, signal) {
  if (options.enabled === 'off') return audio;
  const ceiling = Math.max(-12, Math.min(0, serverDb(options.limiter, -1)));
  const limited = options.floatTakes === true ? floatMasterAudio(audio, options, tempo) : await wholeMasterAudio(audio, ceiling, masterHoldsTruePeak(options), signal);
  let first = Math.max(1, Number.parseInt(options.slice_from, 10) || 1);
  let end = Number.parseInt(options.slice_to, 10) || Math.ceil(audio.channels[0].length / (audio.sampleRate * (barBeats() * 60) / tempo));
  if (end < first) throw new Error('The master slice ends before it starts.');
  const startSample = Math.min(audio.channels[0].length, Math.round((first - 1) * audio.sampleRate * (barBeats() * 60) / tempo));
  const endSample = Math.min(audio.channels[0].length, Math.round(end * audio.sampleRate * (barBeats() * 60) / tempo));
  const channels = limited.channels.map((channel) => channel.slice(startSample, endSample));
  const sliced = { sampleRate: audio.sampleRate, channels };
  return Number.isInteger(options.tailEnd) && startSample === 0 ? cutTail(sliced, options.tailEnd) : sliced;
}

// the master of an ample 2 song (FloatMaster.Render): ceiling as the build reads it (hundredths, -12 to 0 dB), seed 0 (the master is seed-free), the dither
// keyed by the frame of the song (options.firstBar, the first bar of the audio); the 16-bit result as floats for playback
function floatMasterAudio(audio, options, tempo) {
  const ceiling = Math.max(-1200, Math.min(0, hundredths(options.limiter ?? '-1', -100)));
  const samplesPerBar = Math.floor(audio.sampleRate * (barBeats() * 60) / tempo), firstFrame = ((options.firstBar ?? 1) - 1) * samplesPerBar;
  if (floatAll()) return { sampleRate: audio.sampleRate, channels: floatMasterRender(audio.channels, ceiling, audio.sampleRate, masterHoldsTruePeak(options)) };   // ample 3: the master keeps floats
  const rounded = floatMaster(audio.channels, ceiling, audio.sampleRate, 0, firstFrame, masterHoldsTruePeak(options));
  return { sampleRate: audio.sampleRate, channels: rounded.map((channel) => Float32Array.from(channel, (v) => v / 32768)) };
}
