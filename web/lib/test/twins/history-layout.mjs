import { branchTree, foldable, goButton, revisionFacts, revisionGraph } from '../../../app/history-layout.js';
import { histModel } from '../../../app/history-model.js';
import { goTargets } from '../../history-go.mjs';

// a revision as the server sends it: the record of AMPLE Redux as its name
const model = ({ nodes, ...history }) => histModel({
  tags: [], ...history, nodes: nodes.map(({ redux, ...n }) => ({ parentId: null, ...n, reduxRef: redux === undefined ? null : `AR-${redux}` })),
});

export default {
  tree: ({ history, chosen, folded, withDropped, query }) => {
    const { boxes, width, height } = branchTree(model(history), { chosen, folded: new Set(folded), withDropped, query });
    return { width, height, boxes: boxes.map(({ line, tip, dots, ...box }) => ({ ...box, name: line.name, tip: tip?.nodeId, dots: dots.map((n) => n.nodeId) })) };
  },
  foldable: ({ history, withDropped }) => foldable(model(history), withDropped),
  graph: ({ history, advanced, newestFirst }) => {
    const { lanes, slots } = revisionGraph(model(history), advanced, newestFirst);
    return { lanes, slots: slots.map(({ node, ...slot }) => ({ ...slot, node: node.nodeId })) };
  },
  facts: ({ history, node, advanced }) => {
    const m = model(history);
    return revisionFacts(m, m.byId.get(node), advanced);
  },
  go: ({ history, node }) => goButton(goTargets(history.lines, node, history.current)),
};
