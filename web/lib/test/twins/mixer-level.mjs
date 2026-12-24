import * as level from '../../mixer-level.mjs';

export default {
  read: ({ text }) => level.readLevel(text),
  typed: ({ text }) => level.typedLevel(text),
  faderAt: ({ db }) => level.faderAt(db),
  aboveScale: ({ db }) => level.aboveScale(db),
  step: ({ db, by }) => level.stepLevel(db, by),
};
