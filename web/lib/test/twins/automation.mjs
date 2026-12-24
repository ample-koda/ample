import * as model from '../../automation-model.mjs';

const range = (r) => r && { min: r.min, max: r.max, unit: r.unit, log: !!r.log };

export default {
  range: ({ type, name, params = {} }) => range(model.automationRange(type, name, params)),
  isAutomation: ({ text }) => model.isAutomation(text),
  unreadable: ({ text, decimals = 0 }) => model.unreadableAuto(text, decimals),
  parse: ({ text, decimals = 0 }) => model.parseAuto(text, decimals),
  format: ({ points }) => model.formatAuto(points),
  startingPoints: ({ text, fallback, bars }) => model.startingPoints(text, fallback, bars),
  valueAt: ({ points, bar, log = false }) => model.automationValueAt(points, bar, { log }),
  drawnPath: ({ points }) => model.drawnPath(points),
  previewWindow: ({ center, total, size = 8 }) => model.previewWindow(center, total, size),
};
