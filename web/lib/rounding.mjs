// How the filters of an eq, filter or reverb count (twin of Ample.Language.Rounding.Of). precise carries extra bits; legacy is version 1.0: whole
// 16-bit steps that round down. The browser twins of eq and filter count in floats, so they are precise only: a legacy block comes from the build.

/**
 * The rounding of a block: a written rounding line wins; a block pinned at 1.0 keeps the old behaviour; everything else is precise.
 * @param {{ params?: Record<string, unknown>, cls?: string, ver?: string }} node A block of the graph (graph.js).
 * @returns {'legacy' | 'precise'}
 */
export function roundingOf(node) {
  const written = String(node?.params?.rounding ?? '').trim().replace(/^"|"$/g, '').trim();
  if (written.length > 0) return written === 'legacy' ? 'legacy' : 'precise';
  return node?.cls === 'pinned' && /^1(\.0)?$/.test(String(node?.ver ?? '')) ? 'legacy' : 'precise';
}
