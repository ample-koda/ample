import { controlsOf, laneRange, steeredBy } from '../../control-choices.mjs';
import { documentOf, graphOf } from '../twin-graph.mjs';

export default {
  controls: ({ song, except }) => controlsOf(graphOf(song).nodes, except),
  steeredBy: ({ song, block, parameter }) => steeredBy(documentOf(song).blocks.find((b) => b.name === block), parameter),
  range: ({ unit, values }) => laneRange({ unit, values }),
};
