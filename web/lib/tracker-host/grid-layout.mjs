// Where the cells of a pattern lie: a gutter with the row numbers, then every channel as " C-4 05 v40 G04 " in a font whose characters are all as wide.
// The twin of src/Ample.Serendipity/Tracker/TrackerGridLayout.cs.
const clamp = (n, low, high) => Math.min(high, Math.max(low, n));

/** The layout for a font (9 to 24) whose characters are charWidth wide. */
export function gridLayout({ fontSize, charWidth, rows, channels, wideInstruments = false }) {
  const rowHeight = Math.ceil(clamp(fontSize, 9, 24) * 1.4);
  const instrumentDigits = wideInstruments ? 3 : 2;
  const gutterChars = (rows > 1000 ? 4 : rows > 100 ? 3 : 2) + 2, channelChars = 15 + instrumentDigits;
  const starts = [1, 5, 6 + instrumentDigits, 10 + instrumentDigits, 11 + instrumentDigits];
  const lengths = [3, instrumentDigits, 3, 1, 2];
  const gutter = gutterChars * charWidth;
  return Object.freeze({
    charWidth, rowHeight, rows, channels, instrumentDigits, gutterChars, channelChars, starts, lengths, gutter,
    channelWidth: channelChars * charWidth, width: gutter + channels * (channelChars * charWidth), height: rows * rowHeight,
    /** The box of a column of a cell, with row 0 at the top and nothing scrolled away. */
    boxOf: ({ row, channel, column }) => ({
      x: gutter + ((channel - 1) * channelChars + starts[column]) * charWidth, y: row * rowHeight, width: lengths[column] * charWidth, height: rowHeight,
    }),
    /** The cell under a point. A space belongs to the column before it, the first space of a channel to its note; a point outside goes to the nearest cell. */
    placeAt(x, y) {
      const row = clamp(Math.floor(y / rowHeight), 0, rows - 1);
      const chars = Math.max(0, (x - gutter) / charWidth);
      const channel = Math.min(channels - 1, Math.floor(chars / channelChars));
      const inside = chars - channel * channelChars;
      let column = 0;
      for (let next = 1; next < 5; next++) if (inside >= starts[next]) column = next;
      return { row, channel: channel + 1, column };
    },
  });
}

/** The first row to show so that a row is in the middle, or at the edge of the pattern. */
export const centered = (row, shown, rows) => clamp(row - Math.floor(shown / 2), 0, Math.max(0, rows - shown));

/** The first row (or channel) to show so that one is in view, moving no further than needed. */
export function inView(first, at, shown, count) {
  const next = at < first ? at : at >= first + shown ? at - shown + 1 : first;
  return clamp(next, 0, Math.max(0, count - shown));
}
