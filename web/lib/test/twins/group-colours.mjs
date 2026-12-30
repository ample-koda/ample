import { familyOf, groupColourAt, groupColours } from '../../group-colours.mjs';

export default {
  at: ({ index }) => groupColourAt(index),
  family: ({ type }) => familyOf(type),
  blocks: ({ groups, ask }) => ask.map(groupColours(groups).ofBlock),
  groups: ({ groups, ask }) => ask.map(groupColours(groups).ofGroup),
};
