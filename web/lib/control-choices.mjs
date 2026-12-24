// The controls of a song that can steer a parameter, and the range that the curve of one shows. Pure.
// The native twins are src/Ample.Serendipity/ControlSteering.cs and ControlLine.cs; both sides read spec-tests/twins/control-choices.json.

/** The controls of the song: [{ block, output, type, label }] (an output whose type starts with control), without those of one block: a block does not steer itself. */
export function controlsOf(nodes, except = '') {
  const unit = (type) => (type === 'control' ? '' : ` (${type.slice(8, -1)})`);
  return nodes.filter((n) => n.id !== except).flatMap((n) => n.outs.map(([output, type]) => ({ output, type: String(type) })).filter((o) => o.type.startsWith('control'))
    .map((o) => ({ block: n.id, output: o.output, type: o.type, label: `${n.title}.${o.output}${unit(o.type)}` })));
}

/** The control that steers a parameter of a block now, as { block, output }, or null. */
export function steeredBy(block, parameter) {
  const from = block?.froms?.find((f) => f.input === parameter);
  return from ? { block: from.block, output: from.output } : null;
}

/** The range a lane shows: a general control 0 to 1000, one with a unit the range its values really have. */
export function laneRange({ unit, values }) {
  if (!unit || !values.length) return { low: 0, high: 1000 };
  let low = Infinity, high = -Infinity;
  for (const v of values) { if (v < low) low = v; if (v > high) high = v; }
  return high > low ? { low, high } : { low, high: low + 1 };
}
