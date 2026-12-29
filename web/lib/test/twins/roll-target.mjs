import { rollTargetOf } from '../../roll-target.mjs';
import { graphOf } from '../twin-graph.mjs';

export default {
  clip: ({ song, selected }) => { const target = rollTargetOf(graphOf(song), selected); return target.kind === 'clip' ? target.id : null; },
};
