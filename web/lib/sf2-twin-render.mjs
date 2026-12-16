// The take of a gm block as the server renders it (SamplerRenderers.Gm: PlanOf and RenderAsync), and the sum of the parts of a midi or midi-render block
// (Renderers.RenderMidiAudio), with the voices of sf2-twin-voice.mjs: the notes as the planner reads them (ties, slides, portamento, the exclusive class),
// the sum of every voice, level auto (the loudest reference sample to -6 dBFS), the fade at the end of the take and the soft limiter. The 16-bit samples
// are the build's, bit for bit (spec-tests/sf2-twin). Sf2TakeStream plays the same take a frame at a time (the twin of SoundFontStream.Part), with live
// notes added at the take's level. @ample:sf2-twin
import { hundredths, gainFromCentiDb } from './fixed-math.mjs';
import { barFraction } from './meter.mjs';
import { resolvePreset, choosePreset } from './sf2-twin-font.mjs';
import { Sf2Voice, blankFrame, controlLane, prepareFilters } from './sf2-twin-voice.mjs';
import { sampleMath } from './sample-math.mjs';
import { mathIsExact } from './ample-steps.mjs';
import { floatAll } from './float-all.mjs';

const INT_MAX = 2147483647;
/** Live notes: the most voices that sound at once (a MuseScore piano note is four), the slots, and the fades of a let-go and a stolen note. */
export const MAX_LIVE_VOICES = 64, LIVE_SLOTS = 48, RELEASE_FADE = 480, STEAL_FADE = 64;
// the length of a live note's take: a small integer of V8 (31 bits), so its voices keep the field layout of the take's voices (6.7 hours at 44.1 kHz)
const LIVE_LENGTH = 2 ** 30 - 1;
const MICROBEATS = 1_000_000;
const TIE_FRAMES = 2;
const unquote = (text) => String(text ?? '').trim().replace(/^"+|"+$/g, '').trim();

/** FixedAudio.Limit: the integer soft knee before 16-bit PCM (or a hard clip). */
export function limit(value, soft) {
  if (!soft) return value < -32768 ? -32768 : value > 32767 ? 32767 : value;
  let magnitude = Math.min(Math.abs(value), 1_000_000_000);
  const knee = 30000, range = 32767 - knee;
  if (magnitude > knee) { const excess = magnitude - knee; magnitude = knee + Math.trunc(excess * range / (excess + range)); }
  return value < 0 ? -magnitude : magnitude;
}

/** EndDeclick.FadeOf and Faded: the smooth fade of the last 40 ms of a take that still sounds at its end. */
export const fadeOf = (length, rate) => Math.min(length, Math.trunc(rate * 40 / 1000));
export function faded(value, k, fade) {
  const x = Math.trunc((fade - 1 - k) * 32768 / (fade - 1)), gain = Math.trunc((3 * x * x - Math.trunc(2 * x * x * x / 32768)) / 32768);
  return Math.trunc(value * gain / 32768);
}
function endDeclick(buffer, length, rate) {
  if (!buffer || length < 2) return;
  const fade = fadeOf(length, rate);
  let sounding = false;
  for (let i = Math.max(0, length - 8); i < length; i++) if (buffer[i] !== 0) { sounding = true; break; }
  if (fade < 2 || !sounding) return;
  for (let k = 0; k < fade; k++) buffer[length - fade + k] = faded(buffer[length - fade + k], k, fade);
}

// SamplerRenderers.Gm.Microbeats: a beat value in exact microbeats
function microbeats(value) {
  const scaled = Math.round(Number(value) * MICROBEATS);
  if (!Number.isFinite(scaled) || Math.abs(scaled - Number(value) * MICROBEATS) > 1e-6 || scaled < 0 || scaled > INT_MAX) {
    throw new Error('AMP5502: The note input is not in exact structured MIDI time.');
  }
  return scaled;
}

/**
 * The plan of a gm take (Gm.PlanOf). `font`: readSf2(...) of the font (or of its subset); `params`: the block's values as written (program, bank,
 * channel, gain, limiter, level); `input`: the notes input ({ notes: [...] } as the build hands it); `events`: the performance events
 * [{ sample, kind: 'cc' | 'bend' | 'pressure' | 'poly', channel, data1, data2 }]; `timing`: { rate, samplesPerBar, firstBar, barCount, tieFrames, barBeats }.
 */
export function planGm(font, params, input, events = [], timing = {}) {
  const rate = timing.rate ?? 44100, samplesPerBar = timing.samplesPerBar ?? 88200, firstBar = timing.firstBar ?? 1, barCount = timing.barCount ?? 1;
  const int = (name, fallback) => { const t = unquote(params[name]); return t === '' ? fallback : Math.trunc(Number(t)); };
  const program = int('program', 0), bankNumber = int('bank', 0), channel = int('channel', -1);
  if (!(program >= 0 && program <= 127 && bankNumber >= 0 && bankNumber <= 16383 && channel >= -1 && channel <= 15)) {
    throw new Error('AMP5311: The GM program, bank or channel is outside its supported range.');
  }
  const gainQ15 = gainFromCentiDb(Math.max(-2400, hundredths(params.gain ?? '', 0)));
  const chosen = choosePreset(font, bankNumber, program, channel), warnings = chosen.warning ? [chosen.warning] : [];
  const regions = resolvePreset(font, chosen.bank, chosen.program);
  const limiter = unquote(params.limiter) || 'soft';
  if (limiter !== 'soft' && limiter !== 'off') throw new Error("AMP5352: The limiter must be 'soft' or 'off'.");
  const level = unquote(params.level) || 'auto';
  if (level !== 'auto' && level !== 'raw') throw new Error("AMP5351: The gm level must be 'auto' or 'raw'.");
  const rawNotes = input?.notes ?? [];
  const notesHavePan = rawNotes.some((n) => (n.pan ?? 0) !== 0);
  const performance = [...events].sort((a, b) => a.sample - b.sample);
  const stereo = regions.some((z) => z.panPermille !== 0) || performance.some((e) => e.kind === 'cc' && e.data1 === 10) || notesHavePan;
  const lanes = new Map();
  for (const e of performance) { if (!lanes.has(e.channel)) lanes.set(e.channel, []); lanes.get(e.channel).push(e); }
  for (const [key, list] of lanes) lanes.set(key, controlLane(list));
  const pending = [], slideNotes = [], portNotes = [], slidePaths = new Map(), tieFrames = timing.tieFrames ?? TIE_FRAMES;
  // the bar the beats of a note count in (MidiMeter.BarOf): timing.barBeats quarters (the song's meter from ample 3 on, nodeBarBeats), 4 by default
  const { quarters: barQuarters, over } = barFraction(timing.barBeats ?? 4);
  for (const note of rawNotes) {
    const bar = note.bar;
    if (bar < firstBar || bar >= firstBar + barCount) continue;
    const pitch = note.pitch, velocity = note.velocity ?? 96;
    const pan = note.pan ?? 0, cut = note.cut ?? 100, fine = note.fine ?? 0, rel = note.rel ?? -1, slide = note.slide === true, port = note.port ?? 0;
    if (channel >= 0 && ((note.channel !== undefined && note.channel !== channel) || (note.bank !== undefined && note.bank !== bankNumber)
      || (note.program !== undefined && note.program !== program))) continue;
    let beat, beats, ppq;
    if (note.tick !== undefined && note.ticks !== undefined && note.ppq !== undefined) {
      beat = note.tick; beats = note.ticks; ppq = note.ppq;
      if (ppq < 1 || ppq > 1_000_000 || beat < 0 || beat * over >= barQuarters * ppq || beats < 1 || (beat + beats) * over > barQuarters * ppq) {
        throw new Error('AMP5502: The note input has invalid exact MIDI ticks.');
      }
    } else {
      beat = note.beat !== undefined ? microbeats(note.beat) : 0; beats = microbeats(note.beats); ppq = MICROBEATS;
    }
    if (timing.tempoMap) throw new Error('A MIDI tempo map is not played by the browser twin.');
    const barTicks = barQuarters * ppq;   // in 1/over of a tick
    const start = Math.trunc((bar - firstBar) * samplesPerBar + Math.trunc(beat * over * samplesPerBar / barTicks));
    const duration = Math.max(1, Math.trunc(beats * over * samplesPerBar / barTicks));
    const noteChannel = note.channel ?? channel, lane = lanes.get(noteChannel) ?? null, tied = note.tie === true;
    if (slide) { slideNotes.push({ start, end: start + duration, pitch, channel: noteChannel, tied }); continue; }
    let previous = -1;
    if (tied) {
      for (let i = pending.length - 1; i >= 0; i--) {
        const p = pending[i];
        if (p.pitch === pitch && p.channel === noteChannel && Math.abs(p.start + p.duration - start) <= TIE_FRAMES) { previous = i; break; }
      }
    }
    if (previous >= 0) { pending[previous].duration += duration; continue; }
    const zones = regions.filter((z) => pitch >= z.keyLo && pitch <= z.keyHi && velocity >= z.velLo && velocity <= z.velHi);
    pending.push({ start, duration, pitch, velocity, channel: noteChannel, tied, regions: zones, lane, pan, cut, fine, rel, port });
    if (port > 0) portNotes.push({ start, end: start + Math.max(1, Math.trunc(port * rate / 1000)), pitch, channel: noteChannel, index: pending.length - 1 });
  }
  const pathOf = (i) => { if (!slidePaths.has(i)) slidePaths.set(i, []); return slidePaths.get(i); };
  for (const s of stableSort(slideNotes, (a, b) => a.start - b.start)) {
    let previous = -1;
    for (let i = 0; i < pending.length; i++) {
      const p = pending[i];
      const reaches = p.start + p.duration >= s.start || (s.tied && s.start - (p.start + p.duration) <= tieFrames);
      if (p.channel === s.channel && p.start <= s.start && reaches && (previous < 0 || p.start > pending[previous].start)) previous = i;
    }
    if (previous < 0) { warnings.push('A slide note has no active voice and is silent.'); continue; }
    const path = pathOf(previous), last = path[path.length - 1];
    if (s.tied && last && Math.abs(last[1] - s.start) <= tieFrames && last[2] === s.pitch) last[1] = s.end;
    else path.push([s.start, s.end, s.pitch]);
    const base = pending[previous];
    base.duration = Math.max(base.duration, s.end - base.start);
  }
  for (const q of stableSort(portNotes, (a, b) => a.start - b.start)) {
    let previous = -1;
    for (let i = 0; i < pending.length; i++) {
      const p = pending[i];
      if (i !== q.index && p.regions.length > 0 && p.channel === q.channel && p.start < q.start && (previous < 0 || p.start > pending[previous].start)) previous = i;
    }
    if (previous < 0) continue;
    pathOf(previous).push([q.start, q.end, q.pitch]);
    const base = pending[previous];
    base.duration = Math.max(base.duration, q.end - base.start);
    pending[q.index].regions = [];
  }
  for (const path of slidePaths.values()) path.splice(0, path.length, ...stableSort(path, (a, b) => a[0] - b[0]));
  const notes = [];
  for (let i = 0; i < pending.length; i++) {
    const p = pending[i], slidePath = slidePaths.get(i) ?? null;
    for (const region of p.regions) {
      let chokeAt = INT_MAX;
      const exclusive = region.gens[57];
      if (exclusive !== 0) {
        for (let j = 0; j < pending.length; j++) {
          const o = pending[j];
          if (j === i || o.channel !== p.channel || o.start <= p.start || o.start - p.start >= chokeAt) continue;
          if (o.regions.some((other) => other.gens[57] === exclusive)) chokeAt = o.start - p.start;
        }
      }
      notes.push({
        region, pitch: p.pitch, velocity: p.velocity, start: p.start, duration: p.duration, lane: p.lane, pan: p.pan, cut: p.cut, fine: p.fine, rel: p.rel,
        slidePath, chokeAt,
      });
    }
  }
  return { font, regions, notes, length: barCount * samplesPerBar, stereo, gainQ15, softLimit: limiter === 'soft', levelAuto: level !== 'raw', rate, warnings, math: sampleMath(mathIsExact(params)) };
}

// OrderBy of LINQ is a stable sort (Array.prototype.sort is stable too; the name says why it matters here)
const stableSort = (list, compare) => [...list].sort(compare);

/** Gm.RenderAsync: { audio: [left, right?], send: [left, right?] | null, chorus: ... } as Int16Arrays (null for a send no note uses: silence). */
export function renderGm(plan) {
  const { length, stereo, rate } = plan, make = () => new Float64Array(length);
  const left = make(), right = stereo ? make() : null, refLeft = plan.levelAuto ? make() : null, refRight = plan.levelAuto && stereo ? make() : null;
  let sendLeft = null, sendRight = null, chorusLeft = null, chorusRight = null;
  const f = blankFrame();
  for (const note of plan.notes) {
    const voice = new Sf2Voice(plan, note, length);
    while (voice.next(f)) {
      if (!f.heard) continue;
      const at = voice.start + voice.frame - 1;
      left[at] += f.left;
      if (f.sendLeft !== 0 || f.sendRight !== 0) {
        sendLeft ??= make(); if (stereo) sendRight ??= make();
        sendLeft[at] += f.sendLeft; if (sendRight) sendRight[at] += f.sendRight;
      }
      if (f.chorusLeft !== 0 || f.chorusRight !== 0) {
        chorusLeft ??= make(); if (stereo) chorusRight ??= make();
        chorusLeft[at] += f.chorusLeft; if (chorusRight) chorusRight[at] += f.chorusRight;
      }
      if (refLeft) refLeft[at] += f.refLeft;
      if (!right) continue;
      right[at] += f.right;
      if (refRight) refRight[at] += f.refRight;
    }
  }
  const all = [left, right, sendLeft, sendRight, chorusLeft, chorusRight];
  if (plan.float ?? floatAll()) return floatGm(plan, { all, refLeft, refRight, length, rate, right, sendLeft, sendRight, chorusLeft, chorusRight });
  if (plan.levelAuto) {
    let peak = 0;
    for (let i = 0; i < length; i++) peak = Math.max(peak, Math.abs(refLeft[i]));
    if (refRight) for (let i = 0; i < length; i++) peak = Math.max(peak, Math.abs(refRight[i]));
    const unity = plan.gainQ15 > 0 ? Math.trunc(peak * 32768 / plan.gainQ15) : 0;
    if (unity > 0) for (const b of all) if (b) for (let i = 0; i < length; i++) b[i] = Math.trunc(b[i] * 16423 / unity);
  }
  for (const b of all) endDeclick(b, length, rate);
  const limited = (b) => { const out = new Int16Array(length); for (let i = 0; i < length; i++) out[i] = limit(b[i], plan.softLimit); return out; };
  const send = (l, r) => (!l || (!l.some((v) => v !== 0) && !(r && r.some((v) => v !== 0))) ? null : r ? [limited(l), limited(r)] : [limited(l)]);
  return { audio: right ? [limited(left), limited(right)] : [limited(left)], send: send(sendLeft, sendRight), chorus: send(chorusLeft, chorusRight), warnings: plan.warnings };
}

/** The level auto factor of a plan (SamplerRenderers.Gm.LevelFactor): 16423 over the peak of the reference at unity gain, 1 without level auto. */
function levelFactor(plan, refLeft, refRight, length) {
  if (!plan.levelAuto || !refLeft) return 1;
  let peak = 0;
  for (let i = 0; i < length; i++) peak = Math.max(peak, Math.abs(refLeft[i]));
  if (refRight) for (let i = 0; i < length; i++) peak = Math.max(peak, Math.abs(refRight[i]));
  const unity = plan.gainQ15 > 0 ? Math.trunc(peak * 32768 / plan.gainQ15) : 0;
  return unity > 0 ? 16423 / unity : 1;
}

/** EndDeclick.ApplyFloat: the fade of the last 40 ms on a float-mode sum, the samples keep their fractions. */
export function endDeclickFloat(buffer, length, rate) {
  if (!buffer || length < 2) return;
  const fade = fadeOf(length, rate);
  if (fade < 2) return;
  let sounding = false;
  for (let i = Math.max(0, length - 8); i < length; i++) if (buffer[i] !== 0) { sounding = true; break; }
  if (!sounding) return;
  for (let k = 0; k < fade; k++) {
    const x = Math.trunc((fade - 1 - k) * 32768 / (fade - 1)), gain = Math.trunc((3 * x * x - Math.trunc(2 * x * x * x / 32768)) / 32768);
    buffer[length - fade + k] = buffer[length - fade + k] * gain / 32768;
  }
}

/** Gm in a float song (SamplerRenderers.Gm.FloatOut): factor, fade, sum / 32768 as floats, no limiter, no clip. The result has `float: true`. */
function floatGm(plan, s) {
  const { length, rate } = s, factor = levelFactor(plan, s.refLeft, s.refRight, length);
  const scaled = (b) => {
    if (!b) return null;
    const d = new Float64Array(length);
    for (let i = 0; i < length; i++) d[i] = b[i] * factor;
    endDeclickFloat(d, length, rate);
    return Float32Array.from(d, (v) => Math.fround(v / 32768));
  };
  const send = (l, r) => (!l || (!l.some((v) => v !== 0) && !(r && r.some((v) => v !== 0))) ? null : r ? [scaled(l), scaled(r)] : [scaled(l)]);
  const audio = s.right ? [scaled(s.all[0]), scaled(s.right)] : [scaled(s.all[0])];
  return { audio, send: send(s.sendLeft, s.sendRight), chorus: send(s.chorusLeft, s.chorusRight), warnings: plan.warnings, float: true };
}

/**
 * Renderers.RenderMidiAudio: the parts (each a gm take of one bank, program and channel, rendered with its own level) summed and limited again; a stereo
 * part makes the sum stereo from there on, unless the block asks for mono. `parts`: [Int16Array[]] as renderGm gives them.
 */
export function sumMidiParts(parts, length, soft, monoAsked = false) {
  if (parts.some((p) => p[0] instanceof Float32Array)) return sumMidiPartsFloat(parts, length, monoAsked);
  const mixed = new Float64Array(length);
  let mixedRight = null;
  for (const part of parts) {
    if (!monoAsked && part.length === 2) {
      mixedRight ??= Float64Array.from(mixed);
      for (let i = 0; i < length; i++) { mixed[i] += part[0][i]; mixedRight[i] += part[1][i]; }
      continue;
    }
    // a stereo part in a mono sum: Wav.Decode of a stereo file gives its mono mix
    const samples = part.length === 2 ? Int16Array.from(part[0], (v, i) => (v + part[1][i]) >> 1) : part[0];
    for (let i = 0; i < length; i++) mixed[i] += samples[i];
    if (mixedRight) for (let i = 0; i < length; i++) mixedRight[i] += samples[i];
  }
  const limited = (b) => Int16Array.from(b, (v) => limit(v, soft));
  return mixedRight ? [limited(mixed), limited(mixedRight)] : [limited(mixed)];
}

/** RenderMidiAudio in a float song: the float parts summed in double at the 16-bit scale, no limiter, written as sum / 32768 floats. */
export function sumMidiPartsFloat(parts, length, monoAsked = false) {
  const mixed = new Float64Array(length);
  let mixedRight = null;
  for (const part of parts) {
    if (!monoAsked && part.length === 2) {
      mixedRight ??= Float64Array.from(mixed);
      for (let i = 0; i < length; i++) { mixed[i] += Math.fround(part[0][i]) * 32768; mixedRight[i] += Math.fround(part[1][i]) * 32768; }
      continue;
    }
    for (let i = 0; i < length; i++) {
      const v = part.length === 2 ? (part[0][i] + part[1][i]) * 0.5 * 32768 : part[0][i] * 32768;
      mixed[i] += v;
      if (mixedRight) mixedRight[i] += v;
    }
  }
  const out = (b) => Float32Array.from(b, (v) => Math.fround(v / 32768));
  return mixedRight ? [out(mixed), out(mixedRight)] : [out(mixed)];
}

/**
 * A gm take a frame at a time (SoundFontStream.Part): its voices by start, the level and the end fade learned by a dry pass, the limiter; live notes
 * (noteOn/noteOff) are added before the level and fade out over 480 frames when let go. render() makes no garbage; noteOn makes the voices of the note.
 */
export class Sf2TakeStream {
  constructor(plan, { measure = true, float = plan.float ?? floatAll() } = {}) {
    this.float = float === true;   // ample 3: the take as floats, no limiter, no live notes (SoundFontStream.RenderFloat)
    this.plan = plan; this.length = plan.length; this.soft = plan.softLimit; this.stereo = plan.stereo;
    this.voices = plan.notes.map((n) => new Sf2Voice(plan, n, plan.length)).sort((a, b) => a.start - b.start);
    this.active = new Int32Array(Math.max(1, this.voices.length));
    this.activeCount = 0; this.nextVoice = 0; this.position = 0;
    this.fade = this.length < 2 ? 0 : fadeOf(this.length, plan.rate);
    this.f = blankFrame(); this.sum = new Float64Array(4);
    // live notes: fixed slots and a pool of voices per region, so striking and letting go of keys makes no garbage once every region has its voices
    this.slots = Array.from({ length: LIVE_SLOTS }, () => ({ voices: [], count: 0, pitch: -1, fade: 0, fadeLength: RELEASE_FADE }));
    this.liveCount = 0; this.liveVoices = 0; this.free = plan.regions.map(() => []);
    this.liveNote = { region: null, pitch: 0, velocity: 0, start: 0, duration: 2 ** 28 };
    this.unity = 0; this.fadeLeft = false; this.fadeRight = false;
    if (measure) this.measure();
  }

  // the dry pass: the loudest reference sample (level auto) and whether one of the last 8 samples sounds (the end fade)
  measure() {
    let peak = 0, lastLeft = false, lastRight = false;
    const watched = Math.min(this.length, 8);
    for (let at = 0; at < this.length; at++) {
      if (this.activeCount === 0) {
        if (this.nextVoice >= this.voices.length) break;
        if (this.voices[this.nextVoice].start > at) { at = Math.min(this.length, this.voices[this.nextVoice].start) - 1; continue; }
      }
      const s = this.step(at);
      peak = Math.max(peak, Math.abs(s[2]), this.stereo ? Math.abs(s[3]) : 0);
      if (at >= this.length - watched) { if (s[0] !== 0) lastLeft = true; if (s[1] !== 0) lastRight = true; }
    }
    this.unity = this.plan.levelAuto && this.plan.gainQ15 > 0 ? Math.trunc(peak * 32768 / this.plan.gainQ15) : 0;
    this.fadeLeft = lastLeft; this.fadeRight = this.stereo && lastRight;
    this.restart();
  }

  restart() { this.position = 0; this.nextVoice = 0; this.activeCount = 0; for (const v of this.voices) v.reset(); }

  /** SoundFontStream.Part.SkipTo: the voices that began earlier and still sound run their age silently. */
  skipTo(frame) {
    this.restart();
    const f = this.f;
    while (this.nextVoice < this.voices.length && this.voices[this.nextVoice].start < frame) {
      const index = this.nextVoice++, v = this.voices[index], steps = frame - Math.max(0, v.start);
      if (steps >= v.frames) continue;
      for (let i = 0; i < steps; i++) v.next(f);
      this.active[this.activeCount++] = index;
    }
    this.position = frame;
  }

  // the voices that sound at a frame, summed into this.sum: [left, right, refLeft, refRight]
  step(at) {
    const voices = this.voices, active = this.active, f = this.f, s = this.sum;
    while (this.nextVoice < voices.length && voices[this.nextVoice].start <= at) active[this.activeCount++] = this.nextVoice++;
    s[0] = 0; s[1] = 0; s[2] = 0; s[3] = 0;
    for (let i = 0; i < this.activeCount; i++) {
      if (voices[active[i]].next(f)) {
        if (!f.heard) continue;
        s[0] += f.left; s[1] += f.right; s[2] += f.refLeft; s[3] += f.refRight;
        continue;
      }
      active[i--] = active[--this.activeCount];
    }
    return s;
  }

  /**
   * A live note now (SoundFontStream.NoteOn): held until noteOff, centred, without controllers. At most MAX_LIVE_VOICES voices sound at once: a
   * note that would pass the cap steals the oldest notes, which fade out over STEAL_FADE frames (no click) and give their voices back.
   */
  noteOn(pitch, velocity) {
    const p = Math.max(0, Math.min(127, pitch)), v = Math.max(1, Math.min(127, velocity)), regions = this.plan.regions;
    let needed = 0;
    for (let zi = 0; zi < regions.length; zi++) { const z = regions[zi]; if (p >= z.keyLo && p <= z.keyHi && v >= z.velLo && v <= z.velHi) needed++; }
    if (needed === 0) return false;
    // voice stealing: the oldest notes that are not yet fading out fade fast until the new note fits under the cap
    let sounding = this.liveVoices;
    for (let k = 0; k < this.liveCount && sounding + needed > MAX_LIVE_VOICES; k++) {
      const slot = this.slots[k];
      if (slot.fadeLength === STEAL_FADE && slot.fade > 0) { sounding -= slot.count; continue; }
      slot.fade = slot.fade > 0 ? Math.min(STEAL_FADE, Math.trunc(slot.fade * STEAL_FADE / slot.fadeLength)) || 1 : STEAL_FADE;
      slot.fadeLength = STEAL_FADE;
      sounding -= slot.count;
    }
    if (this.liveCount === LIVE_SLOTS) this.freeSlot(0);   // every slot taken (only by notes stealing each other): the oldest ends at once
    const slot = this.slots[this.liveCount++], n = this.liveNote;
    slot.count = 0; slot.pitch = p; slot.fade = 0; slot.fadeLength = RELEASE_FADE;
    n.pitch = p; n.velocity = v;
    for (let zi = 0; zi < regions.length; zi++) {
      const z = regions[zi];
      if (p < z.keyLo || p > z.keyHi || v < z.velLo || v > z.velHi) continue;
      n.region = z;
      const pool = this.free[zi];
      let voice;
      if (pool.length > 0) { voice = pool.pop(); voice.assign(n, LIVE_LENGTH); } else { voice = new Sf2Voice(this.plan, n, LIVE_LENGTH); voice.poolIndex = zi; }
      slot.voices[slot.count++] = voice;
    }
    this.liveVoices += slot.count;
    return true;
  }

  /**
   * Readies the stream for live notes before the audio runs (an AudioWorklet calls it when it is made): `perRegion` voices in the pool of every
   * region, and each region's note set up and played for a few frames `rounds` times and a few keys mixed, so most of the code a key strike runs
   * is compiled before the first strike. Measured: in a fresh process the first 10 s or so of playing still allocate (6 to 15 KB a strike, V8
   * keeps numbers in boxes until a path is compiled); after that a strike makes about 100 bytes and held notes none. Silent: the stream's
   * place and notes are put back.
   */
  prepareLive(perRegion = 2, rounds = 1000) {
    const regions = this.plan.regions, n = this.liveNote, f = blankFrame();
    prepareFilters(this.plan.math, this.plan.rate);   // the filter tables of the maths and the rate, before any note (#2744)
    for (let zi = 0; zi < regions.length; zi++) {
      const z = regions[zi], pool = this.free[zi];
      n.region = z; n.pitch = z.keyLo; n.velocity = Math.max(1, z.velLo);
      while (pool.length < perRegion) { const voice = new Sf2Voice(this.plan, n, LIVE_LENGTH); voice.poolIndex = zi; pool.push(voice); }
    }
    for (let round = 0; round < rounds; round++) {
      const zi = round % regions.length, z = regions[zi], voice = this.free[zi][0];
      n.region = z; n.pitch = z.keyLo + (round % (z.keyHi - z.keyLo + 1)); n.velocity = Math.max(1, Math.min(127, z.velLo + (round % (z.velHi - z.velLo + 1))));
      voice.assign(n, LIVE_LENGTH);
      for (let i = 0; i < 4; i++) voice.next(f);
    }
    // the mixing of live notes too: keys struck, held and let go into a scratch buffer, then the stream is put back where it was
    const at = this.position, l = new Float32Array(128), r = new Float32Array(128);
    for (let round = 0; round < 4; round++) {
      for (let k = 0; k < 8; k++) this.noteOn(36 + ((round * 8 + k) * 7) % 60, 40 + ((k * 13) % 80));
      for (let b = 0; b < 20; b++) this.render(l, r, 128);
      for (let k = 0; k < 8; k++) this.noteOff(36 + ((round * 8 + k) * 7) % 60);
      for (let b = 0; b < 8; b++) this.render(l, r, 128);
    }
    while (this.liveCount > 0) this.freeSlot(0);
    if (this.length > 0 && at < this.length) this.skipTo(at); else this.position = at;
  }

  noteOff(pitch) {
    for (let k = 0; k < this.liveCount; k++) {
      const slot = this.slots[k];
      if (slot.pitch === pitch && slot.fade === 0) { slot.fade = RELEASE_FADE; slot.fadeLength = RELEASE_FADE; }
    }
  }

  /** How many live notes and voices sound now. */
  liveState() { return { notes: this.liveCount, voices: this.liveVoices }; }

  // a live note ends: its voices go back to the pool and the slots after it move up (the slot objects are kept)
  freeSlot(k) {
    const slot = this.slots[k];
    for (let j = 0; j < slot.count; j++) { const voice = slot.voices[j]; this.free[voice.poolIndex].push(voice); slot.voices[j] = null; }
    this.liveVoices -= slot.count; slot.count = 0; slot.pitch = -1;
    for (let m = k + 1; m < this.liveCount; m++) this.slots[m - 1] = this.slots[m];
    this.slots[--this.liveCount] = slot;
  }

  /** The next `frames` samples into outL and outR (each the 16-bit value / 32768). */
  render(outL, outR, frames) {
    if (this.float) { this.renderFloat(outL, outR, frames); return; }
    const f = this.f;
    for (let i = 0; i < frames; i++, this.position++) {
      let liveLeft = 0, liveRight = 0;
      for (let k = 0; k < this.liveCount; k++) {
        const slot = this.slots[k], fade = slot.fade, fadeLength = slot.fadeLength, voices = slot.voices;
        for (let j = 0; j < slot.count; j++) {
          if (!voices[j].next(f) || !f.heard) continue;
          liveLeft += fade > 0 ? Math.trunc(f.left * fade / fadeLength) : f.left;
          liveRight += fade > 0 ? Math.trunc(f.right * fade / fadeLength) : f.right;
        }
      }
      const at = this.position;
      let l = 0, r = 0;
      if (at < this.length) { const s = this.step(at); l = s[0]; r = s[1]; }
      l = this.level(l + liveLeft); r = this.level(r + liveRight);
      const k = at - (this.length - this.fade);
      if (this.fade >= 2 && k >= 0 && at < this.length) { if (this.fadeLeft) l = faded(l, k, this.fade); if (this.fadeRight) r = faded(r, k, this.fade); }
      const left = limit(l, this.soft);
      outL[i] = left / 32768;
      outR[i] = (this.stereo ? limit(r, this.soft) : left) / 32768;
      this.endLive();
    }
  }

  /** Part.FrameFloat: the level factor, the end fade in double, sum / 32768 as floats; no limiter, no clip. */
  renderFloat(outL, outR, frames) {
    const factor = this.unity > 0 ? 16423 / this.unity : 1;
    for (let i = 0; i < frames; i++, this.position++) {
      const at = this.position;
      let l = 0, r = 0;
      if (at < this.length) { const s = this.step(at); l = s[0] * factor; r = s[1] * factor; }
      const k = at - (this.length - this.fade);
      if (this.fade >= 2 && k >= 0 && at < this.length) {
        const x = Math.trunc((this.fade - 1 - k) * 32768 / (this.fade - 1)), gain = Math.trunc((3 * x * x - Math.trunc(2 * x * x * x / 32768)) / 32768);
        if (this.fadeLeft) l = l * gain / 32768;
        if (this.fadeRight) r = r * gain / 32768;
      }
      outL[i] = Math.fround(l / 32768);
      outR[i] = this.stereo ? Math.fround(r / 32768) : outL[i];
    }
  }

  level(v) { return this.unity > 0 ? Math.trunc(v * 16423 / this.unity) : v; }

  // after a frame: a let-go note fades, a note that is done leaves its place
  endLive() {
    for (let k = this.liveCount - 1; k >= 0; k--) {
      const slot = this.slots[k];
      let done = true;
      for (let j = 0; j < slot.count; j++) done = done && slot.voices[j].done;
      if (slot.fade > 0 && --slot.fade === 0) done = true;
      if (done) this.freeSlot(k);
    }
  }
}

/** 16-bit channels as the page plays them (value / 32768), like the decoded WAV of the build. */
export const toFloat = (channels) => channels.map((c) => { if (c instanceof Float32Array) return c; const out = new Float32Array(c.length); for (let i = 0; i < c.length; i++) out[i] = c[i] / 32768; return out; });

/**
 * The note of POST /api/gm/audition, made here: the same block (file, bank, program, channel, gain, limiter) and notes, at 44.1 kHz with 88200
 * samples a bar for two bars; returns [left, right | null] as floats.
 */
export function auditionBuffer(font, body) {
  const params = {};
  for (const name of ['bank', 'program', 'channel', 'gain', 'limiter']) if (body[name] !== undefined) params[name] = String(body[name]);
  const plan = planGm(font, params, { notes: body.notes }, [], { rate: 44100, samplesPerBar: 88200, firstBar: 1, barCount: 2 });
  const [left, right] = toFloat(renderGm(plan).audio);
  return [left, right ?? null];
}
