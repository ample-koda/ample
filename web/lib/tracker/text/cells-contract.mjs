// The twin of src/Ample.Tracker/Contract/CellCodec.cs: the same names, the same order of work, the same bits.

// Cells off a pattern, row by row, and the columns that were taken along (n, i, v, e, p).
export function trackerCellBlock(rows, channels, fields, cells) {
  return { rows, channels, fields, cells };
}
