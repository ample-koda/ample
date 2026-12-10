// The one reader of a number parameter written as a curve (auto, lfo or env): the value per sample in the unit of the parameter, in hundredths, clamped to the
// range of the parameter (twin of Ample.Audio.Engine.CurveReader; corpus spec-tests/curves/reader.json). Pure.
import { panPoints } from './live-pan-auto.mjs';
import { curveAt } from './clientside-control-curves.mjs';

/** The value per sample of a parameter text that is a curve, or null (Float64Array of length values). */
export function curvePerSample(text, samplesPerBar, rate, firstBar, length, min, max) {
  const t = String(text ?? '').trim().replace(/^"|"$/g, '').trim();
  if (!/^(auto|lfo|env)\(/.test(t)) return null;
  const points = panPoints(t, samplesPerBar, rate, true);
  if (!points) return null;
  const clamp = (v) => Math.round(Math.max(min * 100, Math.min(max * 100, v * 100)));
  const ints = curveAt(points, firstBar, samplesPerBar, length, clamp), out = new Float64Array(length);
  for (let i = 0; i < length; i++) out[i] = ints[i] / 100;
  return out;
}

/** The value at a sample, or the fixed value when there is no curve. */
export const curveValueAt = (curve, sample, fixedValue) => (!curve || curve.length === 0 ? fixedValue : curve[Math.max(0, Math.min(curve.length - 1, Math.trunc(sample)))]);
