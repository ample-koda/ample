// The sections of the 2.0 effects (width, delay, reverb): the JavaScript twin of Ample.Audio.Voice.SynthPatchReader.ReadWidth, ReadDelay and ReadReverb (src/Ample.Audio/Voice/EffectPatchReader.cs).
// The text of the sections is read with the section reader and the template (spec/templates/<block>.json, its "sections") says what each option is. @ample:effect-sections
import { readSection, sectionStart } from './sections.mjs';
import { readSectionText, forKind, one, percent, indexOf, AmpleError } from './voice-synth-patch.mjs';
import { normalizeUnit } from './unit-values.mjs';
import { syncedSeconds } from './voice-modulators.mjs';
import { serverDb } from './server-int.mjs';
import { knobNames } from './saturation-core.mjs';
import { knobNames as lofiKnobNames } from './lofi-core.mjs';

export const MAX_ECHO_MS = 10000;
/** The longest span of the taps (count x time), in ms (SynthPatchReader.MaxTapSpanMs). */
export const MAX_TAP_SPAN_MS = 30000;

/** The top-level sections of a block body written as text; a problem of the reader is an error. */
export function sectionsOfText(text) {
  const { sections, problems } = readSectionText(text ?? '', readSection, sectionStart);
  if (problems.length) throw new AmpleError(problems[0]);
  return sections;
}

// one section of an effect, written once at most
function single(block, sections, specs, kind) {
  if (sections.filter((s) => s.kind === kind).length > 1) throw new AmpleError(`${block}: there is more than one ${kind} section`);
  return forKind(block, specs, kind, one(sections, kind));
}

// a time as ms (375 ms) or a note value at the song's tempo (1/8d); 0 when empty
export function echoTime(r, name, bpm, beatsPerBar = 4, max = MAX_ECHO_MS) {
  const text = r.text(name);
  if (!text.length) return 0;
  let ms;
  if (text.includes('/') || /bars?$/.test(text)) {
    try { ms = syncedSeconds(text, bpm, beatsPerBar) * 1000; } catch (e) { throw r.fail(e.message); }
  } else {
    let number = normalizeUnit(text, 'ms').trim();
    if (/ms$/i.test(number)) number = number.slice(0, -2).trim();
    ms = /^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/.test(number) ? Number(number) : NaN;
    if (!Number.isFinite(ms)) throw r.fail(`${name} ${text} is not a time in ms or a note value`);
  }
  if (!(ms >= 1 && ms <= max)) throw r.fail(`${name} ${text} is outside 1 to ${max} ms`);
  return ms;
}

/** { mid, side, monoBelowHz } of the image section of a width. */
export function readWidth(block, sections, specs) {
  const image = single(block, sections, specs, 'image');
  return { mid: percent(image, 'mid'), side: percent(image, 'side'), monoBelowHz: image.num('mono-below'), widthText: image.text('width') };
}

/** The options of the echo section a taps section does not use (SynthPatchReader.TapsIgnore); only dry is used. */
const TAPS_IGNORE = ['mode', 'left', 'right', 'pan', 'count'];

/** The settings of the sections of a delay. */
export function readDelay(block, sections, specs, bpm, beatsPerBar = 4) {
  const e = single(block, sections, specs, 'echo'), l = single(block, sections, specs, 'loop'), w = single(block, sections, specs, 'wobble'), d = single(block, sections, specs, 'duck');
  const count = e.num('count');
  if (count !== Math.floor(count)) throw e.fail('count is a whole number');
  const t = single(block, sections, specs, 'taps'), tapCount = t.num('count');
  if (tapCount !== Math.floor(tapCount)) throw t.fail('count is a whole number');
  let taps = null;
  if (tapCount > 0) {
    if (sections.some((s) => s.kind === 'loop' || s.kind === 'wobble' || s.kind === 'duck')) throw t.fail('taps cannot be combined with the loop, wobble or duck section');
    const unused = TAPS_IGNORE.find((name) => e.written(name));
    if (unused) throw t.fail(`taps does not use echo ${unused} (only dry): leave it out`);
    taps = { count: tapCount, timeMs: echoTime(t, 'time', bpm, beatsPerBar), gainStepDb: t.num('gain-step'), pan: percent(t, 'pan'), panStep: percent(t, 'pan-step'),
      pitchStepCents: t.num('pitch-step') };
  }
  return {
    mode: e.choice('mode'), leftMs: echoTime(e, 'left', bpm, beatsPerBar), rightMs: echoTime(e, 'right', bpm, beatsPerBar), pan: percent(e, 'pan'), count, dry: percent(e, 'dry'),
    input: percent(l, 'input'), lowCutHz: l.num('low-cut'), highCutHz: l.num('high-cut'), saturation: percent(l, 'saturation'), wobbleHz: w.num('rate'), wobbleMs: w.num('depth'),
    duck: percent(d, 'amount'), duckReleaseMs: d.num('release'), freeze: l.text('freeze'), taps,
  };
}

/** The settings of the sections of a reverb. */
export function readReverb(block, sections, specs) {
  const room = single(block, sections, specs, 'room'), tone = single(block, sections, specs, 'tone'), reflections = single(block, sections, specs, 'reflections');
  const image = single(block, sections, specs, 'image'), modulation = single(block, sections, specs, 'modulation');
  const model = room.choice('model'), n = model === 'nectar' ? single(block, sections, specs, 'nectar') : null;
  const nectar = n && {
    lowCut: n.num('low-cut'), highCut: n.num('high-cut'), predelay: n.num('predelay'), size: n.num('size'), diffusion: n.num('diffusion'),
    colour: n.num('colour'), decay: n.num('decay'), damping: n.num('damping'), dry: n.num('dry'), wet: n.num('wet'),
    modulationRate: n.num('modulation-rate'), modulationDepth: n.num('modulation-depth'), shape: n.choice('shape'),
  };
  const f = model === 'freeverb' ? single(block, sections, specs, 'freeverb') : null;
  // the stk flavour starts where the STK constructor starts (room size 0.75, damping 0.25: FreeverbKnobs.StkRoomSize and
  // StkDamping in C#) when the knob is not written
  const stk = f && f.choice('flavour') === 'stk';
  const freeverb = f && {
    roomSize: stk && !f.written('room-size') ? 0.75 : f.num('room-size'), damping: stk && !f.written('damping') ? 0.25 : f.num('damping'),
    width: f.num('width'), wet: f.num('wet'), dry: f.num('dry'), freeze: f.text('freeze'), flavour: f.choice('flavour'), mix: f.num('mix'),
  };
  const city = model === 'kcybercity' ? single(block, sections, specs, 'kcybercity') : null;
  const kcybercity = city && { regen: city.num('regen'), position: city.num('position'), dryWet: city.num('dry-wet') };
  const a = model === 'alien-spaceship' ? single(block, sections, specs, 'alien-spaceship') : null;
  const alien = a && {
    regen: a.num('regen'), derez: a.num('derez'), filter: a.num('filter'), early: a.num('early'), position: a.num('position'), wet: a.num('wet'),
  };
  return {
    model, nectar, freeverb, kcybercity, alien,
    seconds: room.num('time'), preDelayMs: room.num('predelay'), damping: percent(room, 'damping'), diffusion: percent(room, 'diffusion'), dry: percent(room, 'dry'),
    lowCutHz: tone.num('low-cut'), highCutHz: tone.num('high-cut'), type: room.choice('type'), colour: percent(tone, 'colour'), early: percent(reflections, 'early'),
    late: percent(reflections, 'late'), width: percent(image, 'width'), modRateHz: modulation.num('rate'), modDepthMs: modulation.num('depth'), freeze: room.text('freeze'),
  };
}

const KNEES = { clean: 0, smooth: 6, vintage: 7, soft: 15 };

/** The settings of the sections of a compressor (twin of SynthPatchReader.ReadCompressor). */
export function readCompressor(block, sections, specs) {
  const curve = single(block, sections, specs, 'curve'), detector = single(block, sections, specs, 'detector'), time = single(block, sections, specs, 'time');
  const key = single(block, sections, specs, 'key'), output = single(block, sections, specs, 'output');
  const knee = curve.text('knee').trim();
  let kneeDb = -1;
  if (knee.length && knee !== 'type') {
    let number = normalizeUnit(knee, 'dB').trim();
    if (/dB$/i.test(number)) number = number.slice(0, -2).trim();
    kneeDb = /^[+-]?(\d+(\.\d*)?|\.\d+)$/.test(number) ? Number(number) : NaN;
    if (!(kneeDb >= 0 && kneeDb <= 24)) throw curve.fail(`knee ${knee} is type or a width from 0 to 24 dB`);
  }
  const type = curve.choice('type');
  return {
    type, kneeDb: kneeDb >= 0 ? kneeDb : KNEES[type] ?? 0, kneeWritten: kneeDb >= 0, rangeDb: curve.num('range'), mode: detector.choice('mode'), windowMs: detector.num('window'),
    link: percent(detector, 'link'), midSide: detector.choice('stereo') === 'mid-side', lookaheadMs: detector.num('lookahead'), holdMs: time.num('hold'),
    autoRelease: time.choice('auto-release') === 'on', keyLowCutHz: key.num('low-cut'), keyHighCutHz: key.num('high-cut'), listen: key.choice('listen') === 'on',
    mix: output.text('mix'), autoGain: output.choice('auto-gain') === 'on',
  };
}

/** The settings of the sections of a chorus (twin of SynthPatchReader.ReadChorus). */
export function readChorus(block, sections, specs, bpm, beatsPerBar = 4) {
  const voices = single(block, sections, specs, 'voices'), lfo = single(block, sections, specs, 'lfo'), stereo = single(block, sections, specs, 'stereo');
  const feedback = single(block, sections, specs, 'feedback'), tone = single(block, sections, specs, 'tone');
  const ensemble = single(block, sections, specs, 'stereo-ensemble');
  const count = voices.num('count');
  if (count !== Math.floor(count)) throw voices.fail('count is a whole number');
  const text = lfo.text('rate').trim();
  let hz = 0;
  if (text.length) {
    if (text.includes('/') || /bars?$/.test(text)) {
      try { hz = 1 / syncedSeconds(text, bpm, beatsPerBar); } catch (e) { throw lfo.fail(e.message); }
    } else {
      let number = normalizeUnit(text, 'Hz').trim();
      if (/Hz$/i.test(number)) number = number.slice(0, -2).trim();
      hz = /^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/.test(number) ? Number(number) : NaN;
      if (!Number.isFinite(hz)) throw lfo.fail(`rate ${text} is not a speed in Hz or a note value`);
    }
    if (!(hz >= 0.01 && hz <= 20)) throw lfo.fail(`rate ${text} is outside 0.01 to 20 Hz`);
  }
  return {
    count, delayMs: voices.num('delay'), dry: voices.written('dry') ? percent(voices, 'dry') : null,
    rateHz: hz, shape: lfo.choice('shape'), spread: percent(stereo, 'spread'), phaseDeg: stereo.num('phase'),
    feedback: percent(feedback, 'amount'), lowCutHz: tone.num('low-cut'), highCutHz: tone.num('high-cut'),
    model: voices.choice('model'), ensembleDepth: percent(ensemble, 'depth'), ensembleLevel: percent(ensemble, 'level'),
  };
}

/** Rounds half to even, as Math.Round of .NET does (Math.round of JavaScript rounds a half up). */
export function roundHalfEven(x) {
  const r = Math.round(x);
  return Math.abs(x % 1) === 0.5 && r % 2 !== 0 ? r - 1 : r;
}

/** A number outside its range is an error (AMP5351, as Effects.Refuse of the build); a curve (auto, lfo, env) is held to its range by the curve reader. */
export function refuseRange(block, name, value, min, max, suffix) {
  const text = String(value ?? '').trim().replace(/^"|"$/g, '').trim();
  if (!text || /^(auto|lfo|env)\(/.test(text)) return;
  const v = serverDb(text, min);
  if (v < min || v > max) throw new AmpleError(`${block}: ${name} ${text} is outside ${min} to ${max} ${suffix}`);
}

/** The most bands of a peq. */
export const MAX_PEQ_BANDS = 8;

// a number of text (with its unit) or a curve, checked against a range; empty stays empty (twin of SynthPatchReader.PeqValue)
function peqValue(r, name, unit, min, max) {
  const text = r.text(name).trim();
  if (!text.length || /^\s*(auto|lfo|env|fadein|fadeout)\(/.test(text)) return text;
  let number = unit ? normalizeUnit(text, unit).trim() : text;
  if (unit && number.toLowerCase().endsWith(unit.toLowerCase())) number = number.slice(0, -unit.length).trim();
  const v = /^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/.test(number) ? Number(number) : NaN;
  if (!Number.isFinite(v)) throw r.fail(`${name} ${text} is not a number or a curve`);
  if (v < min || v > max) throw r.fail(`${name} ${text} is outside ${min} to ${max}`);
  return number;
}

/** The settings of the sections of a peq (twin of SynthPatchReader.ReadPeq): { bands: [{ number, type, hz, gain, q, off, slope, stereo, dynamic, ... }], outputGainDb }. */
export function readPeq(block, sections, specs) {
  const bands = [];
  for (const s of sections.filter((x) => x.kind === 'band').sort((a, b) => indexOf(block, a, MAX_PEQ_BANDS, 'band') - indexOf(block, b, MAX_PEQ_BANDS, 'band'))) {
    const number = indexOf(block, s, MAX_PEQ_BANDS, 'band');
    if (bands.some((b) => b.number === number)) throw new AmpleError(`${block}: band ${number} is written twice`);
    const r = forKind(block, specs, 'band', s), type = r.choice('type'), slope = Number(r.choice('slope'));
    if (type === 'bandpass' && (slope === 6 || slope === 18)) throw r.fail(`slope ${slope} is not for a bandpass (12, 24, 36 or 48)`);
    bands.push({
      number, type, hz: peqValue(r, 'hz', 'Hz', 20, 20000), gain: peqValue(r, 'gain', 'dB', -24, 24), q: peqValue(r, 'q', '', 0.1, 18), off: r.choice('enabled') === 'off', slope,
      stereo: r.choice('stereo'), dynamic: r.choice('dynamic'), thresholdDb: r.num('threshold'), ratio: r.num('ratio'), attackMs: r.num('attack'), releaseMs: r.num('release'),
    });
  }
  const phase = single(block, sections, specs, 'phase');
  return {
    bands, outputGainDb: single(block, sections, specs, 'output').num('gain'), linear: phase.choice('mode') === 'linear', quality: phase.choice('quality'),
    followCurves: phase.choice('follow-curves') === 'on',
  };
}

/** The settings of the sections of an eq (twin of SynthPatchReader.ReadEq). */
export function readEq(block, sections, specs) {
  const band = (kind, minHz, maxHz, fallbackQ) => {
    const r = single(block, sections, specs, kind), q = peqValue(r, 'q', '', 0.1, 18), number = Number.parseFloat(q);
    return { gain: peqValue(r, 'gain', 'dB', -12, 12), hz: peqValue(r, 'hz', 'Hz', minHz, maxHz), q, qValue: Number.isFinite(number) ? number : fallbackQ };
  };
  return {
    low: band('low', 40, 2000, 0.7071), mid: band('mid', 20, 20000, 0.8), high: band('high', 1000, 12000, 0.7071),
    outputGainDb: single(block, sections, specs, 'output').num('gain'),
  };
}

/** The settings of the sections of a limiter (twin of SynthPatchReader.ReadLimiter). */
export function readLimiter(block, sections, specs) {
  const input = single(block, sections, specs, 'input'), time = single(block, sections, specs, 'time'), curve = single(block, sections, specs, 'curve');
  const detector = single(block, sections, specs, 'detector'), clip = single(block, sections, specs, 'clip'), key = single(block, sections, specs, 'key');
  const output = single(block, sections, specs, 'output');
  return {
    gain: input.text('gain'), attackMs: time.num('attack'), holdMs: time.num('hold'), autoRelease: time.choice('auto-release') === 'on', curve: time.choice('curve'),
    kneeDb: curve.num('knee'), truePeak: detector.choice('true-peak') === 'on', oversample: Number(detector.choice('oversample')), link: percent(detector, 'link'),
    clipAmount: percent(clip, 'amount'), clipShape: clip.choice('shape'), keyLowCutHz: key.num('low-cut'), keyHighCutHz: key.num('high-cut'), listen: key.choice('listen') === 'on',
    mix: output.text('mix'), autoGain: output.choice('auto-gain') === 'on',
  };
}

/** The settings of the sections of a gate (twin of SynthPatchReader.ReadGate). */
export function readGate(block, sections, specs) {
  const curve = single(block, sections, specs, 'curve'), detector = single(block, sections, specs, 'detector'), key = single(block, sections, specs, 'key');
  const output = single(block, sections, specs, 'output');
  return {
    ratio: curve.num('ratio'), kneeDb: curve.num('knee'), rangeDb: curve.num('range'), hysteresisDb: curve.num('hysteresis'), mode: detector.choice('mode'),
    windowMs: detector.num('window'), link: percent(detector, 'link'), lookaheadMs: detector.num('lookahead'), keyLowCutHz: key.num('low-cut'), keyHighCutHz: key.num('high-cut'),
    listen: key.choice('listen') === 'on', mix: output.text('mix'),
  };
}

/** { model, knobs } of the sections of a distortion: the saturation model and its knobs in the plugin's order (null knobs for the model ample, the flat options). */
export function readDistortion(block, sections, specs) {
  const model = single(block, sections, specs, 'saturation').choice('model');
  if (model === 'ample' || model === '') return { model: 'ample', knobs: null };
  if (knobNames(model).length === 0) return { model, knobs: [] };   // a model without knobs has no section
  const r = single(block, sections, specs, model);
  return { model, knobs: knobNames(model).map((name) => r.num(name)) };
}

/** { model, knobs } of the sections of a bitcrusher: the lo-fi model and its knobs in the plugin's order (null knobs for the model ample, the flat options). */
export function readBitcrusher(block, sections, specs) {
  const model = single(block, sections, specs, 'crusher').choice('model');
  if (model === 'ample' || model === '') return { model: 'ample', knobs: null };
  const r = single(block, sections, specs, model);
  return { model, knobs: lofiKnobNames(model).map((name) => r.num(name)) };
}
