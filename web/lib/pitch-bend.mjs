// The pitch bend of the notes that reach a block (twin of PitchBend in the build): the bend curve of a midi-clip (percent of bend_range semitones, 2 when not
// given) plus the ;bend= of single notes (a glide from the note's pitch at its start to the bend at its end), applied to the take of the block that plays them
// with the spectral method of the autotune, rounded to 16 bits as the build rounds it. One step for every instrument twin, as the build has one step for all.
import { isAutomation } from './automation-model.mjs';
import { panPoints } from './live-pan-auto.mjs';
import { absolute, parse } from './notes-model.mjs';
import { roundEven } from './fixed-math.mjs';
import { barBeats } from './meter.mjs';
import { bendParts, joinsBends } from './tied-bends.mjs';
import { notePlaces } from './clip-places.mjs';
import { windowRows } from './clip-window.mjs';
import { curveAgain } from './clip-curves.mjs';
import { bendChannelsWide } from './clientside-autotune.mjs';

const clean = (v) => String(v ?? '').replace(/^"|"$/g, '').trim();
const BEND = /;bend=-?[1-9]/;

/** Whether a midi-clip's parameters carry a bend (its curve or the ;bend= of a note): PitchBend.Apply reads the audio only then. */
export const clipBends = (clip) => isAutomation(clean(clip?.bend)) || BEND.test(clean(clip?.notes));

/**
 * The bend in semitones per sample (PitchBend.Curve), or null when nothing bends. clip: the midi-clip's parameters { bend, bend_range, notes, ppq, bends, placements } and its parts;
 * samplesPerBar at `rate`; a note's start and length are counted in quarter notes, as many to a bar as the block that plays them counts (`beats`), or 4 when the clip keeps the old
 * reading (bends ample-legacy-v0.3.1), as PitchBend.Apply counts them.
 */
export function bendCurve(clip, rate, samplesPerBar, firstBar, length, beats = barBeats()) {
  if (length <= 0) return null;
  const curve = new Float64Array(length);
  let any = addClipBend(curve, clip, rate, samplesPerBar, firstBar);
  const notes = clean(clip?.notes);
  if (BEND.test(notes)) {
    const ppq = Number(clip?.ppq) > 0 ? Number(clip.ppq) : 1_000_000, spb = BigInt(samplesPerBar), first = BigInt(firstBar - 1) * spb;
    const perBar = BigInt(Math.round(barBeats() * ppq));   // the ticks of a bar of the meter: the note's bar and its beat in that bar
    const joins = joinsBends(clip), unit = BigInt(Math.round((joins ? beats : 4) * ppq));   // the ticks that fill the samples of a bar
    // a bent note over a bar line is one glide: each piece plays its own part of it (TiedBends)
    const rows = absolute(parse(notes, ppq)), parts = joins ? bendParts(rows, ppq) : new Map();
    // placements restart (ClipPlaces): the notes once for every placement. A piece keeps the part of the glide that it has in the pattern, so a bend that is still on its way where a
    // placement ends stops there, and the next placement begins it again
    const places = notePlaces(clip?.parts, clip), barTicks = Number(perBar);
    // the hidden bars are gone first, and a row that is left keeps the part of its glide
    const shown = new Map(windowRows(rows.map((row) => ({ ...row, row })), clip, barTicks).map((n) => [n.row, n.at]));
    const played = places
      ? places.flatMap((p) => [...shown].filter(([, at]) => at < p.bars * barTicks).map(([note, at]) => ({ note, place: at + p.offset * barTicks })))
      : rows.map((n) => ({ note: n, place: n.at }));
    for (const { note, place } of played) {
      if (!note.bend) continue;
      // from = (bar - firstBar) * samplesPerBar + (long)(beat * samplesPerBar / quarters); to = from + max(1, (long)(beats * samplesPerBar / quarters)), in whole numbers
      const at = BigInt(place), bar = at / perBar, from = Number(bar * spb + (at - bar * perBar) * spb / unit - first);
      const span = Math.max(1, Number(BigInt(note.length) * spb / unit)), bend = Math.max(-2400, Math.min(2400, note.bend)) / 100;
      const part = parts.get(note);
      for (let i = Math.max(0, from); i < Math.min(length, from + span); i++) {
        curve[i] += part ? bend * (part.from + (part.to - part.from) * (i - from) / span) : bend * (i - from) / span;
      }
      any = true;
    }
  }
  return any ? curve : null;
}

/** Adds the bend curve of a midi-clip (percent of bend_range semitones) to a curve in semitones; whether it bends. */
function addClipBend(curve, clip, rate, samplesPerBar, firstBar) {
  const length = curve.length;
  let any = false;
  const text = clean(clip?.bend);
  if (isAutomation(text)) {
    // the range is the first word in whole semitones, digits only (Renderers.cs: "3 semitones" is 3, "-3" or "1.5" is 2)
    const word = clean(clip?.bend_range).split(' ')[0], range = /^\d{1,9}$/.test(word) ? Math.max(1, Math.min(48, Number(word))) : 2;
    // whole numbers are joined in whole cents, as Automation.ParseSamples with scale 1; a text with decimals in hundredths of a cent, as with scale 100
    const whole = panPoints(text, samplesPerBar, rate), scale = whole ? 1 : 100;
    // the curve begins again at every placement when the notes do (clip.parts: the placements of the clip)
    const steps = whole ?? panPoints(text, samplesPerBar, rate, true)?.map((p) => ({ ...p, value: Math.round(p.value * 100) }));   // a level comes as the decimal
    const points = curveAgain(steps, notePlaces(clip?.parts, clip), samplesPerBar);
    if (points) {
      // Automation.CurveAt: the value of every point (clamped to -100..100, times the range: cents), straight lines between them, the ends held
      const cents = points.map((p) => ({ at: p.sample, value: Math.max(-100 * scale, Math.min(100 * scale, p.value)) * range }));
      let segment = 0;
      for (let i = 0; i < length; i++) {
        const at = (firstBar - 1) * samplesPerBar + i;
        while (segment + 1 < cents.length && at >= cents[segment + 1].at) segment++;
        const a = cents[segment], b = cents[segment + 1];
        const value = !b || at <= a.at ? a.value : a.value + Math.trunc((b.value - a.value) * (at - a.at) / Math.max(1, b.at - a.at));
        curve[i] = value / (100 * scale);
        if (value !== 0) any = true;
      }
    }
  }
  return any;
}

/**
 * The same curve from the notes that reach a block after the MIDI effects ({ bar, beat, beats, bend } with the bend in cents), as PitchBend.Curve reads them from the notes JSON.
 * clip: the parameters of the midi-clip they come from, for the curve of the whole clip and the reading of the bends, or null. beats: as in bendCurve.
 */
export function bendCurveOfNotes(notes, clip, rate, samplesPerBar, firstBar, length, beats = barBeats()) {
  if (length <= 0) return null;
  const curve = new Float64Array(length), micro = (beats) => BigInt(Math.round(Number(beats) * 1e6)), spb = BigInt(samplesPerBar), unit = micro(joinsBends(clip) ? beats : 4);
  let any = clip ? addClipBend(curve, clip, rate, samplesPerBar, firstBar) : false;
  for (const note of notes) {
    if (!note.bend) continue;
    // from = (bar - firstBar) * samplesPerBar + (long)(beat * samplesPerBar / quarters), in whole numbers as the build counts
    const from = (note.bar - firstBar) * samplesPerBar + Number(micro(note.beat) * spb / unit), span = Math.max(1, Number(micro(note.beats) * spb / unit));
    const bend = Math.max(-2400, Math.min(2400, note.bend)) / 100;
    for (let i = Math.max(0, from); i < Math.min(length, from + span); i++) curve[i] += bend * (i - from) / span;
    any = true;
  }
  return any ? curve : null;
}

/** A take bent by a curve (PitchBend.Apply on one output): the 16-bit samples through the spectral method, each read at its own sample, rounded half to even. */
export function bendWithCurve(take, curve, M) {
  const last = curve.length - 1, at = (position) => curve[Math.trunc(Math.max(0, Math.min(last, position)))];
  // a float take (an ample 2 block) is read as 16 bits first, halves away from zero (FloatTake.Rounded)
  const shorts = take.channels.map((c) => Float64Array.from(c, (v) => Math.max(-32768, Math.min(32767, Math.sign(v) * Math.floor(Math.abs(v * 32768) + 0.5))) / 32768));
  const bent = bendChannelsWide(shorts, take.sampleRate, at, false, M);
  return { ...take, channels: bent.map((c) => Float32Array.from(c, (v) => Math.max(-32768, Math.min(32767, roundEven(v * 32768))) / 32768)) };
}

/**
 * One channel of the sequencer bent by the bends of its notes (PitchBend.Notes): bends [{ start, length, bend }] (samples, cents), each a glide from the note's
 * pitch at its start to the bend at its end; the 16-bit samples in, the 16-bit samples out (Int16Array). No bend: the same buffer.
 */
export function bendNotes(buffer, rate, bends, M) {
  if (!bends.length) return buffer;
  const curve = new Float64Array(buffer.length);
  for (const { start, length, bend } of bends) {
    for (let i = Math.max(0, start); i < Math.min(buffer.length, start + length); i++) curve[i] += Math.max(-2400, Math.min(2400, bend)) / 100 * (i - start) / Math.max(1, length);
  }
  const bent = bendWithCurve({ sampleRate: rate, channels: [Float64Array.from(buffer, (v) => v / 32768)] }, curve, M).channels[0];
  return Int16Array.from(bent, (v) => Math.round(v * 32768));
}

/** The take of a block bent by the notes of its midi-clip, or the take itself when nothing bends (PitchBend.Apply). */
export function bendTake(take, clip, samplesPerBar, firstBar, M, beats = barBeats()) {
  if (!take?.channels?.length || !clipBends(clip)) return take;
  const curve = bendCurve(clip, take.sampleRate, samplesPerBar, firstBar, take.channels[0].length, beats);
  return curve ? bendWithCurve(take, curve, M) : take;
}
