import { activeParam, callContext, typedCompletion } from '../../note-typed.mjs';

export default {
  context: ({ before }) => { const c = callContext(before); return c && { ...c, used: [...c.used].sort() }; },
  activeParam: ({ before }) => activeParam(callContext(before))?.name,
  completion: ({ before }) => typedCompletion(before),
};
