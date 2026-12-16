// Whether the song being rendered is an ample 3 song with float takes everywhere (FloatMode.All). The preview sets it before it renders a node; a core that
// has a 16-bit step reads it and leaves the step out (the twin of the float paths in Effects.cs, ExtraTape.cs, ExtraNormalize.cs and the instruments).
import { blockMode } from './take-precision.mjs';

let all = false;

/** Sets the mode for the renders that follow. */
export const setFloatAll = (value) => { all = value === true; };

/** Sets the mode for one block: its own `takes` word first, then the mode of the song ('none', 'legacy' or 'all'), as TakePrecision.BlockMode. */
export const setFloatForBlock = (songMode, word) => { all = blockMode(songMode, word) === 'all'; };

/** Whether the song is in float-all mode. */
export const floatAll = () => all;

/** A value on the 16-bit grid: rounded to the nearest whole step in a 16-bit song, as it is in float-all mode. */
export const step16 = (x) => (all ? x : Math.round(x));

/** Runs `fn` and puts the mode back as it was when it ends: a block sets its own mode, so the block that asked for it gets its own back (also on a memo hit or an error). */
export const keepFloatMode = async (fn) => {
  const before = all;
  try { return await fn(); } finally { all = before; }
};
