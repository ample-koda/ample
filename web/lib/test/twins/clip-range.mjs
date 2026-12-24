import * as range from '../../clip-range.mjs';

const STEPS = { start: range.withStart, end: range.withEnd, span: range.withSpan, zoom: range.zoomed, pan: range.panned, zoomToPart: range.zoomedToPart };

export default {
  seconds: ({ text }) => range.secondsOf(text),
  region: ({ total, from, to, steps = [] }) => {
    const r = steps.reduce((now, [step, ...args]) => STEPS[step](now, ...args), range.clipRange(total, from, to));
    return { ...r, whole: range.isWhole(r) };
  },
};
