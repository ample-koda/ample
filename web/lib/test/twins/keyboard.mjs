import * as keys from '../../virtual-keys.mjs';
import { barBeats, setBarBeats } from '../../meter.mjs';

const PPQ = 1_000_000;
const inTicks = (notes) => notes.map((n) => ({ at: Math.round(n.start * PPQ), length: Math.round(n.length * PPQ), pitch: n.pitch, velocity: n.velocity }));
const inBeats = (notes) => notes.map((n) => ({ start: n.at / PPQ, length: n.length / PPQ, pitch: n.pitch, velocity: n.velocity }));
const inMeter = (beats, run) => { const before = barBeats(); setBarBeats(beats); try { return run(); } finally { setBarBeats(before); } };

export default {
  isBlack: ({ pitch }) => keys.isBlack(pitch),
  pitchName: ({ pitch }) => keys.pitchName(pitch),
  layout: ({ first, last }) => keys.keyLayout(first, last),
  rangeFor: ({ octave, octaves }) => keys.rangeFor(octave, octaves),
  velocityAt: ({ fraction, fixed }) => keys.velocityAt(fraction, fixed ? 'fixed' : 'touch'),
  snapRange: ({ first, last }) => keys.snapRange(first, last),
  moveRange: ({ first, last, delta }) => keys.moveRange(first, last, delta),
  zoomRange: ({ first, last, more }) => keys.zoomRange(first, last, more),
  scales: () => ({ scales: keys.SCALES, roots: keys.ROOTS }),
  scaleSet: ({ root, scale }) => { const set = keys.scaleSet(root, scale); return set && [...set].sort((a, b) => a - b); },
  snapToScale: ({ pitch, root, scale }) => keys.snapToScale(pitch, keys.scaleSet(root, scale)),
  barAt: ({ x, width, bars }) => keys.barAt(x, width, bars),
  // a take is snapped as takeToItems does it: seconds are beats at 60 bpm
  quantize: ({ notes, grid }) => inBeats(keys.takeToItems(notes.map((n) => ({ at: n.start, end: n.start + n.length, pitch: n.pitch, velocity: n.velocity })), 60, PPQ, grid)),
  takeBars: ({ notes, beatsPerBar }) => inMeter(beatsPerBar, () => keys.takeBars(inTicks(notes), PPQ)),
  selectBars: ({ notes, from, to, beatsPerBar }) => inMeter(beatsPerBar, () => { const { rows, bars } = keys.selectRows(inTicks(notes), from, to, PPQ); return { notes: inBeats(rows), bars }; }),
};
