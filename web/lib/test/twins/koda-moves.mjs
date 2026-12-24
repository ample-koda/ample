import { namedBlocks } from '../../koda-glance.mjs';
import * as presence from '../../koda-presence.mjs';
import { nearestOnRect, newStrand, stepStrand, strandPath } from '../../koda-strand.mjs';

export default {
  // the presence after each step, and whether a bubble may open and Koda is kept at the edge
  presence: ({ start, steps }) => {
    let s = presence.initial(start);
    return steps.map((step) => {
      s = presence[step](s);
      return { place: s.presence, muted: s.muted, pending: s.pending, bubble: presence.mayOpenBubble(s), atEdge: presence.toSaved(s).hidden };
    });
  },
  // the middle of a line on its spring, and the control point it is drawn with
  strand: ({ a, b, moved, steps, dt, slack }) => {
    const s = newStrand(a, b), to = moved ?? b, seen = [];
    for (let i = 0; i < steps; i++) { stepStrand(s, a, to, dt, slack ?? undefined); seen.push([s.x, s.y]); }
    const [, x, y] = /Q(\S+) (\S+) /.exec(strandPath(a, to, s));
    return { seen, control: [Number(x), Number(y)] };
  },
  end: ({ rect, from }) => nearestOnRect(rect, from),
  named: ({ text, ids }) => namedBlocks(text, ids),
};
