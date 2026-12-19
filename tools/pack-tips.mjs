// The tips of the sets of AMPLE's audio packs: `tip` per set in audio-packs/packs.json is the source, and the catalog the program embeds
// (audio-packs/packs-index.json, `tips`: set name to text) carries them, so installed packs get a tip without new zips and no set.json changes.
// Written by tools/build-sample-pack-zips.mjs (with the zips, or alone with --tips); read by PackCatalog (src/Ample.Audio/Engine/PackCatalog.cs).

/** The tips of a pack's sets as { set: text } in the order of packs.json, or undefined when no set has one. */
export function tipsOf(pack) {
  const sets = (pack && pack.sets) || [];
  const tips = Object.fromEntries(sets.filter((s) => typeof s.tip === 'string' && s.tip).map((s) => [s.name, s.tip]));
  return Object.keys(tips).length ? tips : undefined;
}

/** The catalog with the tips of packs.json: every entry keeps its other fields and order; a pack without tips has no `tips`. */
export function withTips(index, packs) {
  return index.map((entry) => {
    const { tips: _old, ...rest } = entry;
    const tips = tipsOf(packs.find((p) => p.id === entry.id));
    return tips ? { ...rest, tips } : rest;
  });
}
