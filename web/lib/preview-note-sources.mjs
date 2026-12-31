// What the browser preview cannot take from the notes of an instrument, so the instrument plays its built take (#2018 review 3). @ample:preview-note-sources
// - Controllers of a midi-clip (cc and the named ones): the engine applies them to the take (CcLanes for the synth 2.0 matrix and the sampler 2.0,
//   ClipControls.Apply for volume, expression and pan of every instrument); the notes the preview reads carry none of them.
// - A MIDI file in a song whose bar is not 4 quarter notes: the engine's midi block cuts the file in bars of 4 quarter notes in every meter (Renderers.cs,
//   `4L * ppq`), while midiSourceEvents uses the song meter, so the notes land elsewhere than in the build.

/** The controller parameters of a midi-clip (ClipControlSyntax.Named and cc). */
export const CLIP_CONTROLLERS = ['cc', 'modwheel', 'volume', 'expression', 'pan', 'sustain', 'reverb_send', 'chorus_send'];

/** The controllers a midi-clip writes, by name. */
export const clipControllers = (params) => CLIP_CONTROLLERS.filter((name) => String(params?.[name] ?? '').replace(/^"|"$/g, '').trim().length > 0);

/** The controllers the build turns into gains on the take of every instrument (ClipControls.Apply), whatever block plays the clip. */
export const CLIP_LEVELS = ['volume', 'expression', 'pan'];

/** The levels a midi-clip writes, by name. The browser instruments play notes only, so a clip with one of these is heard from the built take (#3152). */
export const clipLevels = (params) => clipControllers(params).filter((name) => CLIP_LEVELS.includes(name));

/** Why the instruments of the browser do not play this clip as the build does, or null. */
export const clipLevelProblem = (name, params) => {
  const written = clipLevels(params);
  return written.length ? `its clip ${name} writes ${written.join(', ')}, which the browser preview does not play` : null;
};

/** Why the notes of the MIDI file block `name` land elsewhere than in the build in this meter, or null (4 quarter notes a bar). */
export const midiFileMeterProblem = (name, beatsPerBar) => beatsPerBar !== 4
  ? `the build reads the MIDI file of ${name} in bars of 4 quarter notes, not in the meter of the song` : null;

/**
 * Why the notes that reach block `id` (its `notes` input, through midi blocks such as transpose or chord) cannot be played by a browser twin as the build
 * plays them, or null. links: [{ from, to, type, inName, disabled }]; nodeOf(id): { tpl, params } or undefined; beatsPerBar: the song meter.
 */
export function noteSourceProblem(id, links, nodeOf, beatsPerBar, input = 'notes') {
  const seen = new Set();
  let at = id, name = input;
  while (!seen.has(at)) {
    seen.add(at);
    const link = links.find((item) => item.to === at && item.type === 'midi' && item.inName === name && !item.disabled);
    const source = link ? nodeOf(link.from) : null;
    if (!source) return null;
    if (source.tpl === 'midi-clip') {
      const written = clipControllers(source.params);
      return written.length ? `its clip ${link.from} writes ${written.join(', ')}, which the browser preview does not play` : null;
    }
    if (source.tpl === 'midi') {
      return midiFileMeterProblem(link.from, beatsPerBar);
    }
    at = link.from;
    name = 'notes';
  }
  return null;
}

const MICROBEATS = 1_000_000;
const MICRO_TEXT = /^(0|[1-9]\d*)(?:\.(\d{1,6}))?$/;

/** A beat or length of the legacy decimal form in microbeats, or null (twin of StructuredMidiNotes.TryMicrobeats: at most 4 beats, no leading zero). */
function microbeats(text) {
  const m = MICRO_TEXT.exec(text);
  if (!m) return null;
  const whole = Number(m[1]), fraction = Number((m[2] ?? '').padEnd(6, '0'));
  return whole > 4 || (whole === 4 && fraction !== 0) ? null : whole * MICROBEATS + fraction;
}

/** How far an end and a start may lie apart, in microbeats: as wide as the widest gap an instrument joins (twin of TiedNotes.Tolerance, which says why). */
export const TIE_TOLERANCE = 500;

/** Marks each piece that goes on with one of its voice that starts before it and ends where it starts (twin of TiedNotes.GoOn). */
function markTies(pieces) {
  const steps = new Map(), step = (at) => Math.floor(at / TIE_TOLERANCE), sorted = [...pieces].sort((a, b) => a.start - b.start);
  for (let from = 0, to; from < sorted.length; from = to) {
    const { start } = sorted[from], at = step(start);
    for (to = from; to < sorted.length && sorted[to].start === start; to++) {
      const { key, note } = sorted[to];
      if (steps.has(`${key}:${at}`) || steps.get(`${key}:${at - 1}`)?.last >= start - TIE_TOLERANCE || steps.get(`${key}:${at + 1}`)?.first <= start + TIE_TOLERANCE) note.tie = true;
    }
    for (const { key, beats } of sorted.slice(from, to)) {
      const end = start + beats, known = steps.get(`${key}:${step(end)}`) ?? { first: end, last: end };
      steps.set(`${key}:${step(end)}`, { first: Math.min(known.first, end), last: Math.max(known.last, end) });
    }
  }
}

/**
 * The notes of a midi-clip `notes` text as the engine reads them (StructuredMidiNotes.TryParse and the midi-clip renderer): the quotes around the value are not
 * part of it, and a note cut at a bar line (`;tie=N`) is one note: a piece that goes on with one of the same number and pitch that ends where it starts has
 * `tie: true` (it is not struck again). byNumber: the reading of ample 1 to 3 (tiesByPitch): every piece after the first with the number. Twin: TiedNotes.GoOn.
 * ppq: the `ppq` of the clip (integer ticks when it is not 1000000). [{ bar, beat, beats, pitch, velocity, pan }], or null for a text the browser does not read
 * (channel, bank and program, other note marks) or that the engine refuses. Twin: web/app/clientside-preview.js fetchClipNotes.
 */
export function clipNoteEvents(text, { ppq = MICROBEATS, beatsPerBar = 4, byNumber = false } = {}) {
  const value = String(text ?? '').trim().replace(/^"+|"+$/g, '');
  if (value.length > 4_000_000 || !Number.isInteger(ppq) || ppq < 1 || ppq > MICROBEATS) return null;
  const entries = value.split(/\s+/).filter(Boolean);
  if (entries.length > 100_000) return null;
  const barMicro = Math.round(beatsPerBar * MICROBEATS), barTicks = Math.round(beatsPerBar * ppq), seen = new Set(), notes = [], pieces = [];
  for (const entry of entries) {
    const semicolon = entry.indexOf(';'), fields = (semicolon < 0 ? entry : entry.slice(0, semicolon)).split(':');
    if (fields.length !== 5 || ![0, 3, 4].every((i) => /^\d+$/.test(fields[i]))) return null;
    const [bar, pitch, velocity] = [Number(fields[0]), Number(fields[3]), Number(fields[4])];
    if (bar < 1 || bar > 1_000_000 || pitch > 127 || velocity < 1 || velocity > 127) return null;
    let tie = -1;
    if (semicolon >= 0) {
      const mark = /^tie=(\d+)$/.exec(entry.slice(semicolon + 1));
      if (!mark || Number(mark[1]) > 2_000_000) return null;
      tie = Number(mark[1]);
    }
    let beat, beats;
    if (ppq === MICROBEATS) {
      beat = microbeats(fields[1]); beats = microbeats(fields[2]);
      if (beat === null || beats === null || beat >= barMicro || beats < 1 || beat > barMicro - beats) return null;
    } else {
      if (!/^\d+$/.test(fields[1]) || !/^\d+$/.test(fields[2])) return null;
      const at = Number(fields[1]), length = Number(fields[2]);
      if (at >= barTicks || length < 1 || at > barTicks - length) return null;
      beat = Math.trunc(at * MICROBEATS / ppq); beats = Math.trunc(length * MICROBEATS / ppq);
    }
    const note = { bar, beat: beat / MICROBEATS, beats: beats / MICROBEATS, pitch, velocity, pan: 0 };
    if (tie >= 0 && byNumber && seen.has(tie)) note.tie = true;
    if (tie >= 0) {
      const start = (bar - 1) * barMicro + beat;
      seen.add(tie);
      pieces.push({ note, key: `${tie}:${pitch}`, start, beats });
    }
    notes.push(note);
  }
  if (!byNumber) markTies(pieces);
  return notes;
}

/** Whether notes hold a piece that goes on with an earlier one (a tied note). */
export const hasTiedNotes = (notes) => Array.isArray(notes) && notes.some((n) => n.tie === true);
