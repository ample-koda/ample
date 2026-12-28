import { FoldState, folds, matches, parts, shows, smallClips, soundsAt } from '../../many-lines.mjs';

export default {
  folds: ({ choice, count, from }) => folds(choice, count, from),
  parts: ({ lines }) => parts(lines),
  shows: ({ folds: folded = false, open = false, kept = false, only = null }) => shows(folded, open, kept, only),
  matches: ({ search, names }) => matches(search, names),
  sounds: ({ clips, bar }) => soundsAt(clips, bar),
  small: ({ lines, bands }) => smallClips(lines, bands),
  open: ({ folds: folded = false, opened = [], closed = [], then, ask }) => {
    const state = new FoldState();
    state.folds = folded;
    for (const title of opened) state.set(title, true);
    for (const title of closed) state.set(title, false);
    if (then !== undefined) state.folds = then;
    return state.isOpen(ask);
  },
};
