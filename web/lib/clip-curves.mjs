// The curves of a midi-clip whose notes begin again at every placement (placements restart) begin again with the notes: the twin of src/Ample.Audio/Engine/ClipCurves.cs.
// spec-tests/clip-placements/curves.json holds both to it. Pure. @ample:placements

/**
 * The points of a curve ([{ sample, value }] from sample 0, joined by straight lines) once for every placement ([{ offset, bars, from }], see clip-places.mjs); as they are without placements.
 * Between two placements the last value stays, and a placement begins with a jump to the first: two points on one sample.
 */
export function curveAgain(points, places, samplesPerBar) {
  if (!places || !points?.length) return points;
  const made = [];
  // what the curve has at a sample between a point and the one before it
  const between = (next, at) => {
    const a = points[next - 1], b = points[next], from = Math.max(0, a.sample);
    return a.value + Math.trunc((b.value - a.value) * (at - from) / Math.max(1, b.sample - from));
  };
  for (const { offset, bars, from = 0 } of places) {
    // hidden: the samples of the curve before the first bar that is seen (clip-window.mjs)
    const start = offset * samplesPerBar, hidden = from * samplesPerBar, length = hidden + bars * samplesPerBar;
    if (made.length && made.at(-1).sample < start) made.push({ sample: start, value: made.at(-1).value });
    let next = 0;
    while (next < points.length && points[next].sample <= hidden) next++;
    const onTheWay = hidden > 0 && next > 0 && next < points.length && points[next - 1].sample < hidden;
    made.push({ sample: start, value: onTheWay ? between(next, hidden) : points[Math.max(0, next - 1)].value });
    for (; next < points.length && points[next].sample < length; next++) made.push({ sample: start + points[next].sample - hidden, value: points[next].value });
    if (next === points.length || next === 0) continue;
    made.push({ sample: start + length - hidden, value: between(next, length) });
  }
  return made;
}
