import { pause } from './yield-slice.mjs';
import { LimiterCore } from './dynamics-core.mjs';
import { listensToKey } from './sound-words.mjs';
import { refuseRange } from './effect-sections.mjs';
import { limiterWithSections } from './clientside-limiter-two.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { barBeats } from './meter.mjs';

const samplesPerBarOf = (tempo, rate) => Math.floor(barBeats() * 60 * rate / Math.max(1, Number(tempo) || 120));

/** AMPLE linked-channel lookahead limiter; float math approximates its Q15 gain path (the core, dynamics-core.mjs, is the one the live worklet runs). */
/** `precise` keeps the channels in 64-bit floats (the normalize block with `limit on` needs the integer result of the server's limiter). */
export async function limiterAudio(audio, params, signal, keyAudio = null, tempo = 120, firstBar = 1, options = {}, precise = false) {
  if (params.enabled === 'off') return audio;
  if (params.$sections !== undefined || options.sections) return limiterWithSections(audio, params, keyAudio, signal, tempo, firstBar, options);
  const old = 'without sections (version 2.0)', name = options.name ?? 'limiter';
  refuseRange(name, 'release', params.release, 10, 1000, old); refuseRange(name, 'lookahead', params.lookahead, 1, 20, old);
  const rate = audio.sampleRate, length = audio.channels[0].length, core = new LimiterCore(rate, audio.channels.length);
  core.configure(params);
  // the core delays the sound by its look-ahead: run it over the take followed by silence and keep what comes out after that delay
  const Float = precise ? Float64Array : Float32Array, total = length + core.latency;
  const padded = audio.channels.map((channel) => { const copy = new Float(total); copy.set(channel); return copy; });
  const out = audio.channels.map(() => new Float(total));
  // a release curve ("follows": "block"; twin of Limit in Effects.cs): read at the start of each block of 512 samples; after the take the last block's value holds
  const releaseCurve = curvePerSample(params.release, samplesPerBarOf(tempo, rate), rate, firstBar, length, 10, 1000);
  // a key as long as the sound at most: what follows is silence, as in the build
  const key = keyAudio && listensToKey(params) ? keyAudio.channels.map((channel) => channel.subarray(0, length)) : null;
  const step = releaseCurve && length > 0 ? 512 : 0x10000;
  for (let start = 0; start < total; start += step) {
    if (start % 0x10000 === 0) { signal?.throwIfAborted(); await pause(); }
    if (releaseCurve && length > 0) {
      const at = Math.min(start, length - 1);
      core.release = Math.max(1, Math.trunc(Math.max(1000, Math.min(100000, Math.round(releaseCurve[at - (at % 512)] * 100))) * rate / 100000));
    }
    core.process(padded, out, start, Math.min(total, start + step), key);
  }
  return { sampleRate: rate, channels: out.map((channel) => channel.slice(core.latency)) };
}
