// The name of the next version of a song: song, song_2, song_3 ... The Studio has the same rule (src/Ample.Serendipity/SongVersions.cs); spec-tests/nectar/next-version.json holds both. No DOM.

/**
 * The name for a new version of `name` (without the extension) next to the names that are taken (in any letter case, as Windows sees them). It goes on from the highest version
 * that is there, so a version that was deleted in the middle does not come back under a later song.
 */
export function nextVersion(name, taken) {
  const number = /^(.+)_(\d{1,6})$/.exec(name);
  const stem = number && Number(number[2]) >= 2 ? number[1] : name;
  let highest = 1;
  for (const other of taken) {
    const lower = String(other).toLowerCase(), start = `${stem.toLowerCase()}_`;
    if (lower.startsWith(start) && /^\d{1,6}$/.test(lower.slice(start.length))) highest = Math.max(highest, Number(lower.slice(start.length)));
  }
  return `${stem}_${Math.max(highest, number && stem !== name ? Number(number[2]) : 1) + 1}`;
}
