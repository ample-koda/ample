import { chordIndexes, entryText, parse, parseEntry, voicedPitches } from '../../notes-model.mjs';

const PPQ = 1_000_000;
const entry = (text) => { const note = parseEntry(text, PPQ); return note && entryText(note, PPQ); };

export default {
  // the note as the roll writes it after a change, or null when it is no note
  entry: ({ entry: text }) => entry(text),
  parse: ({ text }) => {
    const { items } = parse(text);
    return { notes: items.filter((i) => i.kind === 'note').map((i) => entry(i.raw)), unread: items.filter((i) => i.kind === 'raw').map((i) => i.text) };
  },
  chord: ({ text, chosen }) => [...chordIndexes(parse(text), chosen)].sort((a, b) => a - b),
  voiced: ({ text, chosen, action }) => voicedPitches(parse(text), chosen, action),
};
