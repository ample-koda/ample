import { BLOCK_WAVES } from '../../../app/block-waves.js';
import { blockWaveShape, waveLevels } from '../../wave-shape.mjs';

export default {
  choices: () => BLOCK_WAVES.map(({ value, label }) => ({ value, label })),
  levels: ({ pairs, count }) => waveLevels(pairs, count),
  shape: ({ style, pairs, width, height }) => blockWaveShape(style, pairs, width, height),
};
