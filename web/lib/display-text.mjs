// Small texts that both Studios show the same way: a file size, a time, a number on a knob. Pure, no DOM.
// The twins are in src/Ample.Serendipity (TxOverview.Size, FilePreviewWindow.Clock, OutlinePanel.Matches); spec-tests/twins/display-text.json holds them together.

// at most `decimals` decimals, without trailing zeros
const short = (value, decimals) => String(Number(value.toFixed(decimals)));

/** A size in bytes, readable: 512 B, 1.5 KB, 12 MB, 1.25 GB (1 KB is 1,024 bytes). */
export function fileSize(bytes) {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 ** 2) return `${short(bytes / 1024, 1)} KB`;
  return bytes < 1024 ** 3 ? `${short(bytes / 1024 ** 2, 1)} MB` : `${short(bytes / 1024 ** 3, 2)} GB`;
}

/** A time as m:ss.s. */
export function clockText(seconds) {
  const tenths = Math.round(Math.max(0, seconds) * 10), minutes = Math.floor(tenths / 600);
  return `${minutes}:${((tenths - minutes * 600) / 10).toFixed(1).padStart(4, '0')}`;
}

/** Whether a row of the Blocks list has the searched text in its name, title, type or class. */
export const matchesRow = (row, query) =>
  [row.name, row.title, row.type, row.class].join(' ').toLowerCase().includes(String(query ?? '').trim().toLowerCase());
