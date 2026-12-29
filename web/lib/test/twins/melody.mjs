import * as model from '../../melody-model.mjs';

const except = (notes, i) => (i === undefined ? null : notes[i]);
// a text that is not understood is left alone by both editors, so only that and its first reason are compared
const read = ({ ok, reasons, notes, marks, total, trailingRest }) => (ok ? { notes, marks, total, trailingRest } : { problem: reasons[0] });

export default {
  midiOf: ({ name }) => model.midiOf(name),
  nameOf: ({ midi }) => model.nameOf(midi),
  number: ({ n }) => model.fmt(n),
  parseMelody: ({ text, ample }) => read(model.parseMelody(text, ample === undefined ? {} : { ample })),
  effectiveVelocity: ({ note, marks }) => model.effectiveVelocity(note, marks),
  writeMelody: ({ notes, marks, trailingRest }) => model.serializeMelody({ notes, marks }, { trailingRest }),
  overlaps: ({ notes, at, len, except: e }) => model.overlaps(notes, at, len, except(notes, e)),
  room: ({ notes, at, limit, except: e }) => model.room(notes, at, limit, except(notes, e)),
  qualityChoices: () => model.QUALITY_CHOICES,
  parseChords: ({ text }) => model.parseChords(text),
  rewriteChords: ({ text }) => model.serializeChords(model.parseChords(text)),
  chordClasses: ({ chord }) => model.chordClasses(model.parseChord(chord)),
  roman: ({ chord, key, minor }) => model.roman(model.parseChord(chord), key, minor),
};
