import * as model from '../../curve-place.mjs';

export default { valueAt: ({ text, bar, barSeconds = 2 }) => model.curveValueAtBar(text, bar, barSeconds) };
