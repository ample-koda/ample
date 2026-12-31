// Where a clip is while the song plays: the bar of the song that sounds now, turned into a position inside the clip (the Jam shows it as a second playhead).
// A clip is placed in the song in parts ({ at, length } in bars, 1-based); its notes start at the beginning of its first part, and a second part plays the bars that lie there, counted from
// the first part.

/**
 * The position inside a clip, in ticks, for a bar of the song (fractional, 1-based). Null when the clip does not sound at that bar.
 * `bars` is the length of one bar in ticks, or the bars of the clip (BarTicks) in a song with later meters; a clip without parts is there for the whole song from bar 1.
 * again: the clip says `placements restart`, so every part begins with its first bar (clip-places.mjs). hidden: the bars of its notes that the clip hides at its start (clip-window.mjs).
 */
export function clipTickAt(parts, bar, bars, again = false, hidden = 0) {
  if (!Number.isFinite(bar) || !(typeof bars === 'number' ? bars > 0 : bars)) return null;
  // from a place in bars counted from the start of the clip to ticks
  const ticks = (at) => (typeof bars === 'number' ? (at + hidden) * bars : bars.tickAt(at + hidden + 1));
  if (!parts?.length) return bar >= 1 ? Math.round(ticks(bar - 1)) : null;
  // the engine counts the bars of a clip from its first part, also over a gap: a part at bar 17 of a clip that begins at 1 plays its bar 17
  const origin = Math.min(...parts.map((p) => p.at)), part = parts.find((p) => bar >= p.at && bar < p.at + p.length);
  return part ? Math.round(ticks(bar - (again ? part.at : origin))) : null;
}
