// Two tabs that change one saved object (M25): each writes only what it changed itself, and keeps what the other one wrote. Pure.
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b), isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);

/** base: what this tab read or wrote last; mine: what it has now; theirs: what is saved now. depth: how many levels are merged key by key. Gives what to save. */
export function mergeKeys(base, mine, theirs, depth = 1) {
  const out = { ...theirs };
  for (const key of new Set([...Object.keys(base), ...Object.keys(mine)])) {
    if (same(base[key], mine[key])) continue;
    if (!(key in mine)) { delete out[key]; continue; }
    const deeper = depth > 1 && [base[key] ?? {}, mine[key], theirs[key] ?? {}].every(isObject);
    out[key] = deeper ? mergeKeys(base[key] ?? {}, mine[key], theirs[key] ?? {}, depth - 1) : mine[key];
  }
  return out;
}
