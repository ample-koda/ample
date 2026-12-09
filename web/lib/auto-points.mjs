// The one place that cuts the text of an auto(position:value, ...) curve into its points; the automation of a block (automation-model.mjs) and the curves inside
// a note (note-curves.mjs) both call it. Twin of src/Ample.Language/AutoPoints.cs.
/** [{ position, value }] of the point texts, or null when the text is not auto(...) or a point has no position before its colon. lenient: spaces and empty points are allowed. */
export function splitAutoPoints(text, lenient) {
  const t = lenient ? String(text).trim() : String(text);
  if (!t.startsWith('auto(') || !t.endsWith(')')) return null;
  let parts = t.slice(5, -1).split(',');
  if (lenient) parts = parts.map((p) => p.trim()).filter(Boolean);
  const points = [];
  for (const part of parts) {
    const colon = part.indexOf(':');
    if (colon <= 0) return null;
    points.push({ position: part.slice(0, colon), value: part.slice(colon + 1) });
  }
  return points;
}
