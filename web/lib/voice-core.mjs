// The core of the voice engine (plan instrument-depth ID01): the JavaScript twin of Ample.Audio.Voice (VoiceAllocator, Envelope, VoiceEngine.EnvelopeTimes).
// Shared corpus: spec-tests/voice-core/cases.json (voices exactly, levels within 1e-9). @ample:voice-core
// M, the last argument of every function that makes a level or a pitch: the block's maths (sample-math.mjs, #2515), required (#2707)
import { requireMath } from './sample-math.mjs';
import { VoiceFate, fateOnDuplicate, fateOnNewNote } from './voice-rules.mjs';

export const MAX_POLYPHONY = 512;
export const DEFAULT_SETTINGS = { polyphony: 16, mode: 'poly', priority: 'last', steal: 'oldest', glide: 'off', glideFrames: 0, glideCurve: 'linear', releaseFrames: 0, accentThreshold: 128,
  rules: null, fadeFrames: 0 };
export const DEFAULT_ENVELOPE = {
  delay: 0, attack: 2, hold: 0, decay: 200, sustain: 1, release: 50, attackCurve: 'linear', decayCurve: 'exponential', releaseCurve: 'exponential',
  tension: 0.5, retrigger: 'zero', velocityAmount: 0, velocityAttack: 0, keyScaling: 0, start: 0, velocityCurve: 'linear', noteEnd: 'release',
};
const MAX = Number.MAX_SAFE_INTEGER;   // "held to the end" (long.MaxValue in C#)
const order = { pedalUp: 0, off: 1, pedalDown: 2, on: 3 };
// an envelope or the settings merged with the defaults once per object (they are called per sample with the same object; the objects are not changed after they are made)
const MERGED_ENVELOPES = new WeakMap(), MERGED_SETTINGS = new WeakMap();
const merged = (cache, defaults, o) => {
  if (!o) return { ...defaults };
  let m = cache.get(o);
  if (!m) { m = { ...defaults, ...o }; cache.set(o, m); }
  return m;
};
const mergedEnv = (o) => merged(MERGED_ENVELOPES, DEFAULT_ENVELOPE, o), mergedSettings = (o) => merged(MERGED_SETTINGS, DEFAULT_SETTINGS, o);
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

/**
 * The voice stretches of events [{ frame, kind: on|off|pedalDown|pedalUp, note, velocity, channel, id }] (twin of VoiceAllocator.Allocate). channel and id (the number
 * of the note, the same for its start and its end) are read with settings.rules only (voice-rules.mjs); a stretch then has its source, cut and fadeAt.
 */
export function allocateVoices(events, settings, M) {
  requireMath(M);
  const s = { ...DEFAULT_SETTINGS, ...settings };
  const ordered = [...events].map((e, i) => ({ ...e, i })).sort((a, b) => a.frame - b.frame || order[a.kind] - order[b.kind] || a.i - b.i);
  return s.mode === 'poly' ? poly(ordered, s, M) : mono(ordered, s, M);
}

function poly(events, s, M) {
  const voices = clamp(s.polyphony, 1, MAX_POLYPHONY), result = [], slots = new Array(voices).fill(null), sustained = new Set();
  let pedal = false, lastNote = -1, lastIndex = -1, lastOff = -Infinity;
  const close = (o, gateOff) => { o.gateOff = Math.min(o.gateOff, gateOff); o.held = false; result[o.index] = { ...result[o.index], gateOff: o.gateOff }; };
  const accent = (v) => v >= s.accentThreshold;
  const sounds = (o, frame) => o.silent > frame && (o.held || o.gateOff + s.releaseFrames > frame);
  const suffer = (o, frame, fate) => {
    if (o.silent <= frame) return;   // cut already
    if (fate === VoiceFate.Release) close(o, frame);
    else if (fate === VoiceFate.Cut) {
      o.held = false;   // the gate stays as it is: the sound keeps its level while it falls silent in a moment, also with a release of 0
      o.silent = frame;
      result[o.index] = { ...result[o.index], end: frame, cut: true };
    } else if (fate === VoiceFate.Fade && result[o.index].fadeAt === undefined) {
      o.silent = frame + s.fadeFrames;
      result[o.index] = { ...result[o.index], fadeAt: frame };
    }
  };
  // the rules of a tracker: what a new note does to the notes that started before it on its channel
  const meet = (e) => {
    for (const o of slots) {
      if (!o || o.channel !== (e.channel ?? 0) || o.start >= e.frame || !sounds(o, e.frame)) continue;
      suffer(o, e.frame, fateOnDuplicate(s.rules, o.note, 0, e.note, 0));
      suffer(o, e.frame, fateOnNewNote(s.rules));
    }
  };
  for (const e of events) {
    if (e.kind === 'pedalDown') pedal = true;
    else if (e.kind === 'pedalUp') {
      pedal = false;
      for (const o of slots) if (o && o.held && sustained.has(o.note)) close(o, e.frame);
      sustained.clear();
    } else if (e.kind === 'off') {
      const o = s.rules && e.id !== undefined ? slots.find((x) => x && x.held && x.id === e.id)
        : slots.filter((x) => x && x.held && x.note === e.note).sort((a, b) => a.start - b.start)[0];
      if (!o) continue;
      if (pedal) sustained.add(e.note); else close(o, e.frame);
      lastOff = e.frame;
    } else {
      let slot = -1;
      const overlapping = slots.some((x) => x && x.held && x.silent > e.frame) || lastOff === e.frame;
      if (s.rules) meet(e);
      if (s.steal === 'same') slot = slots.findIndex((x) => x && x.note === e.note && sounds(x, e.frame));
      if (slot < 0) slot = slots.findIndex((x) => !x || !sounds(x, e.frame));
      if (slot < 0) {
        const busy = [...slots.keys()];
        slot = s.steal === 'quietest'
          ? busy.sort((a, b) => slots[a].velocity - slots[b].velocity || slots[a].start - slots[b].start || a - b)[0]
          : busy.sort((a, b) => slots[a].start - slots[b].start || a - b)[0];
      }
      const old = slots[slot];
      if (old && old.silent > e.frame) {
        result[old.index] = { ...result[old.index], end: e.frame, gateOff: Math.min(old.gateOff, e.frame) };
        sustained.delete(old.note);
      }
      const glideFrom = (s.glide === 'always' && lastNote >= 0) || (s.glide === 'legato' && overlapping && lastNote >= 0) ? lastNote : -1;
      slots[slot] = { slot, start: e.frame, note: e.note, velocity: e.velocity, index: result.length, gateOff: MAX, held: true, silent: MAX,
        channel: e.channel ?? 0, id: e.id };
      // a glide starts from the pitch the last note had reached, which is not its note while its own glide still runs (owner 2026-12-01)
      const glideStart = glideFrom >= 0 && lastIndex >= 0 ? pitchAt(result[lastIndex], e.frame, s, M) : undefined;
      const from = { ...(glideStart === undefined ? {} : { glideStart }), ...(s.rules && e.id !== undefined ? { source: e.id } : {}) };
      result.push({ slot, start: e.frame, end: MAX, gateOff: MAX, note: e.note, velocity: e.velocity, retrigger: true, glideFrom, accent: accent(e.velocity), ...from });
      lastNote = e.note;
      lastIndex = result.length - 1;
    }
  }
  return result.map((r, i) => ({ r, i })).sort((a, b) => a.r.start - b.r.start || a.r.slot - b.r.slot || a.i - b.i).map((x) => x.r);
}

function mono(events, s, M) {
  const result = [], held = [], sustained = new Set(), legato = s.mode === 'legato';
  let pedal = false, seq = 0, current = -1;
  const pick = () => {
    if (!held.length) return null;
    const byOrder = (a, b) => b.order - a.order;
    const sorted = s.priority === 'highest' ? [...held].sort((a, b) => b.note - a.note || byOrder(a, b))
      : s.priority === 'lowest' ? [...held].sort((a, b) => a.note - b.note || byOrder(a, b)) : [...held].sort(byOrder);
    return sorted[0];
  };
  const change = (frame, note, velocity, wasSounding) => {
    if (current >= 0) result[current] = { ...result[current], end: frame, gateOff: Math.min(result[current].gateOff, frame) };
    const glideFrom = current >= 0 && (s.glide === 'always' || (s.glide === 'legato' && wasSounding)) ? result[current].note : -1;
    const glideStart = glideFrom >= 0 ? pitchAt(result[current], frame, s, M) : undefined;   // where the glide before it had got to
    const from = glideStart === undefined ? {} : { glideStart };
    const accented = velocity >= s.accentThreshold;
    result.push({ slot: 0, start: frame, end: MAX, gateOff: MAX, note, velocity, retrigger: !(legato && wasSounding), glideFrom, accent: accented, ...from });
    current = result.length - 1;
  };
  const release = (frame) => {
    if (current < 0) return;
    const next = pick();
    if (next) { if (next.note !== result[current].note) change(frame, next.note, next.velocity, true); return; }
    if (result[current].gateOff === MAX) result[current] = { ...result[current], gateOff: frame };
  };
  const remove = (pred) => { for (let i = held.length - 1; i >= 0; i--) if (pred(held[i])) held.splice(i, 1); };
  for (const e of events) {
    if (e.kind === 'pedalDown') pedal = true;
    else if (e.kind === 'pedalUp') { pedal = false; remove((h) => sustained.has(h.note)); sustained.clear(); release(e.frame); }
    else if (e.kind === 'off') {
      if (!held.some((h) => h.note === e.note)) continue;
      if (pedal) { sustained.add(e.note); continue; }
      remove((h) => h.note === e.note);
      release(e.frame);
    } else {
      const sounding = held.length > 0;
      remove((h) => h.note === e.note);
      sustained.delete(e.note);
      held.push({ note: e.note, velocity: e.velocity, order: seq++ });
      const p = pick();
      if (current < 0 || result[current].note !== p.note || !sounding) change(e.frame, p.note, p.velocity, sounding);
    }
  }
  return result;
}

/** The pitch of a stretch at a frame in semitones (twin of VoiceAllocator.PitchAt). */
export function pitchAt(segment, frame, settings, M) {
  requireMath(M);
  const s = mergedSettings(settings ?? {});
  if (segment.glideFrom < 0 || s.glideFrames <= 0 || frame >= segment.start + s.glideFrames) return segment.note;
  const t = Math.max(0, frame - segment.start) / s.glideFrames;
  const shape = s.glideCurve === 'exponential' ? (1 - M.exp(-5 * t)) / (1 - M.exp(-5)) : s.glideCurve === 'smooth' ? t * t * (3 - (2 * t)) : t;
  const from = segment.glideStart ?? segment.glideFrom;   // the pitch the glide before it had reached, or the note it comes from
  return from + (segment.note - from) * shape;
}

/** The shape of a curve at t in 0..1 (twin of Envelope.Shape). */
export function envelopeShape(curve, t, tension, M) {
  requireMath(M);
  t = clamp(t, 0, 1);
  const k = 1 + 9 * clamp(tension, 0, 1);
  if (curve === 'exponential') return (1 - M.exp(-k * t)) / (1 - M.exp(-k));
  if (curve === 'logarithmic') return (M.exp(k * t) - 1) / (M.exp(k) - 1);
  if (curve === 's-curve') return t * t * (3 - 2 * t);
  return t;
}

const framesOf = (ms, rate) => Math.max(0, ms) * rate / 1000;
const keyFactor = (e, note, M) => (e.keyScaling === 0 ? 1 : M.exp2(-e.keyScaling * (note - 60) / 12));

/** The level of an envelope (twin of Envelope.Level): frame and gateOff count from when the gate opened (gateOff MAX while held). */
/** The share and the time constant of the slow tail of the note end nectar, and how long it is rendered (ms; twin of EnvelopeSpec.NectarTailShare, NectarTailMs, NectarTailLengthMs). */
export const NECTAR_TAIL_SHARE = 0.0485, NECTAR_TAIL_MS = 53.8, NECTAR_TAIL_LENGTH_MS = 250;

/** nectar's velocity curve (e^(3.072 v) - 1) / (e^3.072 - 1), v 0..1 (twin of EnvelopeSpec.NectarVelocity). */
export const nectarVelocity = (v, M) => (requireMath(M).exp(3.072 * v) - 1) / (M.exp(3.072) - 1);
/** nectar's volume curve (11^v - 1) / 10, v 0..1 (twin of EnvelopeSpec.NectarVolume). */
export const nectarVolume = (v, M) => (requireMath(M).exp(M.log(11) * v) - 1) / 10;

// the lengths and levels of a merged envelope for a rate, velocity and note: the last ones per envelope are kept (a voice asks for the same ones every sample)
const ENVELOPE_PLANS = new WeakMap();
function envelopePlan(e, rate, velocity, note, M) {
  const last = ENVELOPE_PLANS.get(e);
  if (last && last.rate === rate && last.velocity === velocity && last.note === note && last.M === M) return last;
  const keys = keyFactor(e, note, M), v = e.velocityCurve === 'nectar' ? nectarVelocity(clamp(velocity, 1, 127) / 127, M) : clamp(velocity, 1, 127) / 127;
  const peak = 1 - clamp(e.velocityAmount, 0, 1) * (1 - v);
  const plan = {
    rate, velocity, note, M, gateOff: NaN, gateStart: NaN, atGate: 0, peak, release: framesOf(e.release * keyFactor(e, note, M), rate),
    delay: framesOf(e.delay * keys, rate), attack: framesOf(e.attack * keys * (1 - clamp(e.velocityAttack, 0, 1) * v * 0.9), rate),
    hold: framesOf(e.hold * keys, rate), decay: framesOf(e.decay * keys, rate), sustain: clamp(e.sustain, 0, 1) * peak, start: clamp(e.start, 0, 1) * peak,
  };
  ENVELOPE_PLANS.set(e, plan);
  return plan;
}

// M: the maths of the block (#2515: sample-math.mjs, EXACT under math exact); required (#2707)
export function envelopeLevel(envelope, frame, gateOff, rate, velocity, note, startLevel, M) {
  requireMath(M);
  const e = mergedEnv(envelope);
  if (frame < 0) return startLevel;
  const plan = envelopePlan(e, rate, velocity, note, M);
  if (frame >= gateOff) {
    // the level at the gate is kept with the plan for the last gate and start level (the release asks for it every sample)
    if (plan.gateOff !== gateOff || !Object.is(plan.gateStart, startLevel)) {
      plan.gateOff = gateOff;
      plan.gateStart = startLevel;
      plan.atGate = envelopeLevel(e, gateOff, MAX, rate, velocity, note, startLevel, M);
    }
    const at = plan.atGate, release = plan.release;
    if (e.noteEnd === 'nectar') {
      const t = frame - gateOff, fade = release <= 0 ? 0 : Math.max(0, 1 - t / release);
      return at * ((1 - NECTAR_TAIL_SHARE) * fade + NECTAR_TAIL_SHARE * M.exp(-t * 1000 / (NECTAR_TAIL_MS * rate)));
    }
    return release <= 0 ? 0 : at * (1 - envelopeShape(e.releaseCurve, (frame - gateOff) / release, e.tension, M));
  }
  const { peak, delay, attack, hold, decay, sustain } = plan;
  let f = frame;
  if (f < delay) return startLevel;
  f -= delay;
  const from = Math.max(startLevel, plan.start);
  if (f < attack) return from + (peak - from) * envelopeShape(e.attackCurve, f / attack, e.tension, M);
  f -= attack;
  if (f < hold) return peak;
  f -= hold;
  if (f < decay) return peak - (peak - sustain) * envelopeShape(e.decayCurve, f / decay, e.tension, M);
  return sustain;
}

/** When the envelope of each stretch starts and from which level (twin of VoiceEngine.EnvelopeTimes). */
export function envelopeTimes(segments, envelope, rate, M) {
  const e = { ...DEFAULT_ENVELOPE, ...envelope }, times = [], lastOfSlot = new Map();
  segments.forEach((s, i) => {
    let start = s.start, level = 0;
    // a voice that a new note made fade has nothing left to go on from: the next note on it starts from silence
    if (lastOfSlot.has(s.slot) && segments[lastOfSlot.get(s.slot)].fadeAt === undefined) {
      const prev = lastOfSlot.get(s.slot), [prevStart, prevGate, prevLevel] = times[prev], p = segments[prev];
      const legato = !s.retrigger || (e.retrigger === 'legato' && p.gateOff >= s.start);
      const now = envelopeLevel(e, s.start - prevStart, prevGate === MAX ? MAX : prevGate - prevStart, rate, p.velocity, p.note, prevLevel, M);
      if (legato) { start = prevStart; level = prevLevel; } else if (e.retrigger === 'current') level = now;
    }
    times.push([start, s.gateOff, level]);
    lastOfSlot.set(s.slot, i);
  });
  return times;
}
