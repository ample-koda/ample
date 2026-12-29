// The duck on the clock of a song with later tempos or meters (OD-11): the integer gain curve of Duck.Curve with its steps at the sixteenth notes of the clock (BarSteps.Quarter), applied
// as the build applies it (16 bit: clip of sample x gain >> 15; float: sample x gain / 32768). A depth or release curve plays the take. Node-safe.
import { floatAll } from './float-all.mjs';
import { gainFromCentiDb, hundredths } from './fixed-math.mjs';

const word = (value, fallback) => { const text = String(value ?? '').trim().replace(/^"|"$/g, '').trim(); return text === '' ? fallback : text; };

/** Whether the duck plays on the clock: nothing written as a curve. */
export const duckOnClock = (params) => !Object.values(params ?? {}).some((value) => typeof value !== 'string' || value.includes('('));

/** The Q15 gain of the duck at each frame (Duck.Curve with a fixed depth and release). clock: from the bar where the block starts. */
export function duckGains(params, clock, frames, rate) {
  const depth = Math.max(0, Math.min(4000, hundredths(word(params.depth, '10 dB'), 1000)));
  let release = Math.max(1, Math.trunc(Math.max(1000, Math.min(200000, hundredths(word(params.release, '160 ms'), 16000))) * rate / 100000));
  const pattern = word(params.pattern, 'x...x...x...x...').replace(/\|/g, '').replace(/ /g, '') || 'x...x...x...x...';
  const attack = Math.max(1, Math.trunc(rate * 4 / 1000));
  release = Math.max(release, attack + 1);
  const floor = gainFromCentiDb(-depth), gain = new Int32Array(frames).fill(32768);
  const stepAt = (step) => clock.frameOf(1, Math.round(step / 4 * 1_000_000));
  for (let step = 0; stepAt(step) < frames; step++) {
    if (pattern[step % pattern.length] !== 'x') continue;
    const start = stepAt(step);
    for (let i = 0; i < release && start + i < frames; i++) {
      const g = i < attack ? 32768 - Math.trunc((32768 - floor) * i / attack) : floor + Math.trunc((32768 - floor) * (i - attack) / Math.max(1, release - attack));
      if (g < gain[start + i]) gain[start + i] = g;
    }
  }
  return gain;
}

/** The duck applied to a sound that starts where the block does, or null when it is not written plainly. */
export function applyDuckOnClock(audio, params, clock) {
  if (!duckOnClock(params)) return null;
  if (word(params.enabled, 'on') === 'off') return audio;
  const frames = audio.channels[0].length, gain = duckGains(params, clock, frames, audio.sampleRate), float = floatAll();
  const channels = audio.channels.map((source) => {
    const out = new Float32Array(frames);
    for (let i = 0; i < frames; i++) {
      out[i] = float ? Math.fround(source[i] * gain[i] / 32768)
        : Math.max(-32768, Math.min(32767, Math.floor(Math.round(source[i] * 32768) * gain[i] / 32768))) / 32768;
    }
    return out;
  });
  return { sampleRate: audio.sampleRate, channels };
}
