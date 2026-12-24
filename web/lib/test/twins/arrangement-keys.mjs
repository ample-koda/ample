import * as keys from '../../arrangement-keys.mjs';

export default {
  moved: ({ at, length, delta }) => keys.movedClip({ at, length }, delta),
  resized: ({ at, length, delta }) => keys.resizedClip({ at, length }, delta),
  ruler: ({ range = null, step, shift = false, lastBar }) => keys.rulerStep(range, step, shift, lastBar),
};
