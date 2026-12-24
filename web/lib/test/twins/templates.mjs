import * as model from '../../template-model.mjs';
import { suggestions } from '../../template-suggest.mjs';

export default {
  blocks: ({ source }) => model.blockRanges(source),
  firstBar: ({ source }) => model.firstBar(source),
  settings: ({ template }) => model.readSettings(template),
  problems: ({ template }) => model.templateProblems(template),
  id: ({ name }) => model.templateId(name),
  suggestions: ({ text }) => {
    const values = model.adjustableValues(text);
    const nodes = model.blockRanges(text).map((b) => ({ id: b.name, tpl: b.type, params: Object.fromEntries(values.filter((v) => v.block === b.name).map((v) => [v.param, v.value])) }));
    return suggestions(nodes).map(({ id, title, why, query }) => ({ id, title, why, kind: query.kind }));
  },
  endpoints: ({ source }) => model.templateEndpoints(source),
};
