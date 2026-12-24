// The loop of the song in whole bars, as the encoders of a Launchkey move it (M25, LK8). Pure. A loop is { start, end }: bars from 1, both ends included.

/** The loop with one end moved by whole bars: it keeps at least one bar and starts at bar 1 or later. Without a loop the bar of the playhead becomes one. */
export function movedLoop(loop, edge, bars, playheadBar) {
  if (!loop) { const bar = Math.max(1, Math.floor(playheadBar)); return { start: bar, end: bar }; }
  return edge === 'end' ? { ...loop, end: Math.max(loop.start, loop.end + bars) } : { ...loop, start: Math.max(1, Math.min(loop.end, loop.start + bars)) };
}
/** The part of a take (0 to 1) that a loop covers, or null when the take does not hold it. `firstBar`: the bar of the song that the take begins at. */
export function loopPart(loop, { firstBar = 1, barSeconds, duration }) {
  if (!loop || !(duration > 0) || !(barSeconds > 0)) return null;
  const from = ((loop.start - firstBar) * barSeconds) / duration, to = ((loop.end + 1 - firstBar) * barSeconds) / duration;
  return from < 0 || from >= 1 ? null : [from, Math.min(1, to)];
}
