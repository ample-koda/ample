import * as pad from '../../llama-pad.mjs';

export default {
  vowel: ({ value }) => pad.vowelPlace(value),
  mouth: ({ value }) => pad.mouthPlace(value),
  isCurve: ({ value }) => pad.isCurve(value),
  set: ({ at, now = {} }) => pad.setValues(at, now),
  knobValue: ({ value, fallback }) => pad.knobValue(value, fallback),
  knobText: ({ value, unit }) => pad.knobText(value, unit),
  curve: ({ points, key, ...info }) => pad.padCurve(points, key, info),
};
