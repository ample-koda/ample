// The plain synth (a synth block without sections, synth 1.x) as the server makes it, integer for integer (Synth.cs: SettingsOf, VoicesOf, SynthVoice; Effects.cs: LowPassFirst,
// LowPassCurve; Automation.cs: CurveCenti, CurveAt; FixedAudio.GainFromCentiDb, Clip; PanTable; InstrumentMath.CentsToRatioQ16; NoteGlide.Cents). The offline preview
// (synth-core.mjs renderSynthNotes), the live worklet and the drum voice at a note (synth-plain-note.mjs) all play this code. @ample:synth-one
import { hundredths, gainFromCentiDb, glideCents } from './fixed-math.mjs';
import { exp2 } from './engine-math.mjs';
import { panPoints } from './live-pan-auto.mjs';
import { tieFramesOf, TIE_JOIN_FRAMES } from './note-frames.mjs';
import { curveAtSample } from './curve-at-note.mjs';

const SEMITONE_Q16 = [65536, 69433, 73562, 77936, 82570, 87480, 92682, 98193, 104032, 110218, 116772, 123715];
/** The defaults of spec/templates/synth.json (what the server reads for a parameter the block does not write). */
export const SYNTH_ONE_DEFAULTS = { enabled: 'on', wave: 'saw', attack: '10 ms', decay: '200 ms', sustain: '70', release: '250 ms', detune: '0', cutoff: '8000 Hz', gain: '-6 dB' };
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
/** An arithmetic shift right of a value that may not fit 32 bits (C# `>>` on a long). */
export const shr = (x, bits) => Math.floor(x / 2 ** bits);   // sample-math-ok: a whole power of two is exact
const CURVE = /^\s*(auto|lfo|env)\s*\(/i;

/** InstrumentTables.CentsQ16: 2^(i/1200) in Q16 for i 0..1199, made as tools/gen-instrument-tables.mjs makes it. */
// the engine's exp2 (#2515: the same numbers on every browser; equal to Math.pow here for every entry, and the hash test pins the table)
export const CENTS_Q16 = Int32Array.from({ length: 1200 }, (_, i) => Math.round(exp2(i / 1200) * 65536));

/**
 * An increment times a Q16 ratio, shifted right by 16, at least 1, in 32 bits: (base * ratio) >> 16 of the engine. In whole numbers of a double, without
 * BigInt (a voice in a glide does it per sample, and a BigInt is garbage on the audio thread, #2744): the ratio in two halves of 16 bits, each product
 * below 2^53 and so exact (base below 2^32, ratio at most 2^26).
 */
export function scaledIncrement(base, ratio) {
  if (!(base >= 0 && base < 4294967296 && ratio >= 0 && ratio <= 67108864 && Number.isInteger(base) && Number.isInteger(ratio))) {
    const product = (BigInt(base) * BigInt(ratio)) >> 16n;
    return Number(BigInt.asUintN(32, product < 1n ? 1n : product));
  }
  const high = Math.floor(ratio / 65536), product = base * high + Math.floor(base * (ratio - high * 65536) / 65536);
  return product < 1 ? 1 : product % 4294967296;
}

/** InstrumentMath.CentsToRatioQ16: 2^(cents/1200) in Q16, cents clamped to +-12000. */
export function centsToRatioQ16(cents) {
  cents = clamp(Math.trunc(cents), -12000, 12000);
  let oct = Math.trunc(cents / 1200), rem = cents % 1200;
  if (rem < 0) { rem += 1200; oct--; }
  const v = CENTS_Q16[rem];
  return oct >= 0 ? v * 2 ** oct : Math.floor((v + 2 ** (-oct - 1)) / 2 ** -oct);   // sample-math-ok: a whole power of two is exact
}

/** SynthRenderer.Increment: the phase step (a 32 bit fraction of a turn per sample) of a MIDI pitch plus whole cents. */
export function increment(pitch, cents, rate) {
  let octaves = Math.trunc((pitch - 21) / 12), semitone = (pitch - 21) % 12;
  if (semitone < 0) { semitone += 12; octaves--; }
  let milliHz = octaves >= 0 ? 27500 * 2 ** octaves : Math.floor(27500 / 2 ** -octaves);   // sample-math-ok: a whole power of two is exact
  milliHz = shr(milliHz * SEMITONE_Q16[semitone], 16);
  if (cents !== 0) milliHz += Math.trunc((milliHz * cents * 578) / 1_000_000);
  return Number(BigInt.asUintN(32, (BigInt(milliHz) * 4294967296n) / BigInt(rate * 1000)));
}

/** SynthRenderer.DetunedIncrement: the step of the second oscillator, `centi` hundredths of a cent above the pitch. */
export function detunedIncrement(pitch, centi, rate) {
  const low = increment(pitch, Math.trunc(centi / 100), rate), part = centi % 100;
  return part === 0 ? low : Number(BigInt.asUintN(32, BigInt(low + Math.trunc(((increment(pitch, Math.trunc(centi / 100) + 1, rate) - low) * part) / 100))));
}

function sine(ramp) {
  const half = ramp < 0 ? ramp + 32768 : ramp, parabola = Math.trunc((half * (32768 - half) * 4) / 32768);
  const value = Math.trunc((parabola * 7) / 10) + Math.trunc((Math.trunc((parabola * parabola) / 32768) * 3) / 10);
  return ramp < 0 ? -value : value;
}

/** SynthRenderer.Oscillator: the sample of a wave at a 32 bit phase. */
export const oscillator = (wave, phase) => oscillatorHigh(wave, phase >>> 16);

/**
 * oscillator() of the top 16 bits of the phase (phase >>> 16): the live voice passes these, a small integer, where a 32 bit phase above 2^30 is a
 * number V8 boxes when the call is not inlined (#2744). phase < 0x80000000 is high < 0x8000.
 */
export function oscillatorHigh(wave, high) {
  const ramp = high - 32768;
  if (wave === 'square') return high < 0x8000 ? 20000 : -20000;
  if (wave === 'triangle') return Math.abs(ramp) * 2 - 32768;
  if (wave === 'sine') return sine(ramp);
  return ramp;
}

/** SynthRenderer.Envelope: the ADSR level (Q15) at sample i of a note held for `held` samples. */
export function envelope(i, held, attack, decay, sustain, release) {
  return i < held ? levelAt(i, attack, decay, sustain) : Math.trunc((levelAt(held, attack, decay, sustain) * (release - (i - held))) / release);
}
// the attack, decay and sustain of envelope() at sample n: a function of the module, not a closure made per call (#2744: the closure was an object
// per sample whenever V8 did not inline it)
const levelAt = (n, attack, decay, sustain) =>
  (n < attack ? Math.trunc((32768 * n) / attack) : n < attack + decay ? 32768 - Math.trunc(((32768 - sustain) * (n - attack)) / decay) : sustain);

/** AudioEffects.CoefficientCenti: the Q15 coefficient x/(1+x) of the one-pole low pass at a cutoff in hundredths of a hertz. */
export function coefficient(centiHz, rate) {
  const x = Math.trunc((205887 * clamp(centiHz, 100, (Math.trunc(rate / 2) - 1) * 100)) / (rate * 100));
  return Math.trunc((x * 32768) / (32768 + x));
}

const PAN_RANGE = 32;
const isqrt = (value) => { let x = 0; for (let bit = 2 ** 30; bit >= 1; bit /= 2) if ((x + bit) * (x + bit) <= value) x += bit; return x; };
/** PanTable: Q15 gains of the positions -32..32. */
export const PAN_LEFT = Int32Array.from({ length: 2 * PAN_RANGE + 1 }, (_, i) => isqrt((2 * PAN_RANGE - i) * 2 ** 24));
export const PAN_RIGHT = Int32Array.from({ length: 2 * PAN_RANGE + 1 }, (_, i) => isqrt(i * 2 ** 24));

/** The text of a parameter as the server reads it (trimmed, quotes off, the template default when empty). */
const textOf = (params, name) => { const v = String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, ''); return v === '' ? SYNTH_ONE_DEFAULTS[name] ?? '' : v; };

/** SynthRenderer.SettingsOf: sample counts at the rate, sustain and gain in Q15, detune in hundredths of a cent, cutoff in hundredths of a hertz. */
export function synthOneSettings(params, rate) {
  const text = (name) => textOf(params, name), samples = (centi) => Math.trunc((centi * rate) / 100000);
  return {
    rate, enabled: text('enabled') !== 'off', wave: text('wave'),
    attack: Math.max(1, samples(clamp(hundredths(text('attack'), 1000), 100, 500000))), decay: Math.max(1, samples(clamp(hundredths(text('decay'), 20000), 100, 500000))),
    sustain: Math.trunc((clamp(hundredths(text('sustain'), 7000), 0, 10000) * 32768) / 10000),
    release: Math.max(1, samples(clamp(hundredths(text('release'), 25000), 100, 800000))),
    detune: clamp(hundredths(text('detune'), 0), 0, 5000), gain: gainFromCentiDb(clamp(hundredths(text('gain'), -600), -3600, 4800)),
    cutoff: clamp(hundredths(text('cutoff'), 800000), 4000, 2000000),
  };
}

// a decimal of the notes data times a whole number, divided by another, truncated (C# decimal arithmetic): the number as the server reads its shortest text
function decimalTimes(value, times, over) {
  const text = String(value);
  const m = /^(-?)(\d+)(?:\.(\d+))?$/.exec(text);
  if (!m) return Math.trunc((value * times) / over);
  const digits = BigInt(m[2] + (m[3] ?? '')), scale = 10n ** BigInt((m[3] ?? '').length), q = (digits * BigInt(times)) / (scale * BigInt(over));
  return Number(m[1] ? -q : q);
}

/**
 * SynthRenderer.VoicesOf: the voices of the notes of the bars firstBar..firstBar+barCount-1 (tied pieces joined, slides and portamento as paths of the voice they glide
 * from). notes: { bar, beat, beats, pitch, velocity, channel, pan, fine, rel, cut, slide, tie, port }. Returns { voices, paths } (paths: a Map of voice index to [[start, end, pitch]]).
 */
export function synthOneVoices(notes, { firstBar, barCount, samplesPerBar, beatsPerBar = 4, rate, tieFrames = TIE_JOIN_FRAMES }) {
  const list = [];
  for (const note of notes ?? []) {
    const bar = Number.isInteger(note.bar) ? note.bar : 1;
    if (bar < firstBar || bar >= firstBar + barCount) continue;
    const int = (name, fallback) => (Number.isInteger(note[name]) ? note[name] : fallback);
    const beat = Number.isFinite(note.beat) ? note.beat : 0, beats = Number.isFinite(note.beats) ? note.beats : 1;
    list.push({
      start: (bar - firstBar) * samplesPerBar + decimalTimes(beat, samplesPerBar, beatsPerBar), held: Math.max(1, decimalTimes(beats, samplesPerBar, beatsPerBar)),
      pitch: clamp(int('pitch', 60), 0, 127), velocity: clamp(int('velocity', 96), 1, 127), channel: int('channel', 0), pan: int('pan', 0), fine: int('fine', 0),
      rel: int('rel', -1), cut: int('cut', 100), slide: note.slide === true, tie: note.tie === true, port: int('port', 0),
      // the level mark (tenths of a dB) and the pitch curve, for an instrument that plays them (the opl block); the synth of ample 1 leaves them
      ...(Number.isInteger(note.gain) && note.gain !== 0 ? { gain: note.gain } : {}), ...(note.curves?.pitch ? { pitchCurve: note.curves.pitch } : {}),
    });
  }
  const voices = [];
  for (const piece of list.filter((n) => !n.slide && n.port === 0)) {
    let sounding = -1;
    const joins = (v) => v.channel === piece.channel && v.pitch === piece.pitch && Math.abs(v.start + v.held - piece.start) <= tieFrames;   // TieJoin.Continues
    if (piece.tie) for (let i = voices.length - 1; i >= 0; i--) if (joins(voices[i])) { sounding = i; break; }
    if (sounding >= 0) voices[sounding] = { ...voices[sounding], held: voices[sounding].held + piece.held };
    else voices.push(piece);
  }
  const paths = new Map(), byStart = (a, b) => a.start - b.start;
  // the latest voice that matches (the first in list order among equal starts, as OrderByDescending(...).First() keeps the order)
  const latest = (ok) => { let best = -1; for (let i = 0; i < voices.length; i++) if (ok(voices[i]) && (best < 0 || voices[i].start > voices[best].start)) best = i; return best; };
  const pathOf = (i) => { if (!paths.has(i)) paths.set(i, []); return paths.get(i); };
  for (const slide of list.filter((n) => n.slide).sort(byStart)) {
    // TieJoin.Reaches: the voice sounds up to the slide, or a tied slide starts within the tie frames after it
    const reaches = (end) => end >= slide.start || (slide.tie && slide.start - end <= tieFrames);
    const previous = latest((v) => v.channel === slide.channel && v.start <= slide.start && reaches(v.start + v.held));
    if (previous < 0) continue;
    const path = pathOf(previous), end = slide.start + slide.held, last = path[path.length - 1];
    if (slide.tie && last && Math.abs(last[1] - slide.start) <= tieFrames && last[2] === slide.pitch) path[path.length - 1] = [last[0], end, slide.pitch];
    else path.push([slide.start, end, slide.pitch]);
    voices[previous] = { ...voices[previous], held: Math.max(voices[previous].held, end - voices[previous].start) };
  }
  for (const port of list.filter((n) => !n.slide && n.port > 0).sort(byStart)) {
    const previous = latest((v) => v.channel === port.channel && v.start < port.start);
    if (previous < 0) { voices.push({ ...port, port: 0 }); continue; }
    const end = port.start + Math.max(1, Math.trunc((port.port * rate) / 1000));
    pathOf(previous).push([port.start, end, port.pitch]);
    voices[previous] = { ...voices[previous], held: Math.max(voices[previous].held, end - voices[previous].start) };
  }
  for (const path of paths.values()) path.sort((a, b) => a[0] - b[0]);
  return { voices, paths };
}

/** SynthRenderer.SynthVoice: one sounding note, one sample at a time (step() gives the voiced sample, an integer). */
export class SynthOneVoice {
  constructor(note, path, settings, rate) {
    this.start = note.start; this.held = note.held; this.pitch = note.pitch; this.fine = note.fine ?? 0; this.cut = note.cut ?? 100; this.path = path ?? null;
    this.wave = settings.wave; this.attack = settings.attack; this.decay = settings.decay; this.sustain = settings.sustain;
    this.release = (note.rel ?? -1) < 0 ? settings.release : Math.max(1, Math.trunc((note.rel * rate) / 1000));
    this.base = increment(this.pitch, 0, rate); this.base2 = settings.detune > 0 ? detunedIncrement(this.pitch, settings.detune, rate) : 0;
    this.inc = this.base; this.inc2 = this.base2; this.noise = this.wave === 'noise';
    // a curve on the detune: hundredths of a cent per sample of the take (SynthSettings.DetuneCurve)
    this.detuneCurve = settings.detuneCurve ?? null; this.rate = rate; this.appliedDetune = null;
    this.level = Math.trunc(((note.velocity ?? 96) * settings.gain) / 127);
    this.position = Math.trunc((clamp(note.pan ?? 0, -100, 100) * PAN_RANGE) / 100);
    const open = clamp(this.cut, 0, 100);
    this.alpha = 512 + Math.trunc((open * open * (32768 - 512)) / 10000);
    this.phase = 0; this.phase2 = 0; this.previous = 0; this.lfsr = 0x7FFF; this.applied = 0; this.state = 0; this.i = 0;
  }

  /** The samples the voice sounds (held and released). */
  get total() { return this.held + this.release; }

  get done() { return this.i >= this.total; }

  /** Lets go of a live note now: the release starts at the next sample. */
  releaseNow() { if (this.i < this.held) this.held = Math.max(1, this.i); }

  step() {
    const at = this.start + this.i;
    const cents = clamp(this.fine, -100, 100) + (this.path ? glideCents(this.pitch, at, this.path) : 0);
    if (this.detuneCurve && this.detuneCurve.length > 0) {
      // the detune of this sample of the take (before the take: its first value); 0 plays one oscillator, as a fixed detune of 0
      const detune = clamp(this.detuneCurve[clamp(at, 0, this.detuneCurve.length - 1)], 0, 5000);
      if (detune !== this.appliedDetune) {
        this.appliedDetune = detune;
        this.base2 = detune > 0 ? detunedIncrement(this.pitch, detune, this.rate) : 0;
        this.applied = NaN;   // the second increment is worked out again below
      }
    }
    if (cents !== this.applied) {
      const ratio = centsToRatioQ16(cents);
      this.inc = scaledIncrement(this.base, ratio); this.inc2 = this.base2 === 0 ? 0 : scaledIncrement(this.base2, ratio);
      this.applied = cents;
    }
    let voiced = 0;
    if (at >= 0) {
      let sample;
      if (this.noise) {
        if (this.phase < this.previous) this.lfsr = (this.lfsr >>> 1) | (((this.lfsr ^ (this.lfsr >>> 1)) & 1) << 14);
        this.previous = this.phase;
        sample = (this.lfsr & 1) !== 0 ? 20000 : -20000;
      } else sample = oscillatorHigh(this.wave, this.phase >>> 16);
      if (this.inc2 !== 0 && !this.noise) sample = Math.trunc((sample + oscillatorHigh(this.wave, this.phase2 >>> 16)) / 2);
      if (this.cut < 100) { this.state += shr((sample - this.state) * this.alpha, 15); sample = this.state; }
      voiced = shr(shr(sample * envelope(this.i, this.held, this.attack, this.decay, this.sustain, this.release), 15) * this.level, 15);
    }
    this.phase = (this.phase + this.inc) >>> 0; this.phase2 = (this.phase2 + this.inc2) >>> 0;
    this.i++;
    return voiced;
  }
}

/** The centi values of a curve's points (null when the text is not a curve the server reads). */
function centiPoints(text, samplesPerBar, rate) {
  const points = panPoints(text, samplesPerBar, rate, true);
  return points ? points.map((p) => ({ sample: p.sample, value: Math.sign(p.value) * Math.round(Math.abs(p.value) * 100) })) : null;
}

/** Automation.CurveAt: a value per sample of the take from points (joined by straight lines in the values gainOf gives). */
function curveAt(points, firstBar, samplesPerBar, length, gainOf) {
  const gains = points.map((p) => gainOf(p.value)), curve = new Int32Array(length), origin = (firstBar - 1) * samplesPerBar;
  for (let i = 0, segment = 0; i < length; i++) {
    const absolute = origin + i;
    while (segment + 1 < points.length && absolute >= points[segment + 1].sample) segment++;
    if (absolute < points[0].sample || segment + 1 >= points.length) { curve[i] = absolute < points[0].sample ? gains[0] : gains[gains.length - 1]; continue; }
    const from = points[segment].sample, to = points[segment + 1].sample;
    curve[i] = gains[segment] + Math.trunc(((gains[segment + 1] - gains[segment]) * (absolute - from)) / Math.max(1, to - from));
  }
  return curve;
}

/** Automation.CurveCenti: hundredths per sample; points that are all whole numbers are joined in whole numbers first. */
function curveCenti(points, firstBar, samplesPerBar, length, min, max) {
  if (points.some((p) => p.value % 100 !== 0)) return curveAt(points, firstBar, samplesPerBar, length, (v) => clamp(v, min * 100, max * 100));
  const whole = curveAt(points.map((p) => ({ sample: p.sample, value: p.value / 100 })), firstBar, samplesPerBar, length, (v) => clamp(v, min, max));
  return whole.map((v) => v * 100);
}

const mulShr15 = (x, g) => { const p = x * g; return Number.isSafeInteger(p) ? shr(p, 15) : Number((BigInt(x) * BigInt(g)) >> 15n); };

/**
 * The take of a plain synth block for the bars firstBar..firstBar+bars-1, as SynthRenderer.RenderAsync makes it: { left: Int16Array, right: Int16Array | null } (right is null
 * when no voice is panned: the server writes a mono take; `stereo` overrides it). notes as synthOneVoices reads them.
 */
/**
 * The settings of one note (SynthRenderer.AtNote): attack, decay, sustain and release written as a curve are read at the note's start ("follows": "note"), in the
 * units and clamps of synthOneSettings; a plain number keeps the settings. songSample: the note's start in samples from bar 1.
 */
export function synthOneAtNote(settings, params, songSample, samplesPerBar) {
  const rate = settings.rate, samples = (centi) => Math.trunc((centi * rate) / 100000);
  const at = (name, min, max) => { const v = curveAtSample(textOf(params, name), songSample, samplesPerBar, rate, min, max); return v === null ? null : Math.round(v * 100); };
  const a = at('attack', 1, 5000), d = at('decay', 1, 5000), u = at('sustain', 0, 100), r = at('release', 1, 8000);
  if (a === null && d === null && u === null && r === null) return settings;
  const out = { ...settings };
  if (a !== null) out.attack = Math.max(1, samples(clamp(a, 100, 500000)));
  if (d !== null) out.decay = Math.max(1, samples(clamp(d, 100, 500000)));
  if (u !== null) out.sustain = Math.trunc((clamp(u, 0, 10000) * 32768) / 10000);
  if (r !== null) out.release = Math.max(1, samples(clamp(r, 100, 800000)));
  return out;
}

/** The longest release a note of the block can have, in samples: a release curve reaches its highest point (the pre-roll of a range needs the longest tail). */
export function synthOneLongestRelease(settings, params, samplesPerBar) {
  const points = centiPoints(textOf(params, 'release'), samplesPerBar, settings.rate);
  if (!points || !CURVE.test(textOf(params, 'release'))) return settings.release;
  const top = Math.max(...points.map((p) => clamp(p.value, 100, 800000)));
  return Math.max(settings.release, Math.max(1, Math.trunc((top * settings.rate) / 100000)));
}

export function renderSynthOne(notes, params, { rate, firstBar = 1, bars = 1, samplesPerBar, beatsPerBar = 4, stereo = null }) {
  const length = bars * samplesPerBar;
  const settings = synthOneSettings(params, rate);
  if (!settings.enabled) return { left: new Int16Array(length), right: null };
  const gainText = textOf(params, 'gain'), cutoffText = textOf(params, 'cutoff');
  const gainPoints = CURVE.test(gainText) ? centiPoints(gainText, samplesPerBar, rate) : null;
  if (gainPoints) settings.gain = 32768;   // the voices play at 0 dB, the curve is applied to the sum
  // CurveReader.PerSample on the detune (0..50 cents, a hundredth-cent curve rounded), then hundredths of a cent per sample
  const detuneText = textOf(params, 'detune');
  const detunePoints = CURVE.test(detuneText) ? centiPoints(detuneText, samplesPerBar, rate) : null;
  if (detunePoints) settings.detuneCurve = curveAt(detunePoints, firstBar, samplesPerBar, length, (v) => Math.round(clamp(v, 0, 5000)));
  const { voices, paths } = synthOneVoices(notes, { firstBar, barCount: bars, samplesPerBar, beatsPerBar, rate, tieFrames: tieFramesOf(params) });
  // stereo: the caller may know it from notes outside these bars (a range of a take that is stereo)
  let mix = new Int32Array(length), right = (stereo ?? voices.some((v) => v.pan !== 0)) ? new Int32Array(length) : null;
  voices.forEach((note, index) => {
    const noteSettings = synthOneAtNote(settings, params, (firstBar - 1) * samplesPerBar + note.start, samplesPerBar);   // the envelope curves at the note start
    const voice = new SynthOneVoice(note, paths.get(index), noteSettings, rate), total = voice.total;
    const l = PAN_LEFT[voice.position + PAN_RANGE], r = PAN_RIGHT[voice.position + PAN_RANGE];
    for (let step = 0; step < total; step++) {
      const at = voice.start + step;
      if (at >= length) break;
      const voiced = voice.step();
      if (at < 0) continue;
      if (!right) mix[at] += voiced;
      else { mix[at] += shr(voiced * l, 15); right[at] += shr(voiced * r, 15); }
    }
  });
  const cutoffPoints = CURVE.test(cutoffText) ? centiPoints(cutoffText, samplesPerBar, rate) : null;
  if (cutoffPoints) {
    const curve = curveCenti(cutoffPoints, firstBar, samplesPerBar, length, 40, 20000);
    mix = lowPassCurve(mix, curve, rate); if (right) right = lowPassCurve(right, curve, rate);
  } else if (settings.cutoff < (Math.trunc(rate / 2) - 1) * 100 && settings.cutoff < 1900000) {
    const a = coefficient(settings.cutoff, rate);
    mix = lowPassFixed(mix, a); if (right) right = lowPassFixed(right, a);
  }
  if (gainPoints) {
    const gains = curveAt(gainPoints, firstBar, samplesPerBar, length, gainFromCentiDb);
    for (let i = 0; i < length; i++) { mix[i] = mulShr15(mix[i], gains[i]); if (right) right[i] = mulShr15(right[i], gains[i]); }
  }
  const clip = (x) => Int16Array.from(x, (v) => clamp(v, -32768, 32767));
  return { left: clip(mix), right: right ? clip(right) : null };
}

function lowPassFixed(x, a) {
  const y = new Int32Array(x.length);
  let state = 0;
  for (let i = 0; i < x.length; i++) { state += shr(a * (x[i] - state), 15); y[i] = state; }
  return y;
}

function lowPassCurve(x, centiHz, rate) {
  const y = new Int32Array(x.length);
  let state = 0, a = 0, last = -1;
  for (let i = 0; i < x.length; i++) {
    if (centiHz[i] !== last) { a = coefficient(centiHz[i], rate); last = centiHz[i]; }
    state += shr(a * (x[i] - state), 15); y[i] = state;
  }
  return y;
}

/**
 * The streaming output of the live synth: voices add their integer samples into `left`/`right` (Float64Array), then `finish` runs the block's fixed low pass over the sum (its state
 * kept from block to block), clips to 16 bits and writes floats. A curve on the cutoff or the gain is not followed live (the build preview follows it).
 */
export class SynthOneOutput {
  constructor(settings) {
    const filtered = settings.cutoff < (Math.trunc(settings.rate / 2) - 1) * 100 && settings.cutoff < 1900000;
    this.settings = settings; this.a = filtered ? coefficient(settings.cutoff, settings.rate) : 0; this.stateL = 0; this.stateR = 0;
  }

  finish(sumL, sumR, outL, outR, n) {
    for (let i = 0; i < n; i++) {
      let l = sumL[i] | 0, r = sumR[i] | 0;
      if (this.a) { this.stateL = (this.stateL + shr(this.a * (l - this.stateL), 15)) | 0; this.stateR = (this.stateR + shr(this.a * (r - this.stateR), 15)) | 0; l = this.stateL; r = this.stateR; }
      outL[i] = clamp(l, -32768, 32767) / 32768;
      if (outR !== outL) outR[i] = clamp(r, -32768, 32767) / 32768;
    }
  }
}

/**
 * Adds the next samples of a voice into sums. In a mono take (stereo false) a note goes to both sides as it is; in a stereo take (a note of the take is panned) every note,
 * also one at the middle, goes through the pan table, as the render does.
 */
export function addVoice(voice, sumL, sumR, from, to, stereo = false) {
  const l = PAN_LEFT[voice.position + PAN_RANGE], r = PAN_RIGHT[voice.position + PAN_RANGE], panned = stereo || voice.position !== 0;
  for (let n = from; n < to && !voice.done; n++) {
    const v = voice.step();
    if (panned) { sumL[n] += shr(v * l, 15); sumR[n] += shr(v * r, 15); } else { sumL[n] += v; sumR[n] += v; }
  }
}
