// Metadata blobs of a song (`blob "sha256:<hex>" { ... }`, the state of a plugin as base64url lines): where their content is, so the editor can
// hide it. View only; the text is never changed. The same rule as src/Ample.Serendipity/CodeEditor.cs BlobFold.
const HEADER = /^\s*blob\s+"sha256:[0-9a-f]{64}"\s*\{\s*$/;

/**
 * @param {string} text The song text.
 * @returns {{ id: string, from: number, to: number, bytes: number, line: number }[]} One entry per blob that has content: the range of the
 * content lines (from the start of the first to the end of the last), the size the text stands for and the 0-based line of the header.
 */
export function blobFolds(text) {
  const folds = [];
  const lines = String(text).split('\n');
  let offset = 0;
  const starts = lines.map((l) => { const at = offset; offset += l.length + 1; return at; });
  for (let i = 0; i < lines.length; i++) {
    if (!HEADER.test(lines[i])) continue;
    let end = i + 1, chars = 0;
    while (end < lines.length && lines[end].trim() !== '}') { chars += lines[end].trim().length; end++; }
    if (end >= lines.length || end === i + 1) continue;   // not closed, or empty: nothing to hide
    const last = end - 1;
    const id = /sha256:([0-9a-f]{64})/.exec(lines[i])[1];
    folds.push({ id, from: starts[i + 1], to: starts[last] + lines[last].replace(/\r$/, '').length, bytes: Math.floor((chars * 3) / 4), line: i });
    i = end;
  }
  return folds;
}

/**
 * @param {number} bytes The size.
 * @returns {string} The text of the closed fold.
 */
export function blobFoldText(bytes) {
  const size = bytes >= 1024 ? (bytes / 1024).toFixed(1) + ' KB' : bytes + ' bytes';
  return `metadata blob: content hidden, ${size}`;
}
