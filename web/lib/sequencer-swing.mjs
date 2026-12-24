// The swing of a sequencer (twin of src/Ample.Language/SequencerSwing.cs): `swing 30%` in the block for every channel, `swing=30` on a channel for that one. The word, the range and the rule are
// those of a drums block (swing.mjs): the odd steps come later by a part of a step. Notes swing on sixteenth notes. spec-tests/sequencer-swing/cases.json holds both to it. @ample:swing
import { hundredths } from './fixed-math.mjs';
import { SWING_MAX_HUNDREDTHS, noteSwing } from './swing.mjs';

const SIXTEENTH = 250_000;
const bare = (value) => String(value ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim().replace(/%$/, '').trim();
const inRange = (value) => Math.max(0, Math.min(SWING_MAX_HUNDREDTHS, value));

/** The swing of a channel in hundredths of a percent: its own, else that of the block; null when the channel says something that is no number. */
export function sequencerSwing(block, channel) {
  const own = bare(channel);
  if (own === '') return inRange(hundredths(bare(block), 0));
  const read = hundredths(own, null);
  return read === null ? null : inRange(read);
}

/**
 * A note with its swing: { at, length } in millionths of a quarter note, `at` in its bar. A piece that goes on over the bar line (tied) still ends there.
 */
export function swungNote(at, length, amount, bar, tied = false) {
  const later = amount > 0 ? Number(noteSwing(at, SIXTEENTH, 1, amount)) : 0;
  return { at: at + later, length: later && tied && at + length >= bar ? Math.max(1, length - later) : length };
}
