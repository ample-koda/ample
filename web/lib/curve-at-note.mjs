// The value of a curve parameter at one sample (counted from bar 1), for the parameters read at each note's start ("follows": "note"): the curve
// reader from that sample's bar, its last value. Null for a plain number. Twin of CurveReader.PerSampleFrom(text, ..., start, 1, min, max). Pure.
import { curvePerSample } from './curve-reader.mjs';

/** The value at songSample in the unit of the parameter (hundredths, clamped to min..max), or null when the text is not a curve. */
export function curveAtSample(text, songSample, samplesPerBar, rate, min, max) {
  const s = Math.max(0, Math.trunc(songSample)), bar = Math.floor(s / samplesPerBar) + 1, n = s - (bar - 1) * samplesPerBar + 1;
  const c = curvePerSample(text, samplesPerBar, rate, bar, n, min, max);
  return c ? c[n - 1] : null;
}
