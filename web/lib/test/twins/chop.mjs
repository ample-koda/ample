import { parsePattern, parseStarts } from '../../clientside-chop.mjs';

export default {
  // the cuts of a list that is right, in milliseconds (a wrong word is an error in the browser and left out by the editor)
  cuts: ({ text }) => parseStarts(text, 1000, 60_000),
  parsePattern: ({ text, slices }) => {
    try { return { steps: parsePattern(text, slices) }; } catch (error) { return { error: error.message }; }
  },
};
