import { blockSubject, codeSubject, explainLocally } from '../../koda-context.mjs';
import { graphOf, templates } from '../twin-graph.mjs';

export default {
  block: ({ song, block }) => { const graph = graphOf(song); return explainLocally(blockSubject(graph.nodes.find((n) => n.id === block), graph, templates), templates); },
  selection: ({ text, selection }) => { const at = text.indexOf(selection); return explainLocally(codeSubject(text, at, at + selection.length), templates); },
};
