import { blocksAfter, partsOf } from '../../jam-lane-model.mjs';
import { graphOf } from '../twin-graph.mjs';

export default {
  parts: ({ song, block }) => {
    const node = graphOf(song).nodes.find((n) => n.id === block), { parts } = song.blocks.find((b) => b.name === block);
    return partsOf({ ...node, parts }).map((p) => ({ at: p.at, length: p.length, name: p.name ?? '' }));
  },
  after: ({ song, block }) => {
    const { nodes, links } = graphOf(song);
    return blocksAfter(block, nodes, links).map((n) => n.id);
  },
};
