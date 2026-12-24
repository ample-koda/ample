// The numbers and curves of a component's controls: the range of a number property, a number as a component writes it, and a curve as text. Pure.
// @ample:component-ui
// The native twin is src/Ample.Serendipity/ComponentLayout.cs; both read spec-tests/twins/component-values.json.

/** A range for a number property that has no MinValue/MaxValue: what the type usually means (lowest, highest, step). */
const TYPE_RANGES = {
  Percent: [0, 100, 1], Probability: [0, 100, 1], Gain: [-60, 12, 0.5], Frequency: [20, 20000, 1], Velocity: [1, 127, 1],
  Octave: [-4, 4, 1], Int: [0, 100, 1], Float: [0, 100, 0.1], Number: [0, 100, 0.1],
};

/** Whether a layout needs drawn controls: any item that is not the plain field of the panel (a layout of only fields keeps the standard rows). */
export const usesLayout = (nodes) => (nodes || []).some((n) => n.kind !== 'field');

/** The names of the properties a layout shows (the rest stay in the standard rows; a meter names an output, not a property). */
export function propertiesIn(nodes) {
  const names = new Set();
  for (const n of nodes || []) {
    if (n.property && n.kind !== 'meter') names.add(n.property);
    if (n.second) names.add(n.second);
    propertiesIn(n.children).forEach((x) => names.add(x));
  }
  return names;
}

/** The range, step, decimals and scale of a number property: its attributes when there are, else what the type usually means. The highest is above the lowest. */
export function rangeFor(meta) {
  const type = String(meta?.type || '').replace('?', '');
  const [low, high, usual] = TYPE_RANGES[type] || [0, 100, 1];
  const min = Number.isFinite(meta?.min) ? meta.min : low;
  const max = Number.isFinite(meta?.max) && meta.max > min ? meta.max : Math.max(high, min + 1);
  const step = meta?.step > 0 && Number.isFinite(meta.step) ? meta.step : usual;
  // sample-math-ok: the number of decimals a control shows, never a sample
  const decimals = step >= 1 ? 0 : Math.min(4, Math.ceil(-Math.log10(step)));
  return { min, max, step, decimals, scale: type === 'Frequency' && min > 0 ? 'log' : 'lin' };
}

/** The text a number is written with in the song (a component writes them tight: -3dB, 35%). */
export const numberText = (value, unit) => `${Number(Number(value).toFixed(4))}${unit || ''}`;

const within = (v) => Math.min(1, Math.max(0, v));

/** The points of a curve value, x:y pairs from 0 to 1 ("0:0 0.5:1 1:0"); a straight line when there are fewer than two. */
export function curvePoints(text) {
  const points = String(text ?? '').trim().replace(/^"|"$/g, '').split(/\s+/).map((pair) => pair.split(':'))
    .filter((p) => p.length === 2 && p.every((v) => v !== '' && Number.isFinite(Number(v)))).map(([x, y]) => ({ x: within(Number(x)), y: within(Number(y)) }));
  return points.length >= 2 ? points : [{ x: 0, y: 0 }, { x: 1, y: 1 }];
}

/** The text of curve points, in quotes. */
export const curveText = (points) => `"${points.map((p) => `${Number(p.x.toFixed(3))}:${Number(p.y.toFixed(3))}`).join(' ')}"`;
