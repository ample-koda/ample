import * as model from '../../knob-curve.mjs';

export default {
  movement: ({ moves, range }) => model.movement(moves, range),
  spliced: ({ had = null, points, range }) => model.spliced(had, points, range),
};
