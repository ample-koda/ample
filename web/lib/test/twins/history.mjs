import { histModel, lineChain, lineChildren, lineParent, shortId } from '../../../app/history-model.js';

const model = (history) => histModel({ tags: [], ...history });

export default {
  lineOf: ({ history }) => Object.fromEntries(model(history).lineOf),
  parent: ({ history, name }) => lineParent(model(history), name),
  // the rows of the outline: the way from the root line to the current one, then the lines forked from it
  branches: ({ history }) => {
    const m = model(history), current = history.lines.some((l) => l.name === history.current) ? history.current : m.lines[0].name;
    const chain = lineChain(m, current);
    return [...chain.map((name, depth) => ({ name, depth })), ...lineChildren(m, current, false).map((name) => ({ name, depth: chain.length }))];
  },
  shortId: ({ id }) => shortId(id),
};
