import { containerView, pruneGroups } from '../../../app/graph.js';

const mapOf = (groups) => Object.fromEntries(groups.map((g) => [g.id, g]));
const listOf = (groups) => Object.values(groups).map(({ id, title, members, x, y, expanded = false }) => ({ id, title, members, x, y, expanded }));
const flatOf = ({ nodes, links = [] }) => ({
  nodes,
  links: links.map(([from, out, to, inp]) => {
    const a = nodes.find((n) => n.id === from), b = nodes.find((n) => n.id === to);
    return { from, out, to, inp, type: a.outs[out][1], outName: a.outs[out][0], inName: b.ins[inp][0] };
  }),
});
const types = (ports) => ports.map(([, type]) => type);

export default {
  prune: ({ board, groups }) => listOf(pruneGroups(mapOf(groups), flatOf(board))),
  shown: ({ board, groups, open = 'root' }) => {
    const { nodes, links } = containerView(flatOf(board), mapOf(groups), open);
    return {
      cards: nodes.map((n) => ({ id: n.id, title: n.title ?? '', x: n.x, y: n.y, ins: types(n.ins), outs: types(n.outs) })),
      links: links.map(([a, out, b, inp]) => `${a} ${out} -> ${b} ${inp}`).sort(),
    };
  },
};
