// The frames of a length in beats, as the engine counts them: trunc(beats * samplesPerBar / beatsPerBar) in decimal arithmetic (the notes carry beat and beats as decimals).
// A float product can land a hair under or over a whole frame, so the number is taken as the decimal text it was read from and worked out in whole numbers. @ample:note-frames

const decimalOf = (x) => {
  // the shortest text that reads back as the same number is the decimal the song wrote (up to 15 digits); an exponent is expanded
  const m = /^(-?)(\d+)(?:\.(\d+))?(?:e([+-]?\d+))?$/i.exec(String(x));
  if (!m) return null;
  const digits = BigInt(m[2] + (m[3] ?? '')), scale = (m[3]?.length ?? 0) - Number(m[4] ?? 0);
  const signed = m[1] ? -digits : digits;
  return scale >= 0 ? { num: signed, den: 10n ** BigInt(scale) } : { num: signed * 10n ** BigInt(-scale), den: 1n };
};

/** True when a piece that ends at frame `end` goes on with a tied piece that starts at `start` (twin of TieJoin.Continues: within 2 frames). */
export const TIE_JOIN_FRAMES = 2;
export const tieContinues = (end, start) => Math.abs(end - start) <= TIE_JOIN_FRAMES;

/**
 * The frames a synth allows between tied pieces (twin of TieJoin.FramesOf): 0 (the exact frame, as 0.1.32) when its played parameters say
 * ties ample-legacy-v0.1.32 or ties restrike (an ample 1 synth gets the first from stepParams), else TIE_JOIN_FRAMES.
 */
export const tieFramesOf = (params) => ['ample-legacy-v0.1.32', 'restrike'].includes(String(params?.ties ?? '').trim().replace(/^"|"$/g, '')) ? 0 : TIE_JOIN_FRAMES;

/** True when a block strikes every piece of a tied note again (twin of TieJoin.Restrikes): its played parameters say ties restrike (an ample 1 block gets it from stepParams). */
export const tiesRestrike = (params) => String(params?.ties ?? '').trim().replace(/^"|"$/g, '') === 'restrike';

/**
 * The notes ({ bar, beat, beats, pitch, channel, tie }) with each tied piece joined to the note of its pitch and channel that ends where it starts (TieJoin.Heads):
 * that note gets the beats up to the end of the piece and the piece is left out. The input is not changed.
 */
export function joinTiedNotes(notes, samplesPerBar, beatsPerBar = 4) {
  const out = [], open = new Map(), frame = (bar, beat) => bar * samplesPerBar + beatFrames(beat, samplesPerBar, beatsPerBar);
  for (const n of notes) {
    const start = frame(n.bar, n.beat ?? 0), end = start + Math.max(1, beatFrames(n.beats ?? 4, samplesPerBar, beatsPerBar)), key = `${n.channel ?? 0}:${n.pitch}`, head = open.get(key);
    if (n.tie === true && head && tieContinues(head.end, start)) {
      head.note.beats = Math.max(head.note.beats ?? 4, (n.bar - head.note.bar) * beatsPerBar + (n.beat ?? 0) + (n.beats ?? 4) - (head.note.beat ?? 0));
      head.end = Math.max(head.end, end);
      continue;
    }
    const note = { ...n };
    out.push(note);
    open.set(key, { note, end });
  }
  return out;
}

/**
 * The tied pieces among MIDI-effect notes ({ bar, beat, beats, pitch, channel, tie }) that continue a note, each with that note: the earlier note of the same
 * pitch and channel that ends where the piece starts, in beats (twin of MidiEffects.Continued). A Map from piece to note; the notes are not changed.
 */
export function continuedPieces(notes, barBeats) {
  const int = (v, d) => Number.isFinite(Number.parseInt(v, 10)) ? Number.parseInt(v, 10) : d;
  const at = (n) => ((int(n.bar, 1) - 1) * barBeats) + Number(n.beat || 0), pieces = new Map(), seen = [];
  for (const note of [...notes].sort((a, b) => at(a) - at(b))) {
    const head = note.tie === true ? seen.findLast((k) => int(k.pitch, 60) === int(note.pitch, 60) && (k.channel ?? 0) === (note.channel ?? 0)
      && Math.abs(at(k) + Number(k.beats ?? 4) - at(note)) < 1e-6) : undefined;
    if (head) pieces.set(note, head);
    seen.push(note);
  }
  return pieces;
}

/** Whether a strum or a humanize keeps a tied piece with its note (played values: an ample 1 block without the word gets ties restrike from the steps). */
export const keepsTies = (params) => String(params?.ties ?? 'join').trim().replace(/^"|"$/g, '') !== 'restrike';

/** trunc(beats * samplesPerBar / beatsPerBar) for a decimal number of beats and a decimal beats per bar (twin of the decimal arithmetic of OneShotSampler and Synth.VoicesOf). */
export function beatFrames(beats, samplesPerBar, beatsPerBar) {
  const d = Number.isFinite(beats) && Number.isInteger(samplesPerBar) && beatsPerBar > 0 ? decimalOf(beats) : null, p = d ? decimalOf(beatsPerBar) : null;
  if (!d || !p) return Math.trunc(beats * samplesPerBar / beatsPerBar);
  return Number((d.num * BigInt(samplesPerBar) * p.den) / (d.den * p.num));   // BigInt division truncates toward zero, as a cast to long does
}

/**
 * A note held over a bar line (a note of a MIDI file, midiSourceEvents) as the engine's midi block gives it: cut at each bar line, every piece after the first
 * marked tie (the Midi renderer in Renderers.cs), so `ties join` plays one note and `ties restrike` strikes each piece (#1830). Other notes stay as they are.
 * When a note was cut the list is put in order of bar, beat and pitch, as the midi block writes it: round robins and random picks count the notes in that order.
 * beatsPerBar is the meter of the song (a note of a 5/4 bar may end after beat 4).
 */
export function splitAtBars(notes, beatsPerBar = 4) {
  const out = [];
  let cut = false;
  for (const note of notes) {
    const beat = note.beat ?? 0, beats = note.beats ?? 1;
    if (!(beat + beats > beatsPerBar)) { out.push(note); continue; }
    let bar = note.bar ?? 1, at = beat, left = beats;
    cut = true;
    for (let first = true; left > 0; first = false) {
      const length = Math.min(left, beatsPerBar - at), piece = { ...note, bar, beat: at, beats: length };
      if (!first) piece.tie = true;
      out.push(piece);
      left -= length; bar += 1; at = 0;
    }
  }
  return cut ? out.sort((a, b) => (a.bar ?? 1) - (b.bar ?? 1) || (a.beat ?? 0) - (b.beat ?? 0) || (a.pitch ?? 0) - (b.pitch ?? 0)) : out;
}
