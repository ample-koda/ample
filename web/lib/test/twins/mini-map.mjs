import * as mini from '../../mini-map.mjs';

const boundsOf = (cards) => (cards.length ? {
  x0: Math.min(...cards.map((c) => c.x)), y0: Math.min(...cards.map((c) => c.y)),
  x1: Math.max(...cards.map((c) => c.x + c.width)), y1: Math.max(...cards.map((c) => c.y + c.height)),
} : null);

export default {
  fit: ({ cards, width, height }) => mini.miniFit(boundsOf(cards), width, height),
  visible: ({ view, width, height }) => mini.visibleBoard(view, width, height),
  centred: ({ x, y, zoom, width, height }) => mini.centredOn({ x, y }, zoom, width, height),
};
