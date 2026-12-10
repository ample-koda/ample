// The plain synth (a synth block without sections) playing one note, integer for integer as the server makes it (Synth.cs: SettingsOf, SynthVoice, LowPassFirst) and as
// DrumSynthSounds asks for it: a note of `frames` samples in a bar of frames + rate / 2, velocity 100, mono. Its oscillators, envelope and filter are those of synth-one.mjs, the
// plain synth twin. @ample:synth-plain-note
import { hundredths, gainFromCentiDb } from './fixed-math.mjs';
import { increment, detunedIncrement as detuned, oscillator, envelope, coefficient, shr, SYNTH_ONE_DEFAULTS as DEFAULTS } from './synth-one.mjs';

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const CURVE = /^\s*(auto|lfo|env)\s*\(/i;

/** The most frames of the sound (as DrumSynthSounds). */
export const MAX_FRAMES = 10 * 192_000;

/**
 * The note: params are the parameters of the synth block (text), pitch a MIDI note, frames the frames the key is down. Returns an Int16Array of frames + rate / 2 samples, or null
 * when the block asks for something this port does not make (a curve on the gain, the cutoff or the detune: the server builds it).
 */
export function plainSynthNote({ params, pitch, frames, rate, beatsPerBar = 4, samplesPerBar = frames + Math.trunc(rate / 2) }) {
  if (!(frames >= 1) || frames > MAX_FRAMES) return null;
  const text = (name) => { const v = String(params[name] ?? '').trim().replace(/^"+|"+$/g, '').trim(); return v === '' ? DEFAULTS[name] ?? '' : v; };
  const length = frames + Math.trunc(rate / 2);
  if (text('enabled') === 'off' || params.enabled === 'off') return new Int16Array(length);
  if (CURVE.test(text('gain')) || CURVE.test(text('cutoff')) || CURVE.test(text('detune'))) return null;
  const samples = (centi) => Math.trunc((centi * rate) / 100000);
  const wave = text('wave'), attack = Math.max(1, samples(clamp(hundredths(text('attack'), 1000), 100, 500000))), decay = Math.max(1, samples(clamp(hundredths(text('decay'), 20000), 100, 500000)));
  const sustain = Math.trunc((clamp(hundredths(text('sustain'), 7000), 0, 10000) * 32768) / 10000), release = Math.max(1, samples(clamp(hundredths(text('release'), 25000), 100, 800000)));
  const detune = clamp(hundredths(text('detune'), 0), 0, 5000), gain = gainFromCentiDb(clamp(hundredths(text('gain'), -600), -3600, 4800));
  const cutoff = clamp(hundredths(text('cutoff'), 800000), 4000, 2000000);
  // the note the server writes (notes JSON: beats as a shortest-round-trip double, read back as a decimal) and the held length it makes of it
  const spb = Math.max(1, samplesPerBar), beats = (beatsPerBar * frames) / spb, [whole, fraction = ''] = String(beats).split('.');
  const held = Math.max(1, Number((BigInt(whole + fraction) * BigInt(spb)) / (BigInt(beatsPerBar) * 10n ** BigInt(fraction.length))));
  const total = held + release, level = Math.trunc((100 * gain) / 127), noise = wave === 'noise';
  const base = increment(pitch, 0, rate), base2 = detune > 0 ? detuned(pitch, detune, rate) : 0;
  const mix = new Int32Array(length);
  let phase = 0, phase2 = 0, previous = 0, lfsr = 0x7FFF;
  for (let i = 0; i < total && i < length; i++) {
    let sample;
    if (noise) {
      if (phase < previous) lfsr = (lfsr >>> 1) | (((lfsr ^ (lfsr >>> 1)) & 1) << 14);
      previous = phase;
      sample = (lfsr & 1) !== 0 ? 20000 : -20000;
    } else sample = oscillator(wave, phase);
    if (base2 !== 0 && !noise) sample = Math.trunc((sample + oscillator(wave, phase2)) / 2);
    mix[i] = shr(shr(sample * envelope(i, held, attack, decay, sustain, release), 15) * level, 15);
    phase = (phase + base) >>> 0;
    phase2 = (phase2 + base2) >>> 0;
  }
  const out = new Int16Array(length);
  if (cutoff < (Math.trunc(rate / 2) - 1) * 100 && cutoff < 1900000) {
    const a = coefficient(cutoff, rate);
    let state = 0;
    for (let i = 0; i < length; i++) { state += shr(a * (mix[i] - state), 15); out[i] = clamp(state, -32768, 32767); }
  } else for (let i = 0; i < length; i++) out[i] = clamp(mix[i], -32768, 32767);
  return out;
}
