import { TINTS, tintOf } from '../../tint.mjs';
import { blockHue } from '../../wave-shape.mjs';

export default {
  tints: () => TINTS,
  tintOf: ({ tint }) => tintOf({ tint }),
  hue: ({ block }) => blockHue(block),
};
