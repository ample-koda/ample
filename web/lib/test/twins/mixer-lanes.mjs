import * as lanes from '../../mixer-lanes.mjs';
import { graphOf, writtenInput } from '../twin-graph.mjs';

const lane = ({ song, mixer, index }) => { const graph = graphOf(song); return { graph, lane: lanes.laneOf(graph, mixer, index) }; };

export default {
  lane: (a) => {
    const { graph, lane: at } = lane(a);
    return at && { source: at.source.id, effects: at.chain.map((n) => n.id), sends: at.sends.map((n) => n.id), into: `${at.into.to}.${writtenInput(graph, at.into)}`, straight: at.straight };
  },
  send: (a) => { const { graph, lane: at } = lane(a), found = lanes.sendOf(graph, at, a.kind); return found && { send: found.send.id, level: found.level }; },
  keySources: ({ song, block }) => lanes.keySources(graphOf(song), block).map((s) => s.id),
};
