import * as values from '../../component-values.mjs';

export default {
  usesLayout: ({ nodes }) => values.usesLayout(nodes),
  propertiesIn: ({ nodes }) => [...values.propertiesIn(nodes)].sort(),
  range: ({ property }) => values.rangeFor(property),
  numberText: ({ value, unit }) => values.numberText(value, unit),
  curve: ({ text }) => values.curvePoints(text),
  curveText: ({ text }) => values.curveText(values.curvePoints(text)),
};
