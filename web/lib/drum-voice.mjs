// One synthesized drum sound of the drum-voice block (plan note-tools NT9): the JavaScript twin of Ample.Audio.Voice.DrumVoice, built from the voice engine
// twins (oscillators with seeded noise, filters, envelopes). Shared corpus: spec-tests/drum-voice/cases.json. @ample:drum-voice
import { renderOscillators } from './voice-oscillators.mjs';
import { createFilter } from './voice-filters.mjs';
import { envelopeLevel } from './voice-core.mjs';
import { normalizeUnit } from './unit-values.mjs';
import { requireMath } from './sample-math.mjs';

export const MAX_SECONDS = 4;
export const MAX_MODES = 6;
export const MAX_METAL_OSCILLATORS = 8;
/** The classic six ratios of the metal layer (twin of DrumVoice.ClassicMetalRatios). */
export const CLASSIC_METAL_RATIOS = [205.3, 304.4, 369.6, 522.7, 540.0, 800.0].map((f) => f / 205.3);
export const DEFAULT_MODE = { ratio: 1, level: 1, decayMs: 300 };
export const DEFAULT_METAL = {
  baseHz: 350, ratios: null, level: 1, attackMs: 0.5, decayMs: 100, highpassHz: 7000, highpassResonance: 30, bandpassHz: 10000, bandpassResonance: 60, punch: 0, punchDecayMs: 30,
};
export const DEFAULT_DRUM_VOICE = {
  toneWave: 'sine', toneLevel: 1, pitchStart: 55, pitchEnd: 45, pitchDecayMs: 60, toneDecayMs: 900, noiseColor: 'white', noiseLevel: 0, noiseFilter: 'bandpass',
  noiseCutoff: 5000, noiseResonance: 0, noiseDecayMs: 150, clickLevel: 0, clickMs: 2, attackMs: 0, decayMs: 900, drive: 0, levelDb: 0, bursts: 1, spreadMs: 10,
  noiseCutoffEnd: null, noiseCutoffDecayMs: 60, modes: null, metal: null, gainDb: 0,
};
// the options a voice writes only when it uses them (the corpus of the options lists a voice without them as before)
const OPTIONAL_KEYS = ['noiseCutoffEnd', 'modes', 'metal'];

/** The presets (twin of DrumVoice.Presets). */
export const DRUM_VOICE_PRESETS = {
  '808-kick': { pitchStart: 120, pitchEnd: 48, pitchDecayMs: 40, toneDecayMs: 900, clickLevel: 0.15, decayMs: 900, levelDb: -1 },
  '808-snare': { toneWave: 'triangle', toneLevel: 0.5, pitchStart: 330, pitchEnd: 180, pitchDecayMs: 20, toneDecayMs: 120, noiseLevel: 0.6,
      noiseFilter: 'highpass', noiseCutoff: 1500, noiseDecayMs: 180, decayMs: 250 },
  '808-clap': { toneLevel: 0, noiseLevel: 0.9, noiseFilter: 'bandpass', noiseCutoff: 1200, noiseResonance: 30, noiseDecayMs: 220, bursts: 4, spreadMs: 9, decayMs: 400, levelDb: 9 },
  '808-hat': { toneLevel: 0, noiseLevel: 0.8, noiseFilter: 'highpass', noiseCutoff: 7000, noiseDecayMs: 40, decayMs: 60 },
  '808-open-hat': { toneLevel: 0, noiseLevel: 0.8, noiseFilter: 'highpass', noiseCutoff: 7000, noiseDecayMs: 350, decayMs: 400 },
  '808-tom': { pitchStart: 220, pitchEnd: 150, pitchDecayMs: 80, toneDecayMs: 400, clickLevel: 0.05, decayMs: 450 },
  '808-cowbell': { toneWave: 'square', toneLevel: 0.6, pitchStart: 560, pitchEnd: 540, pitchDecayMs: 10, toneDecayMs: 300, decayMs: 300 },
  '808-rim': { toneWave: 'triangle', pitchStart: 1700, pitchEnd: 1600, pitchDecayMs: 5, toneDecayMs: 25, clickLevel: 0.3, noiseLevel: 0.2,
      noiseFilter: 'highpass', noiseCutoff: 3000, noiseDecayMs: 20, decayMs: 40 },
  '909-kick': { pitchStart: 180, pitchEnd: 50, pitchDecayMs: 30, toneDecayMs: 500, clickLevel: 0.4, clickMs: 3, drive: 30, decayMs: 500 },
  '909-snare': { toneWave: 'triangle', toneLevel: 0.6, pitchStart: 220, pitchEnd: 190, pitchDecayMs: 15, toneDecayMs: 100, noiseLevel: 0.8,
      noiseFilter: 'highpass', noiseCutoff: 2500, noiseDecayMs: 200, decayMs: 260 },
  '909-clap': { toneLevel: 0, noiseLevel: 0.9, noiseFilter: 'bandpass', noiseCutoff: 1500, noiseResonance: 30, noiseDecayMs: 200, bursts: 3, spreadMs: 11, decayMs: 300, levelDb: 9 },
  '909-hat': { toneLevel: 0, noiseLevel: 0.9, noiseFilter: 'highpass', noiseCutoff: 9000, noiseResonance: 20, noiseDecayMs: 50, decayMs: 70 },
  '909-open-hat': { toneLevel: 0, noiseLevel: 0.9, noiseFilter: 'highpass', noiseCutoff: 9000, noiseResonance: 20, noiseDecayMs: 300, decayMs: 350 },
  'chip-kick': { toneWave: 'square', pitchStart: 200, pitchEnd: 60, pitchDecayMs: 25, toneDecayMs: 150, decayMs: 150 },
  'chip-snare': { toneWave: 'square', toneLevel: 0.3, pitchStart: 400, pitchEnd: 300, pitchDecayMs: 10, toneDecayMs: 60, noiseLevel: 0.7,
      noiseFilter: 'lowpass', noiseCutoff: 6000, noiseDecayMs: 120, decayMs: 140 },
  'chip-hat': { toneLevel: 0, noiseLevel: 0.6, noiseFilter: 'highpass', noiseCutoff: 8000, noiseDecayMs: 30, decayMs: 40 },
  'long-kick': { pitchStart: 90, pitchEnd: 30, pitchDecayMs: 900, toneDecayMs: 2000, decayMs: 2000 },
  'noise-snare': { toneLevel: 0, noiseColor: 'pink', noiseLevel: 0.9, noiseFilter: 'bandpass', noiseCutoff: 2000, noiseDecayMs: 250, decayMs: 260, levelDb: 12 },
  'pedal-hat': { toneWave: 'triangle', toneLevel: 0.15, pitchStart: 420, pitchEnd: 380, pitchDecayMs: 5, toneDecayMs: 12, noiseLevel: 0.5,
      noiseFilter: 'bandpass', noiseCutoff: 6500, noiseResonance: 15, noiseDecayMs: 35, clickLevel: 0.1, clickMs: 1, decayMs: 60, levelDb: 4,
      metal: { baseHz: 370, ratios: null, level: 0.6, attackMs: 0.3, decayMs: 30, highpassHz: 5000,
          highpassResonance: 30, bandpassHz: 8500, bandpassResonance: 40, punch: 0, punchDecayMs: 30 } },
  'china': { toneLevel: 0, noiseLevel: 0.35, noiseFilter: 'bandpass', noiseCutoff: 3500, noiseResonance: 25, noiseDecayMs: 900, decayMs: 2200,
      drive: 35, clickLevel: 0.2, clickMs: 1,
      metal: { baseHz: 233, ratios: [1, 1.483, 1.932, 2.546, 2.63, 3.897, 4.21, 5.33], level: 1, attackMs: 0.5,
          decayMs: 0, highpassHz: 1800, highpassResonance: 20, bandpassHz: 3800, bandpassResonance: 30, punch: 2, punchDecayMs: 60 } },
  'rimshot': { toneWave: 'triangle', toneLevel: 0.7, pitchStart: 360, pitchEnd: 240, pitchDecayMs: 12, toneDecayMs: 110, noiseLevel: 0.75,
      noiseFilter: 'highpass', noiseCutoff: 1800, noiseDecayMs: 170, clickLevel: 0.7, clickMs: 1.5, decayMs: 240, drive: 25, levelDb: 0,
      modes: [{ ratio: 2.9, level: 0.45, decayMs: 50 }, { ratio: 5.6, level: 0.3, decayMs: 25 }] },
  'cross-stick': { toneWave: 'triangle', toneLevel: 0.8, pitchStart: 1250, pitchEnd: 1050, pitchDecayMs: 6, toneDecayMs: 28, noiseLevel: 0.25,
      noiseFilter: 'bandpass', noiseCutoff: 2600, noiseResonance: 30, noiseDecayMs: 14, clickLevel: 0.6, clickMs: 1, decayMs: 70,
      modes: [{ ratio: 0.38, level: 0.5, decayMs: 40 }, { ratio: 1.71, level: 0.4, decayMs: 18 }] },
  'ride-bow': { toneLevel: 0.12, pitchStart: 560, pitchEnd: 560, pitchDecayMs: 10, toneDecayMs: 900, noiseLevel: 0.12, noiseFilter: 'highpass',
      noiseCutoff: 7000, noiseDecayMs: 1200, clickLevel: 0.25, clickMs: 1, decayMs: 2600, levelDb: 3,
      modes: [{ ratio: 2.71, level: 0.25, decayMs: 1500 }],
      metal: { baseHz: 410, ratios: null, level: 0.8, attackMs: 0.3, decayMs: 0, highpassHz: 5500, highpassResonance: 30,
          bandpassHz: 8200, bandpassResonance: 45, punch: 1.2, punchDecayMs: 25 } },
  'ride-bell': { toneLevel: 0.6, pitchStart: 780, pitchEnd: 780, pitchDecayMs: 10, toneDecayMs: 1800, clickLevel: 0.3, clickMs: 1, noiseLevel: 0.08,
      noiseFilter: 'highpass', noiseCutoff: 6000, noiseDecayMs: 300, decayMs: 2500, levelDb: -4,
      modes: [{ ratio: 2.15, level: 0.5, decayMs: 1400 }, { ratio: 3.42, level: 0.35, decayMs: 900 }, { ratio: 4.98, level: 0.2, decayMs: 600 }],
      metal: { baseHz: 520, ratios: null, level: 0.35, attackMs: 0.3, decayMs: 700, highpassHz: 4000,
          highpassResonance: 30, bandpassHz: 6500, bandpassResonance: 40, punch: 0, punchDecayMs: 30 } },
  'crash': { toneLevel: 0, noiseLevel: 0.3, noiseFilter: 'highpass', noiseCutoff: 4500, noiseDecayMs: 80, clickLevel: 0.15, clickMs: 1, decayMs: 3500,
      levelDb: 6,
      metal: { baseHz: 297.7, ratios: null, level: 1, attackMs: 45, decayMs: 0, highpassHz: 3800, highpassResonance: 25,
          bandpassHz: 7500, bandpassResonance: 15, punch: 0, punchDecayMs: 30 } },
};

const MAX = Number.MAX_SAFE_INTEGER;
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const noteOf = (hz, M) => 69 + 12 * M.log(Math.max(hz, 1) / 440) / M.log(2);
// one envelope object per decay time, so envelopeLevel merges it once
const DECAYS = new Map();
const decay = (ms, frame, rate, M) => {
  const length = Math.max(0.1, ms);
  let e = DECAYS.get(length);
  if (!e) { e = { attack: 0, decay: length, sustain: 0, decayCurve: 'exponential' }; if (DECAYS.size < 256) DECAYS.set(length, e); }
  return envelopeLevel(e, frame, MAX, rate, 127, 60, 0, M);
};

/** One hit, mono (twin of DrumVoice.Render); seed is a BigInt. */
/** A pattern to try a voice in (the step row of the editors, NT9): the hit on every step that is on, a step a sixteenth at the tempo (twin of DrumVoice.Pattern). */
export function drumPattern(hit, steps, bpm, rate, stepsPerBeat = 4) {
  const step = Math.max(1, Math.round(rate * 60 / Math.max(1, bpm) / Math.max(1, stepsPerBeat)));
  const out = new Float64Array(steps.length * step + hit.length);
  steps.forEach((on, s) => { if (on) for (let i = 0; i < hit.length; i++) out[s * step + i] += hit[i]; });
  return out;
}

// M: the maths of the block that plays the voice (sample-math.mjs, #2515), required (#2707)
export function renderDrumVoice(spec, velocity, rate, seed, M) {
  requireMath(M);
  const v = { ...DEFAULT_DRUM_VOICE, ...spec }, bursts = clamp(Math.trunc(v.bursts), 1, 8);
  // the counts are checked before any work
  if ((v.modes?.length ?? 0) > MAX_MODES) throw new Error(`A voice has at most ${MAX_MODES} modes.`);
  if (v.metal?.ratios && (v.metal.ratios.length < 1 || v.metal.ratios.length > MAX_METAL_OSCILLATORS)) throw new Error(`The metal layer has 1 to ${MAX_METAL_OSCILLATORS} ratios.`);
  const modes = (v.modes ?? []).filter((m) => m.level > 0), metal = v.metal && v.metal.level > 0 ? { ...DEFAULT_METAL, ...v.metal } : null;
  const tones = v.toneLevel > 0 ? v.toneDecayMs : 0, noises = v.noiseLevel > 0 ? v.noiseDecayMs + (bursts - 1) * v.spreadMs : 0;
  // a decay of 0 is no decay of its own: the layer lasts as long as the amp envelope lets it
  const modeEnd = modes.length ? Math.max(...modes.map((m) => (m.decayMs > 0 ? m.decayMs : MAX_SECONDS * 1000))) : 0;
  const metalEnd = metal ? (metal.decayMs > 0 ? metal.attackMs + metal.decayMs : MAX_SECONDS * 1000) : 0, extras = Math.max(modeEnd, metalEnd);
  const longest = Math.min(v.attackMs + v.decayMs, Math.max(Math.max(Math.max(tones, noises), extras), v.clickLevel > 0 ? v.clickMs : 0) + v.attackMs);   // the amp envelope ends it, or the last layer
  const frames = Math.trunc(Math.min(MAX_SECONDS * rate, Math.ceil(longest * rate / 1000) + 1)), output = new Float64Array(frames);
  const pitchFrames = Math.max(1e-3, v.pitchDecayMs) * rate / 1000, key = BigInt.asUintN(64, BigInt(seed));
  const tonePitch = (f) => noteOf(v.pitchEnd + (v.pitchStart - v.pitchEnd) * M.exp(-f / pitchFrames), M);
  const tone = v.toneLevel > 0 ? renderOscillators([{ wave: v.toneWave }], tonePitch, frames, rate, key, 0, null, null, null, null, M).left : null;
  const modeBuffers = modes.map((m) => renderOscillators([{ wave: 'sine', ratio: clamp(m.ratio, 0.1, 16) }], tonePitch, frames, rate, key, 0, null, null, null, null, M).left);
  const ratios = metal ? (metal.ratios ?? CLASSIC_METAL_RATIOS) : [];
  const top = 0.45 * rate, baseHz = clamp(metal?.baseHz ?? 0, 20, 20000);
  const metalOscillators = ratios.map((r) => ({ wave: 'square', fixedHz: Math.min(top, baseHz * clamp(r, 0.1, 64)) }));
  const metalBuffer = metal ? renderOscillators(metalOscillators, () => 60, frames, rate, key, 0, null, null, null, null, M).left : null;
  const metalHigh = metal && metal.highpassHz > 0 ? createFilter({ type: 'highpass', slope: 24, cutoff: metal.highpassHz, resonance: metal.highpassResonance, maths: M }, rate) : null;
  const metalBand = metal && metal.bandpassHz > 0 ? createFilter({ type: 'bandpass', cutoff: metal.bandpassHz, resonance: metal.bandpassResonance, maths: M }, rate) : null;
  const metalEnvelope = !metal ? null : metal.decayMs > 0
    ? { attack: metal.attackMs, decay: metal.decayMs, sustain: 0, decayCurve: 'exponential' }
    : { attack: metal.attackMs, decay: 0.1, sustain: 1 };
  const metalPunchFrames = Math.max(1e-3, metal?.punchDecayMs ?? 1) * rate / 1000, cutoffFrames = Math.max(1e-3, v.noiseCutoffDecayMs) * rate / 1000;
  const noise = v.noiseLevel > 0 ? renderOscillators([{ wave: v.noiseColor }], () => 60, frames, rate, key ^ 0x5DEECE66Dn, 0, null, null, null, null, M).left : null;
  const click = v.clickLevel > 0 ? renderOscillators([{ wave: 'white' }], () => 60, frames, rate, key ^ 0xB5297A4Dn, 0, null, null, null, null, M).left : null;
  const noiseFilter = noise ? createFilter({ type: v.noiseFilter, cutoff: v.noiseCutoff, resonance: v.noiseResonance, maths: M }, rate) : null;
  const clickFilter = click ? createFilter({ type: 'highpass', cutoff: 3000, maths: M }, rate) : null;
  const amp = { attack: v.attackMs, decay: Math.max(0.1, v.decayMs), sustain: 0, decayCurve: 'exponential' };
  const spread = Math.round(v.spreadMs * rate / 1000), d = 1 + clamp(v.drive, 0, 100) / 10, gain = M.exp10((v.levelDb + v.gainDb) / 20) * clamp(velocity, 1, 127) / 127;
  for (let i = 0; i < frames; i++) {
    let x = 0;
    if (tone) x += tone[i] * v.toneLevel * decay(v.toneDecayMs, i, rate, M);
    if (noise) {
      let level = 0;
      for (let b = 0; b < bursts; b++) {
        const at = i - b * spread;
        if (at < 0) break;
        level = Math.max(level, decay(b === bursts - 1 ? v.noiseDecayMs : Math.max(1, v.spreadMs * 0.6), at, rate, M));
      }
      const cutoff = v.noiseCutoffEnd === null || v.noiseCutoffEnd === undefined ? v.noiseCutoff : v.noiseCutoffEnd + (v.noiseCutoff - v.noiseCutoffEnd) * M.exp(-i / cutoffFrames);
      x += noiseFilter.process(noise[i], cutoff) * v.noiseLevel * level;
    }
    if (click) x += clickFilter.process(click[i], 3000) * v.clickLevel * decay(v.clickMs, i, rate, M);
    for (let m = 0; m < modeBuffers.length; m++) x += modeBuffers[m][i] * modes[m].level * (modes[m].decayMs > 0 ? decay(modes[m].decayMs, i, rate, M) : 1);
    if (metalBuffer) {
      let bank = metalBuffer[i] / ratios.length;
      if (metalHigh) bank = metalHigh.process(bank, metal.highpassHz);
      if (metalBand) bank = metalBand.process(bank, metal.bandpassHz);
      x += bank * metal.level * envelopeLevel(metalEnvelope, i, MAX, rate, 127, 60, 0, M) * (1 + metal.punch * M.exp(-i / metalPunchFrames));
    }
    x *= envelopeLevel(amp, i, MAX, rate, 127, 60, 0, M);
    if (v.drive > 0) x = M.tanh(x * d) / M.tanh(d);
    output[i] = x * gain;
  }
  return output;
}

/** The units of the options of a voice (twin of DrumVoiceRenderer.Units; the template lists them). */
export const VOICE_UNITS = {
  tone: '%', 'pitch-decay': 'ms', 'tone-decay': 'ms', noise: '%', cutoff: 'Hz', resonance: '%', 'noise-decay': 'ms',
  click: '%', 'click-length': 'ms', attack: 'ms', decay: 'ms', drive: '%', level: 'dB', gain: 'dB', spread: 'ms', 'cutoff-decay': 'ms',
};
/** The units of the options of a mode section and of a metal section (twins of DrumVoiceRenderer.ModeUnits and MetalUnits). */
export const MODE_UNITS = { level: '%', decay: 'ms' };
export const METAL_UNITS = {
  base: 'Hz', level: '%', attack: 'ms', decay: 'ms', highpass: 'Hz', 'highpass-resonance': '%', bandpass: 'Hz', 'bandpass-resonance': '%', punch: '%', 'punch-decay': 'ms',
};

/** The number of an option under the unit rule of flat parameters (normalizeUnit, twin of UnitValues): 2.5 kHz is 2500 Hz, 1 s is 1000 ms, the declared unit may be left out, another is refused. */
function parseNumber(label, name, t, unit) {
  const norm = normalizeUnit(t, unit).trim(), m = /^([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*([A-Za-z%/]*)$/.exec(norm);
  const plain = m && unit && m[2].toLowerCase() === unit.toLowerCase() ? m[1] : norm;
  const value = /^[+-]?(\d+(\.\d*)?|\.\d+)(e[+-]?\d+)?$/i.test(plain) ? Number(plain) : NaN;
  if (!Number.isFinite(value)) throw new Error(`voice ${label}: ${name} ${t} is not a number of ${unit ?? 'its unit'}.`);
  return value;
}

const paramsOf = (section) => Object.fromEntries((section?.params ?? []).map((p) => [p.name, p.value]));

/** The modes of a voice: those of the preset, then the mode sections of the voice (twin of DrumVoiceRenderer.ModesOf). */
function modesOf(label, sections, current) {
  const written = sections.filter((s) => s.kind === 'mode');
  if (!written.length) return current;
  const modes = new Map((current ?? []).map((m, i) => [i + 1, m]));
  for (const s of written) {
    const index = /^[0-9]+$/.test(s.label ?? '') ? Number(s.label) : 0;
    if (index < 1 || index > MAX_MODES) throw new Error(`voice ${label}: a mode is numbered 1 to ${MAX_MODES} (mode 2 { ratio 1.59 }).`);
    const o = paramsOf(s), m = modes.get(index) ?? { ...DEFAULT_MODE };
    const n = (name) => (String(o[name] ?? '').trim().replace(/^"|"$/g, '') ? parseNumber(label, `mode ${name}`, String(o[name]).trim().replace(/^"|"$/g, ''), MODE_UNITS[name]) : null);
    modes.set(index, {
      ratio: n('ratio') === null ? m.ratio : clamp(n('ratio'), 0.1, 16), level: n('level') === null ? m.level : clamp(n('level'), 0, 100) / 100,
      decayMs: n('decay') === null ? m.decayMs : clamp(n('decay'), 0, MAX_SECONDS * 1000),
    });
  }
  return [...modes.keys()].sort((a, b) => a - b).map((k) => modes.get(k));
}

/** The metal layer of a voice: that of the preset changed by the metal section (twin of DrumVoiceRenderer.MetalOf). */
function metalOf(label, sections, current) {
  const s = sections.find((x) => x.kind === 'metal');
  if (!s) return current;
  const o = paramsOf(s), m = { ...DEFAULT_METAL, ...(current ?? {}) };
  const text = (name) => String(o[name] ?? '').trim().replace(/^"|"$/g, '');
  const n = (name) => (text(name) ? parseNumber(label, `metal ${name}`, text(name), METAL_UNITS[name]) : null);
  const hz = (name, now, low) => { const x = n(name); return x === null ? now : x <= 0 ? 0 : clamp(x, low, 20000); };
  const ms = (name, now) => { const x = n(name); return x === null ? now : clamp(x, 0, MAX_SECONDS * 1000); };
  const percent = (name, now, max) => { const x = n(name); return x === null ? now : clamp(x, 0, max) / 100; };
  const plain = (name, now) => { const x = n(name); return x === null ? now : clamp(x, 0, 100); };
  let ratios = m.ratios;
  if (text('ratios')) {
    const words = text('ratios').split(/[ ,;]+/).filter(Boolean);
    if (words.length < 1 || words.length > MAX_METAL_OSCILLATORS) throw new Error(`voice ${label}: metal ratios take 1 to ${MAX_METAL_OSCILLATORS} numbers.`);
    ratios = words.map((w) => {
      const r = parseNumber(label, 'metal ratios', w, null);
      if (!(r >= 0.1 && r <= 64)) throw new Error(`voice ${label}: the metal ratio ${w} is not 0.1 to 64.`);
      return r;
    });
  }
  return {
    baseHz: hz('base', m.baseHz, 20), ratios, level: percent('level', m.level, 100), attackMs: ms('attack', m.attackMs), decayMs: ms('decay', m.decayMs),
    highpassHz: hz('highpass', m.highpassHz, 10), highpassResonance: plain('highpass-resonance', m.highpassResonance),
    bandpassHz: hz('bandpass', m.bandpassHz, 10), bandpassResonance: plain('bandpass-resonance', m.bandpassResonance),
    punch: percent('punch', m.punch, 500), punchDecayMs: ms('punch-decay', m.punchDecayMs),
  };
}

/** What a control writes for the cutoff ("1500 Hz"): a cutoff that sweeps keeps the end of its sweep (1500Hz..190Hz), as DrumVoiceKnobs.Write does. */
export const cutoffText = (voice, text) => (typeof voice.noiseCutoffEnd === 'number' ? `${text.replace(/\s/g, '')}..${voice.noiseCutoffEnd}Hz` : text);

/**
 * The drum voice of a voice section's options { name: value } (twin of DrumVoiceRenderer.Of): the preset changed by the options; throws on a bad value.
 * sections are the sections inside the voice as readSection gives them (mode 1 { ... }, metal { ... }).
 */
export function drumVoiceOf(options, label = 'voice', sections = []) {
  const text = (name) => String(options?.[name] ?? '').trim().replace(/^"|"$/g, '');
  const presetName = text('preset');
  if (presetName && !DRUM_VOICE_PRESETS[presetName]) throw new Error(`voice ${label}: there is no preset "${presetName}".`);
  const v = { ...DEFAULT_DRUM_VOICE, ...(presetName ? DRUM_VOICE_PRESETS[presetName] : {}) };
  const number = (name) => { const t = text(name); return t ? parseNumber(label, name, t, VOICE_UNITS[name]) : null; };
  const part = (name, current) => { const n = number(name); return n === null ? current : clamp(n, 0, 100) / 100; };
  const ms = (name, current) => { const n = number(name); return n === null ? current : clamp(n, 0, MAX_SECONDS * 1000); };
  const pick = (name, current) => text(name) || current;
  const hz = (t) => {
    const factor = /khz$/i.test(t) ? 1000 : 1, plain = t.replace(/khz/gi, '').replace(/hz/gi, '').trim();
    const value = /^[+-]?(\d+(\.\d*)?|\.\d+)(e[+-]?\d+)?$/i.test(plain) ? Number(plain) * factor : NaN;
    if (!(value > 0 && value <= 20000)) throw new Error(`voice ${label}: pitch ${t} is not 1 to 20000 Hz.`);
    return value;
  };
  let start = v.pitchStart, end = v.pitchEnd;
  if (text('pitch')) {
    const ends = text('pitch').split('..').map((x) => x.trim());
    start = hz(ends[0]);
    end = ends.length > 1 ? hz(ends[1]) : start;
  }
  const n = (name) => number(name);
  let cutoff = v.noiseCutoff, cutoffEnd = v.noiseCutoffEnd ?? null;
  if (text('cutoff')) {
    // a start and an end (2200Hz..190Hz): the cutoff moves with its own decay; one value is a fixed cutoff
    const cuts = text('cutoff').split('..').map((x) => x.trim());
    if (cuts.length > 2 || cuts.some((c) => !c)) throw new Error(`voice ${label}: cutoff ${text('cutoff')} is a cutoff or a range (2200Hz..190Hz).`);
    cutoff = clamp(parseNumber(label, 'cutoff', cuts[0], 'Hz'), 10, 20000);
    cutoffEnd = cuts.length === 2 ? clamp(parseNumber(label, 'cutoff', cuts[1], 'Hz'), 10, 20000) : null;
  }
  const voice = {
    ...v,
    toneWave: pick('wave', v.toneWave), toneLevel: part('tone', v.toneLevel), pitchStart: start, pitchEnd: end,
    pitchDecayMs: ms('pitch-decay', v.pitchDecayMs), toneDecayMs: ms('tone-decay', v.toneDecayMs),
    noiseLevel: part('noise', v.noiseLevel), noiseColor: pick('noise-color', v.noiseColor), noiseFilter: pick('noise-filter', v.noiseFilter),
    noiseCutoff: cutoff, noiseCutoffEnd: cutoffEnd, noiseCutoffDecayMs: ms('cutoff-decay', v.noiseCutoffDecayMs),
    noiseResonance: n('resonance') === null ? v.noiseResonance : clamp(n('resonance'), 0, 100),
    noiseDecayMs: ms('noise-decay', v.noiseDecayMs), clickLevel: part('click', v.clickLevel), clickMs: ms('click-length', v.clickMs),
    attackMs: ms('attack', v.attackMs), decayMs: ms('decay', v.decayMs), drive: n('drive') === null ? v.drive : clamp(n('drive'), 0, 100),
    levelDb: n('level') === null ? v.levelDb : clamp(n('level'), -60, 12),
    gainDb: n('gain') === null ? v.gainDb : clamp(n('gain'), -60, 24),
    bursts: n('bursts') === null ? v.bursts : clamp(Math.round(n('bursts')), 1, 8),
    spreadMs: ms('spread', v.spreadMs), modes: modesOf(label, sections, v.modes), metal: metalOf(label, sections, v.metal),
  };
  for (const key of OPTIONAL_KEYS) if (voice[key] === null || voice[key] === undefined) delete voice[key];
  if (voice.gainDb === 0) delete voice.gainDb;
  if (voice.noiseCutoffEnd === undefined && voice.noiseCutoffDecayMs === 60) delete voice.noiseCutoffDecayMs;
  return voice;
}
