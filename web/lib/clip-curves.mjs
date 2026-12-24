// The curves of a midi-clip whose notes begin again at every placement (placements restart) begin again with the notes: the twin of src/Ample.Audio/Engine/ClipCurves.cs.
// spec-tests/clip-placements/curves.json holds both to it. Pure. @ample:placements

/**
 * The points of a curve ([{ sample, value }] from sample 0, joined by straight lines) once for every placement ([{ offset, bars }], see clip-places.mjs); as they are without placements.
 * Between two placements the last value stays, and a placement begins with a jump to the first: two points on one sample.
 */
export function curveAgain(points, places, samplesPerBar) {
  if (!places || !points?.length) return points;
  const made = [];
  for (const { offset, bars } of places) {
    const start = offset * samplesPerBar, length = bars * samplesPerBar;
    if (made.length && made.at(-1).sample < start) made.push({ sample: start, value: made.at(-1).value });
    let next = 0;
    while (next < points.length && points[next].sample <= 0) next++;
    made.push({ sample: start, value: points[Math.max(0, next - 1)].value });
    for (; next < points.length && points[next].sample < length; next++) made.push({ sample: start + points[next].sample, value: points[next].value });
    if (next === points.length || next === 0) continue;
    const a = points[next - 1], b = points[next], from = Math.max(0, a.sample);
    made.push({ sample: start + length, value: a.value + Math.trunc((b.value - a.value) * (length - from) / Math.max(1, b.sample - from)) });
  }
  return made;
}
