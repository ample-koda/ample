// The synth 2.0 (plan instrument-depth ID06): the JavaScript twin of Ample.Audio.Voice.SynthEngine. The voice allocator decides which notes sound where,
// every voice runs the oscillators with unison, the filters, the envelopes and LFOs and the modulation matrix, then the amplifier envelope.
// Shared corpus: spec-tests/voice-synth/cases.json (samples within 1e-9). @ample:voice-synth
import { curveAt } from './note-curves.mjs';
import { glideCents } from './fixed-math.mjs';
import { allocateVoices, pitchAt, envelopeLevel, envelopeTimes, DEFAULT_ENVELOPE, NECTAR_TAIL_LENGTH_MS } from './voice-core.mjs';
import { renderOscillators } from './voice-oscillators.mjs';
import { addFm } from './voice-fm.mjs';
import { cutoffFor, createFilterBank } from './voice-filters.mjs';
import { createShaper, shaperActive } from './voice-shaper.mjs';
import { multiEnvelopeLevel, lfoValue, lfoRunner, modOutput } from './voice-modulators.mjs';
import {
  MOD_SOURCES, modSourceIndex, createModMatrix, findModDestination, applyModDestination, modKey, modAge, modRandom, accentValue, createEnvelopeFollower,
} from './voice-modmatrix.mjs';
import { requireMath } from './sample-math.mjs';
import { roundHalfEven } from './effect-sections.mjs';
import { tuningCentsAt } from './voice-tuning.mjs';

const MAX = Number.MAX_SAFE_INTEGER;   // "held to the end" (long.MaxValue in C#)
const MASK = (1n << 64n) - 1n;
const DECLICK_MS = 3;
// frames past the last audible one that are still rendered: more than the look-ahead of the 4x oversampling (oscillators and FM). options.audibleMargin
// replaces it in the tests (Infinity: every frame to the end of the chain).
export const AUDIBLE_MARGIN = 256;
const idx = (name) => modSourceIndex(name);
const SRC_velocity = idx('velocity');
const SRC_release_velocity = idx('release-velocity');
const SRC_key = idx('key');
const SRC_x = idx('x');
const SRC_y = idx('y');
const SRC_pressure = idx('pressure');
const SRC_timbre = idx('timbre');
const SRC_random = idx('random');
const SRC_constant = idx('constant');
const SRC_accent = idx('accent');
const SRC_age = idx('age');
const SRC_follow = idx('follow');
const MACRO_SOURCE = [1, 2, 3, 4, 5, 6, 7, 8].map((k) => idx(`macro${k}`));
const ENV_SOURCE = [1, 2, 3, 4, 5, 6, 7, 8].map((k) => idx(`env${k}`)), LFO_SOURCE = [1, 2, 3, 4, 5, 6, 7, 8].map((k) => idx(`lfo${k}`));

export { glideCents } from './fixed-math.mjs';

const rawEnv = (def, frame, gateRel, rate, seg, M) => {
  if (!def) return 0;
  if (def.multi) return multiEnvelopeLevel(def.multi, frame, gateRel, rate, 0, M);
  return def.adsr ? envelopeLevel(def.adsr, frame, gateRel, rate, seg.velocity, seg.note, 0, M) : 0;
};
const envValue = (def, frame, gateRel, rate, seg, M) => modOutput(rawEnv(def, frame, gateRel, rate, seg, M), def?.bipolar ?? false, def?.invert ?? false);

// the controllers the slots read (as a source or via), each one read from the clip at a frame of the take (twin of SynthEngine.FillCc)
const ccUsedOf = (mods) => [...new Set(mods.flatMap((m) => [m.source, m.via]).filter((s) => s && /^cc[0-9]+$/.test(s)))].map((s) => [modSourceIndex(s), Number(s.slice(2))]);
function fillCc(values, used, cc, frame) { for (const [index, number] of used) values[index] = cc ? cc.value(number, frame, 0) : 0; }

function fillNote(values, patch, seg, note, noteIndex, seed) {
  values[SRC_velocity] = seg.velocity / 127;
  values[SRC_release_velocity] = seg.velocity / 127;
  values[SRC_key] = modKey(seg.note);
  values[SRC_x] = note.x ?? 0;
  values[SRC_y] = note.y ?? 0;
  values[SRC_pressure] = note.pressure ?? 0;
  values[SRC_timbre] = note.timbre ?? 0;
  values[SRC_random] = modRandom(seed, noteIndex);
  values[SRC_constant] = 1;
  values[SRC_accent] = accentValue(patch.accent, seg.velocity);
  for (let m = 0; m < 8; m++) values[MACRO_SOURCE[m]] = patch.macros?.[m]?.value ?? 0;
}

const offsetOf = (matrix, path) => (matrix.destinations.includes(path) ? matrix.offsetOf(path) : null);
const dest = (path, counts) => findModDestination(path, counts);

/**
 * Renders the notes of a patch into { left, right } Float64Arrays (twin of SynthEngine.Render). seed is a BigInt or a number.
 * options.part { index, count }: only the voice chains whose number modulo count is index, each into its own buffer: { chains: [{ index, from, left, right }] }.
 * mixSynthChains adds the chains of all parts in the order of their numbers, which gives the same samples as one render.
 * The maths is the patch's: readSynthPatch keeps the block's (#2515); a patch without one is refused (#2707).
 */
export function renderSynth(patch, notes, frames, rate, seed, options = {}) {
  const M = requireMath(patch.maths);
  const { bpm = 120, beatsPerBar = 4, songStart = 0, sidechain = null, tables = null, samples = null, operatorSamples = null, filterCurves = null, cc = null } = options;
  const tuning = options.tuning ?? null;   // the cents of every key (voice-tuning.mjs), or null for equal temperament
  const audibleMargin = options.audibleMargin ?? AUDIBLE_MARGIN;
  const part = options.part ?? null, parts = [];
  frames = Math.max(0, frames);
  const left = new Float64Array(part ? 0 : frames), right = new Float64Array(part ? 0 : frames);
  if (!notes.length || frames <= 0) return part ? { chains: parts } : { left, right };
  const ampRelease = Math.ceil((Math.max(0, patch.amp.release ?? DEFAULT_ENVELOPE.release) + (patch.amp.noteEnd === 'nectar' ? NECTAR_TAIL_LENGTH_MS : 0)) * rate / 1000);
  const settings = { ...patch.voice, releaseFrames: ampRelease, accentThreshold: patch.accent?.threshold ?? 128,
    fadeFrames: roundHalfEven((patch.voice?.rules?.fadeOutMs ?? 0) * rate / 1000) };
  const events = [];
  notes.forEach((n, id) => {
    const channel = n.channel ?? 0;
    events.push({ frame: n.start, kind: 'on', note: n.pitch, velocity: n.velocity, channel, id });
    events.push({ frame: n.start + Math.max(1, n.held), kind: 'off', note: n.pitch, velocity: 0, channel, id });
  });
  const segments = allocateVoices(events, settings, M), noteOf = new Map();
  notes.forEach((n, i) => { const key = `${n.start}:${n.pitch}`; if (!noteOf.has(key)) noteOf.set(key, i); });
  const noteIndexOf = segments.map((s) => s.source ?? noteOf.get(`${s.start}:${s.note}`) ?? 0);
  const times = envelopeTimes(segments, patch.amp, rate, M);
  const follow = new Float64Array(frames);
  if (sidechain) {
    const f = createEnvelopeFollower(patch.followAttackMs ?? 5, patch.followReleaseMs ?? 100, rate, M);
    for (let i = 0; i < frames; i++) follow[i] = f.process(i < sidechain.length ? sidechain[i] : 0);
  }
  const p = { M, patch, settings, segments, times, notes, noteIndexOf, rate, seed: BigInt(seed), bpm, beatsPerBar, songStart, follow, tables, samples, operatorSamples,
    filterCurves, cc, audibleMargin, tuning };
  const declick = Math.max(1, Math.round(DECLICK_MS * rate / 1000));
  const chains = [], chainOf = new Map();
  segments.forEach((s, i) => {
    const key = `${s.slot}:${times[i][0]}`;
    if (!chainOf.has(key)) { chainOf.set(key, chains.length); chains.push([]); }
    chains[chainOf.get(key)].push(i);
  });
  const next = new Array(segments.length).fill(-1), following = new Map();
  for (let i = segments.length - 1; i >= 0; i--) { next[i] = following.get(segments[i].slot) ?? -1; following.set(segments[i].slot, i); }
  for (let c = 0; c < chains.length; c++) {
    if (part && c % part.count !== part.index) continue;
    const chain = chains[c], first = segments[chain[0]], last = segments[chain.at(-1)], lead = notes[noteIndexOf[chain[0]]];
    const amp = lead.releaseMs != null && lead.releaseMs >= 0 ? { ...patch.amp, release: lead.releaseMs } : patch.amp;
    const release = Math.ceil((Math.max(0, amp.release ?? DEFAULT_ENVELOPE.release) * 4 + (amp.noteEnd === 'nectar' ? NECTAR_TAIL_LENGTH_MS : 0)) * rate / 1000), after = next[chain.at(-1)];
    const fade = last.cut === true || (after >= 0 && segments[after].start === last.end && times[after][0] === segments[after].start && times[after][2] === 0);
    const fadeAt = last.fadeAt ?? MAX;   // a new note made it fade
    const cut = Math.min(fade ? last.end + declick : last.end, fadeAt === MAX ? MAX : fadeAt + settings.fadeFrames);
    const end = Math.min(cut, last.gateOff === MAX ? MAX : last.gateOff + release);
    const from = Math.max(0, first.start), to = Math.min(end, frames);
    if (to <= from) continue;
    if (!part) { renderChain(p, chain, amp, from, to, last.end, fade ? declick : 0, left, right, from, fadeAt); continue; }
    const own = { index: c, from, left: new Float64Array(to - from), right: new Float64Array(to - from) };
    renderChain(p, chain, amp, from, to, last.end, fade ? declick : 0, own.left, own.right, 0, fadeAt);
    parts.push(own);
  }
  return part ? { chains: parts } : { left, right };
}

/** The sum of the chains of renderSynth parts into { left, right } of frames, in the order of the chain numbers (the order of one render). */
export function mixSynthChains(partResults, frames) {
  const left = new Float64Array(frames), right = new Float64Array(frames);
  const chains = partResults.flatMap((r) => r.chains).sort((a, b) => a.index - b.index);
  for (const c of chains) {
    for (let i = 0; i < c.left.length; i++) { left[c.from + i] += c.left[i]; right[c.from + i] += c.right[i]; }
  }
  return { left, right };
}

// out: left and right, where frame f of the take is at f - from + outAt; fadeAt: the frame a new note made the last note fade from (MAX for none)
function renderChain(p, chain, ampSpec, from, to, lastEnd, declick, left, right, outAt, fadeAt = MAX) {
  const { M, patch, rate, segments, times, notes, noteIndexOf } = p, n = to - from;
  const filters = patch.filters ?? [], fc = filters.length;
  const counts = { oscillators: patch.oscillators.length, filters: fc, envelopes: 8, lfos: 8 };
  const envStart = times[chain[0]][0], startLevel = times[chain[0]][2], head = segments[chain[0]];
  const values = new Float64Array(MOD_SOURCES.length);
  const envs = [0, 1, 2, 3, 4, 5, 6, 7].map((k) => patch.envelopes?.[k] ?? null), lfoSpecs = [0, 1, 2, 3, 4, 5, 6, 7].map((k) => patch.lfos?.[k] ?? null);
  const depth = new Array(8).fill(1), mods = patch.mods ?? [];
  const start = createModMatrix(mods, rate, M), ccUsed = ccUsedOf(mods);
  fillCc(values, ccUsed, p.cc, from);
  fillNote(values, patch, head, notes[noteIndexOf[chain[0]]], noteIndexOf[chain[0]], p.seed);
  for (let k = 0; k < 8; k++) {
    values[ENV_SOURCE[k]] = envValue(envs[k], 0, MAX, rate, head, M);
    values[LFO_SOURCE[k]] = lfoSpecs[k] ? lfoValue(lfoSpecs[k], 0, p.songStart + from, rate, p.bpm, p.beatsPerBar, M) : 0;
  }
  start.evaluate(values);
  for (let k = 0; k < 8; k++) {
    const e = envs[k]?.adsr;
    if (e) {
      const t = (name, current) => { const o = offsetOf(start, `env${k + 1}.${name}`); return o === null ? current : applyModDestination(dest(`env${k + 1}.${name}`, counts), current, o, M); };
      envs[k] = { ...envs[k], adsr: { ...e, delay: t('delay', e.delay ?? 0), attack: t('attack', e.attack ?? 2), hold: t('hold', e.hold ?? 0),
          decay: t('decay', e.decay ?? 200), sustain: t('sustain', e.sustain ?? 1), release: t('release', e.release ?? 50) } };
    }
    if (lfoSpecs[k]) {
      let l = lfoSpecs[k];
      const ro = offsetOf(start, `lfo${k + 1}.rate`), wo = offsetOf(start, `lfo${k + 1}.width`);
      if (!l.sync && ro !== null) l = { ...l, rateHz: applyModDestination(dest(`lfo${k + 1}.rate`, counts), l.rateHz ?? 1, ro, M) };
      if (wo !== null) l = { ...l, width: applyModDestination(dest(`lfo${k + 1}.width`, counts), l.width ?? 0.5, wo, M) };
      lfoSpecs[k] = l;
    }
  }
  const lfoRun = lfoSpecs.map((l) => (l ? lfoRunner(l, rate, p.bpm, p.beatsPerBar, M) : null));
  const matrix = createModMatrix(mods, rate, M), offsets = {};
  for (const d of matrix.destinations) offsets[d] = new Float64Array(n);
  const pitchOf = new Float64Array(n), ampLevel = new Float64Array(n), segAt = new Int32Array(n);
  let at = 0, lastSi = -1;
  const laneOf = matrix.destinations.map((d) => offsets[d]), nd = laneOf.length;
  const depthAt = [0, 1, 2, 3, 4, 5, 6, 7].map((k) => matrix.destinations.indexOf(`lfo${k + 1}.depth`)), depthDest = [0, 1, 2, 3, 4, 5, 6, 7].map((k) => dest(`lfo${k + 1}.depth`, counts));
  const envOn = [], lfoOn = [];
  for (let k = 0; k < 8; k++) {
    if (envs[k]) envOn.push(k); else values[ENV_SOURCE[k]] = envValue(null, 0, MAX, rate, head, M);
    if (lfoSpecs[k]) lfoOn.push(k); else values[LFO_SOURCE[k]] = 0;
  }
  const depthOn = [0, 1, 2, 3, 4, 5, 6, 7].filter((k) => depthAt[k] >= 0), ccAny = ccUsed.length > 0;
  // the stretch and the amp level of every frame first: the amp level depends on nothing else
  for (let i = 0; i < n; i++) {
    const f = from + i;
    while (at + 1 < chain.length && segments[chain[at + 1]].start <= f) at++;
    const si = chain[at], seg = segments[si], gateRel = seg.gateOff === MAX ? MAX : seg.gateOff - envStart;
    segAt[i] = si;
    ampLevel[i] = envelopeLevel(ampSpec, f - envStart, gateRel, rate, seg.velocity, seg.note, startLevel, M);
    if (declick > 0 && f >= lastEnd) ampLevel[i] *= 1 - (f - lastEnd + 1) / (declick + 1);
    if (f >= fadeAt) ampLevel[i] *= 1 - (f - fadeAt + 1) / (p.settings.fadeFrames + 1);
  }
  // from the frame where the amp level stays 0 to the end the chain adds 0 (every factor of the level is finite): the matrix, oscillators, operators and
  // filters stop AUDIBLE_MARGIN frames later, past the look-ahead of the oversampling, so every frame before it has the same samples as a render to the end
  let silentFrom = n;
  while (silentFrom > 0 && ampLevel[silentFrom - 1] === 0) silentFrom--;
  // An oscillator or filter that gives NaN or Infinity after that frame put NaN into the output before (0 x Infinity); now those frames are not rendered.
  const m = Math.min(n, silentFrom + p.audibleMargin);
  for (let i = 0; i < m; i++) {
    const f = from + i, si = segAt[i], ni = noteIndexOf[si], seg = segments[si], note = notes[ni];
    if (si !== lastSi || note.curves) { fillNote(values, patch, seg, note, ni, p.seed); lastSi = si; }
    let curveCents = 0;
    if (note.curves) {
      // a curve inside the note replaces the value of the mark from the note start on (positions are beats from there)
      const micro = ((f - note.start) * 1_000_000 * p.bpm) / (60 * rate), c = note.curves;
      if (c.x) values[SRC_x] = curveAt(c.x, micro) / 100;
      if (c.y) values[SRC_y] = curveAt(c.y, micro) / 100;
      if (c.pressure) values[SRC_pressure] = curveAt(c.pressure, micro) / 100;
      if (c.timbre) values[SRC_timbre] = (curveAt(c.timbre, micro) - 50) / 50;
      if (c.pitch) curveCents = curveAt(c.pitch, micro);
    }
    const gateRel = seg.gateOff === MAX ? MAX : seg.gateOff - envStart;
    for (let a = 0; a < envOn.length; a++) { const k = envOn[a]; values[ENV_SOURCE[k]] = envValue(envs[k], f - envStart, gateRel, rate, seg, M); }
    for (let a = 0; a < lfoOn.length; a++) { const k = lfoOn[a]; values[LFO_SOURCE[k]] = lfoRun[k](f - from, p.songStart + f) * depth[k]; }
    values[SRC_age] = modAge((f - from) / rate);
    values[SRC_follow] = p.follow[Math.min(f, p.follow.length - 1)];
    if (ccAny) fillCc(values, ccUsed, p.cc, f);
    matrix.evaluate(values);
    for (let j = 0; j < nd; j++) laneOf[j][i] = matrix.offsets[j];
    for (let a = 0; a < depthOn.length; a++) { const k = depthOn[a]; depth[k] = applyModDestination(depthDest[k], 1, matrix.offsets[depthAt[k]], M); }
    const slide = note.slide ? glideCents(note.pitch, f, note.slide) / 100 : 0;
    let key = pitchAt(seg, f, p.settings, M);
    if (p.tuning) key += tuningCentsAt(p.tuning, key) / 100;
    pitchOf[i] = key + (note.fine ?? 0) / 100 + slide + curveCents / 100;
  }
  const lane = (path, base) => {
    const o = offsets[path];
    if (!o) return null;
    const d = dest(path, counts), v = new Float64Array(n);
    for (let i = 0; i < m; i++) v[i] = applyModDestination(d, base, o[i], M);
    return v;
  };
  const lanes = {};
  const names = { pitch: 'pitch', fine: 'fine', levelDb: 'level', pan: 'pan', width: 'width', position: 'position', phase: 'phase', ring: 'ring',
      am: 'am', detune: 'unison.detune', spread: 'unison.spread', blend: 'unison.blend', pitchSpread: 'unison.pitch-spread' };
  const base = (o, key) => ({ pitch: o.semitones ?? 0, fine: o.cents ?? 0, levelDb: o.levelDb ?? 0, pan: o.pan ?? 0, width: o.pulseWidth ?? 50,
      position: o.tablePosition ?? 0, phase: o.phase ?? 0, ring: o.ringMix ?? 100, am: o.amDepth ?? 100,
    detune: o.unison?.detune ?? 0, spread: o.unison?.spread ?? 0, blend: o.unison?.blend ?? 100, pitchSpread: o.unison?.pitchSpread ?? 0 })[key];
  for (const key of Object.keys(names)) lanes[key] = patch.oscillators.map((o, i) => lane(`osc${i + 1}.${names[key]}`, base(o, key)));
  const ampPitch = offsets['amp.pitch'] ?? null, ampPitchDest = dest('amp.pitch', counts);
  const groups = patch.oscillators.map((_, i) => ((patch.oscillatorFilter?.[i] ?? 1) === 2 ? 1 : 0));
  const seed = BigInt.asUintN(64, p.seed ^ ((BigInt(head.start + 1) * 0x9E3779B97F4A7C15n) & MASK));
  const osc = renderOscillators(patch.oscillators, (f) => pitchOf[f] + (ampPitch ? applyModDestination(ampPitchDest, 0, ampPitch[f], M) : 0), m, rate,
      seed, p.songStart + from, p.tables, p.samples, lanes, groups, M);
  // the FM operators sound beside the oscillators, each into the filter it names or past the filters
  let directLeft = null, directRight = null;
  if (patch.fm) {
    if (patch.fm.operators.some((o) => o.filter === 'off')) { directLeft = new Float64Array(n); directRight = new Float64Array(n); }
    const fmFrame = (i) => {
      const s = segments[segAt[i]], gate = s.gateOff === MAX ? MAX : s.gateOff - envStart;
      return { pitch: pitchOf[i] + (ampPitch ? applyModDestination(ampPitchDest, 0, ampPitch[i], M) : 0), envelopeFrame: from + i - envStart, gateOff: gate, velocity: s.velocity, note: s.note };
    };
    addFm(patch.fm, fmFrame, m, rate, { left: osc.left, right: osc.right, left2: osc.left2, right2: osc.right2, directLeft, directRight },
      { tables: p.tables, samples: p.operatorSamples, seed, startFrame: p.songStart + from, moves: offsets }, M);
  }
  if ((patch.dcBlockHz ?? 0) > 0) {
    // a one-pole DC blocker: y = x - x1 + R y1, R = e^(-2 pi f / rate), its state from rest at the start of the chain
    const pole = M.exp(-2 * Math.PI * patch.dcBlockHz / rate);
    for (const channel of [osc.left, osc.right, osc.left2, osc.right2]) {
      let x1 = 0, y1 = 0;
      for (let i = 0; i < m; i++) {
        const y = channel[i] - x1 + pole * y1;
        x1 = channel[i];
        channel[i] = y1 = y;
      }
    }
  }
  const mk = () => (fc === 0 ? null : createFilterBank(filters.map((f) => f.spec), patch.filterRouting ?? 'serial', patch.filterMix ?? 100, rate));
  const bankL = mk(), bankR = mk(), cutoffs = new Array(Math.max(1, fc)).fill(0), resonances = new Array(Math.max(1, fc)).fill(0);
  const moved = filters.map((_, k) => ['cutoff', 'resonance', 'drive', 'gain', 'vowel'].map((name) => offsets[`filter${k + 1}.${name}`] ?? null));
  const mixLane = offsets['filters.mix'] ?? null, levelLane = offsets['amp.level'] ?? null, panLane = offsets['amp.pan'] ?? null;
  let gain = M.exp10((patch.gainDb ?? -6) / 20);
  if ((patch.volume ?? 1) !== 1) gain *= patch.volume;
  // the shaper, and its drive, bias and mix as the matrix moves them (a shaper written at mix 0 runs when a slot opens it)
  const sDrive = offsets['shaper.drive'] ?? null, sBias = offsets['shaper.bias'] ?? null, sMix = offsets['shaper.mix'] ?? null, shapeMoves = !!(sDrive || sBias || sMix);
  const shapeL = patch.shaper && (shaperActive(patch.shaper) || sMix) ? createShaper(patch.shaper, M) : null;
  const shapeR = shapeL ? createShaper(patch.shaper, M) : null, shapeAfter = !!patch.shaper?.after;
  const sc = { ...counts, shaper: true }, sDriveDest = dest('shaper.drive', sc), sBiasDest = dest('shaper.bias', sc), sMixDest = dest('shaper.mix', sc);
  const shapeOne = (w, x, i) => (!shapeMoves ? w(x) : w(x,
    sDrive ? applyModDestination(sDriveDest, patch.shaper.driveDb, sDrive[i], M) : patch.shaper.driveDb,
    sBias ? applyModDestination(sBiasDest, patch.shaper.bias, sBias[i], M) : patch.shaper.bias,
    sMix ? applyModDestination(sMixDest, patch.shaper.mix, sMix[i], M) : patch.shaper.mix));
  const viaDest = filters.map((_, k) => Object.fromEntries(['cutoff', 'resonance', 'drive', 'gain', 'vowel'].map((name) => [name, dest(`filter${k + 1}.${name}`, counts)])));
  const cutMemo = filters.map(() => ({ spec: null, note: NaN, velocity: NaN, envelope: NaN, cut: 0 }));
  const via = (k, name, i, current, m) => (m ? applyModDestination(viaDest[k][name], current, m[i], M) : current);
  const fCurves = filters.map((_, k) => p.filterCurves?.[k] ?? null), mixDest = dest('filters.mix', counts), levelDest = dest('amp.level', counts), panDest = dest('amp.pan', counts);
  for (let i = 0; i < m; i++) {
    const f = from + i, seg = segments[segAt[i]], note = notes[noteIndexOf[segAt[i]]];
    let l = osc.left[i], r = osc.right[i];
    if (shapeL && !shapeAfter) { l = shapeOne(shapeL, l, i); r = shapeOne(shapeR, r, i); }
    if (bankL) {
      const gateRel = seg.gateOff === MAX ? MAX : seg.gateOff - envStart;
      for (let k = 0; k < fc; k++) {
        const def = filters[k], fcv = fCurves[k], cutCurve = fcv ? fcv[0] : undefined, resCurve = fcv ? fcv[1] : undefined, spec = cutCurve ? { ...def.spec, cutoff: cutCurve[f] } : def.spec;
        const envelope = def.env >= 1 && def.env <= 8 ? rawEnv(envs[def.env - 1], f - envStart, gateRel, rate, seg, M) : 0;
        const memo = cutMemo[k];
        if (memo.spec !== spec || memo.note !== seg.note || memo.velocity !== seg.velocity || !Object.is(memo.envelope, envelope)) {
          memo.spec = spec; memo.note = seg.note; memo.velocity = seg.velocity; memo.envelope = envelope; memo.cut = cutoffFor(spec, seg.note, seg.velocity, envelope, rate);
        }
        let cut = memo.cut;
        if ((note.cut ?? 100) < 100) cut *= M.exp2((Math.min(100, Math.max(0, note.cut)) - 100) / 100 * 6);
        const mk = moved[k], mc = mk[0], mr = mk[1], md = mk[2], mg = mk[3], mv = mk[4];
        const vd = viaDest[k], resBase = resCurve ? resCurve[f] : spec.resonance ?? 0;
        cutoffs[k] = mc ? applyModDestination(vd.cutoff, cut, mc[i], M) : cut;
        resonances[k] = mr ? applyModDestination(vd.resonance, resBase, mr[i], M) : resBase;
        if (md || mg || mv) {
          const dr = via(k, 'drive', i, spec.drive ?? 0, md), g = via(k, 'gain', i, spec.gainDb ?? 0, mg), vo = via(k, 'vowel', i, spec.vowel ?? 0, mv);
          bankL.set(k, dr, g, vo);
          bankR.set(k, dr, g, vo);
        }
      }
      if (mixLane) { const m = applyModDestination(mixDest, patch.filterMix ?? 100, mixLane[i], M); bankL.setMix(m); bankR.setMix(m); }
      const outL = bankL.process(l, osc.left2[i], cutoffs, resonances), outR = bankR.process(r, osc.right2[i], cutoffs, resonances);
      l = outL;
      r = outR;
    } else { l += osc.left2[i]; r += osc.right2[i]; }
    if (shapeL && shapeAfter) { l = shapeOne(shapeL, l, i); r = shapeOne(shapeR, r, i); }
    if (directLeft) { l += directLeft[i]; r += directRight[i]; }
    let level = ampLevel[i] * gain;
    if (levelLane) level *= M.exp10(applyModDestination(levelDest, 0, levelLane[i], M) / 20);
    if (note.gainDb) level *= M.exp10(note.gainDb / 20);
    const pan = Math.max(-1, Math.min(1, ((panLane ? applyModDestination(panDest, 0, panLane[i], M) : 0) + (note.pan ?? 0)) / 100));
    const gl = pan === 0 ? 1 : M.cos((pan + 1) * Math.PI / 4) * Math.sqrt(2), gr = pan === 0 ? 1 : M.sin((pan + 1) * Math.PI / 4) * Math.sqrt(2);
    left[outAt + i] += l * level * gl;
    right[outAt + i] += r * level * gr;
  }
}
