// The pitch bend of the notes that reach a block (twin of PitchBend in the build): the bend curve of a midi-clip (percent of bend_range semitones, 2 when not
// given) plus the ;bend= of single notes (a glide from the note's pitch at its start to the bend at its end), applied to the take of the block that plays them
// with the spectral method of the autotune, rounded to 16 bits as the build rounds it. One step for every instrument twin, as the build has one step for all.
import { isAutomation } from './automation-model.mjs';
import { panPoints } from './live-pan-auto.mjs';
import { absolute, parse } from './notes-model.mjs';
import { roundEven } from './fixed-math.mjs';
import { barBeats } from './meter.mjs';
import { bendChannelsWide } from './clientside-autotune.mjs';

const clean = (v) => String(v ?? '').replace(/^"|"$/g, '').trim();
const BEND = /;bend=-?[1-9]/;

/** Whether a midi-clip's parameters carry a bend (its curve or the ;bend= of a note): PitchBend.Apply reads the audio only then. */
export const clipBends = (clip) => isAutomation(clean(clip?.bend)) || BEND.test(clean(clip?.notes));

/**
 * The bend in semitones per sample (PitchBend.Curve), or null when nothing bends. clip: the midi-clip's parameters { bend, bend_range, notes, ppq };
 * samplesPerBar at `rate`; a note's start and length are counted in quarter notes, 4 to a bar, as PitchBend.Apply counts them.
 */
export function bendCurve(clip, rate, samplesPerBar, firstBar, length) {
  if (length <= 0) return null;
  const curve = new Float64Array(length);
  let any = false;
  const text = clean(clip?.bend);
  if (isAutomation(text)) {
    // the range is the first word in whole semitones, digits only (Renderers.cs: "3 semitones" is 3, "-3" or "1.5" is 2)
    const word = clean(clip?.bend_range).split(' ')[0], range = /^\d{1,9}$/.test(word) ? Math.max(1, Math.min(48, Number(word))) : 2;
    const points = panPoints(text, samplesPerBar, rate);   // whole numbers, as Automation.ParseSamples with scale 1
    if (points) {
      // Automation.CurveAt: the value of every point (clamped to -100..100, times the range: cents), straight lines between them, the ends held
      const cents = points.map((p) => ({ at: p.sample, value: Math.max(-100, Math.min(100, p.value)) * range }));
      let segment = 0;
      for (let i = 0; i < length; i++) {
        const at = (firstBar - 1) * samplesPerBar + i;
        while (segment + 1 < cents.length && at >= cents[segment + 1].at) segment++;
        const a = cents[segment], b = cents[segment + 1];
        const value = !b || at <= a.at ? a.value : a.value + Math.trunc((b.value - a.value) * (at - a.at) / Math.max(1, b.at - a.at));
        curve[i] = value / 100;
        if (value !== 0) any = true;
      }
    }
  }
  const notes = clean(clip?.notes);
  if (BEND.test(notes)) {
    const ppq = Number(clip?.ppq) > 0 ? Number(clip.ppq) : 1_000_000, quarter = BigInt(ppq), spb = BigInt(samplesPerBar), first = BigInt(firstBar - 1) * spb;
    const perBar = BigInt(Math.round(barBeats() * ppq));   // the ticks of a bar of the meter: the note's bar and its beat in that bar
    for (const note of absolute(parse(notes, ppq))) {
      if (!note.bend) continue;
      // from = (bar - firstBar) * samplesPerBar + (long)(beat * samplesPerBar / 4); to = from + max(1, (long)(beats * samplesPerBar / 4)), in whole numbers
      const at = BigInt(note.at), bar = at / perBar, from = Number(bar * spb + (at - bar * perBar) * spb / (4n * quarter) - first);
      const span = Math.max(1, Number(BigInt(note.length) * spb / (4n * quarter))), bend = Math.max(-2400, Math.min(2400, note.bend)) / 100;
      for (let i = Math.max(0, from); i < Math.min(length, from + span); i++) curve[i] += bend * (i - from) / span;
      any = true;
    }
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
export function bendTake(take, clip, samplesPerBar, firstBar, M) {
  if (!take?.channels?.length || !clipBends(clip)) return take;
  const curve = bendCurve(clip, take.sampleRate, samplesPerBar, firstBar, take.channels[0].length);
  return curve ? bendWithCurve(take, curve, M) : take;
}
