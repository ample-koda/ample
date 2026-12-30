// A sequence can be kept in the song itself: a `sequence { ... }` part of the sequencer block that holds the text of a sequence file. This reads it; the
// edits (write it, move a file into the song and out again, change a clip) are the `kept.*` edits of docs/song-edits.md. Pure, tested without a DOM. @ample:embedded-seq

import { readOneLine } from './one-line-block.mjs';

const indentOf = (line) => line.length - line.trimStart().length;

/** Where the sequence { } part of the block that starts on `headerLine` (0-based) is, and where the block ends: { open, close, blockEnd, indent } (lines, 0-based; open and close are -1 when there is none). */
export function sequencePart(text, headerLine) {
  const lines = String(text).split('\n').map((l) => l.replace(/\r$/, ''));
  const blockIndent = indentOf(lines[headerLine] ?? '');
  if (readOneLine(lines[headerLine])) return { open: -1, close: -1, blockEnd: headerLine, indent: blockIndent + 2, lines };
  let blockEnd = lines.length - 1, open = -1, close = -1;
  for (let i = headerLine + 1; i < lines.length; i++) {
    const trimmed = lines[i].trim();
    if (trimmed === '}' && indentOf(lines[i]) === blockIndent) { blockEnd = i; break; }
    if (open < 0 && trimmed === 'sequence {') {
      open = i;
      const own = indentOf(lines[i]);
      for (let k = i + 1; k < lines.length; k++) if (lines[k].trim() === '}' && indentOf(lines[k]) === own) { close = k; break; }
      if (close < 0) close = lines.length - 1;
      i = close;
    }
  }
  return { open, close, blockEnd, indent: blockIndent + 2, lines };
}

/** The text of the sequence kept in the block, without the indent it has in the song; null when the block keeps none. */
export function readEmbedded(text, headerLine) {
  const part = sequencePart(text, headerLine);
  if (part.open < 0) return null;
  const strip = indentOf(part.lines[part.open]) + 2;   // the body is taken as the song text has it, less the indent of the part
  return part.lines.slice(part.open + 1, part.close).map((line) => line.slice(Math.min(strip, indentOf(line)))).join('\n');
}
