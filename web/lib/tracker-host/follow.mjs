// Where the song is: from the frame that is heard to the row that plays. rows is the time line of a plan: { frame, order, pattern, row, speed, tempoTenThousandths }, sorted.
// The twin of src/Ample.Serendipity/Tracker/TrackerFollow.cs.

/** The row that is heard at a frame; -1 before the first one. */
export function rowIndexAt(rows, frame) {
  let low = 0, high = rows.length;
  while (low < high) {
    const middle = (low + high) >> 1;
    if (rows[middle].frame <= frame) low = middle + 1;
    else high = middle;
  }
  return low - 1;
}

/** How many frames a row lasts; the last one as its speed and tempo say. */
export function rowLength(rows, index, rate) {
  if (index + 1 < rows.length) return rows[index + 1].frame - rows[index].frame;
  const row = rows[index];
  return row.tempoTenThousandths <= 0 ? 0 : Math.floor(rate * 25000 / row.tempoTenThousandths) * row.speed;
}

/** The ticks that have gone by since the row began: 0 to one less than the speed. */
export function ticksLate(rows, index, frame, rate) {
  const length = rowLength(rows, index, rate), speed = Math.max(1, rows[index].speed);
  return length <= 0 ? 0 : Math.min(speed - 1, Math.max(0, Math.trunc((frame - rows[index].frame) * speed / length)));
}

/** The first time that a place of the order list is heard; -1 when the song never comes there. */
export const frameOfRow = (rows, order, row) => rows.find((r) => r.order === order && r.row === row)?.frame ?? -1;

/** When a cell of a pattern is heard next, after the row that plays; -1 when not any more. */
export function nextFrameOf(rows, frame, pattern, row) {
  for (let i = Math.max(0, rowIndexAt(rows, frame) + 1); i < rows.length; i++) if (rows[i].pattern === pattern && rows[i].row === row) return rows[i].frame;
  return -1;
}
