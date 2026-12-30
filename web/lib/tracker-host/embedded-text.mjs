// The body of source { } or sequence { } in a song as a text of its own, and the way back: a change of that text becomes a change of the song, with the indent the song
// has there. The lines are those that the parser reads (Parser.Tracker.cs). The twin of src/Ample.Language/EmbeddedText.cs. A patch is { start, length, replacement }.
import { readOneLine } from '../one-line-block.mjs';

const indentOf = (line) => line.length - line.trimStart().length;
// RawBodies.Closes: a } alone behind the same indent as the opening line, the same characters and not only as many
const leadOf = (line) => line.slice(0, indentOf(line));
const closes = (line, opener) => line.trim() === '}' && leadOf(line) === leadOf(opener);
// RawBodies.IsOutside: text further to the left than the word source; a line that begins with a tab stands inside
const isOutside = (line, indent) => { const own = indentOf(line); return own < line.length && own < indent && !line.slice(0, own).includes('\t'); };

/** The lines of a text with the place where each begins, without their line ends. */
export function songLines(song) {
  const all = [];
  for (let at = 0; at <= song.length;) {
    const found = song.indexOf('\n', at), end = found < 0 ? song.length : found;
    all.push({ at, text: song.slice(at, end > at && song[end - 1] === '\r' ? end - 1 : end) });
    at = end + 1;
  }
  return all;
}

class EmbeddedText {
  constructor(text, lines, firstLine, pad, newLine) {
    Object.assign(this, { text, lines, firstLine, pad, newLine });
    this.starts = [0];
    for (let i = 1; i < lines.length; i++) this.starts.push(this.starts[i - 1] + lines[i - 1].length + 1);
  }

  lineAt(offset) {
    let low = 0, high = this.starts.length;
    while (low < high) { const middle = (low + high) >> 1; if (this.starts[middle] <= offset) low = middle + 1; else high = middle; }
    return Math.max(0, low - 1);
  }

  /** The place in the song of a place in the body. */
  songOffset(offset) {
    const line = this.lineAt(offset);
    return this.lines[line].song + Math.min(offset - this.starts[line], this.lines[line].length);
  }

  /** The changes of the song for sorted changes of the body. */
  toSong(patches) {
    const { lines, pad, newLine } = this;
    return patches.map((p) => {
      const behind = p.start + p.length, start = this.songOffset(p.start), first = this.lineAt(p.start), last = this.lineAt(behind);
      const pieces = p.replacement.split('\n').map((s) => (s.endsWith('\r') ? s.slice(0, -1) : s));
      // a line that begins here needs the indent that it does not have yet; an empty one stays empty
      const begins = p.start === this.starts[first] && lines[first].strip < pad.length;
      let text = '';
      pieces.forEach((piece, i) => {
        if (i > 0) text += newLine;
        if (i === pieces.length - 1 && i > 0 && piece === '') text += ' '.repeat(lines[last].strip);      // what comes behind keeps its own indent
        else if (piece !== '' && (i > 0 || begins)) text += i > 0 ? pad : pad.slice(lines[first].strip);
        text += piece;
      });
      return { start, length: this.songOffset(behind) - start, replacement: text };
    });
  }
}

/** Finds the body of a block (headerLine from 0) by the word before its brace; null when the block has none. */
export function findEmbedded(song, headerLine, name) {
  const all = songLines(song);
  if (headerLine < 0 || headerLine >= all.length) return null;
  if (readOneLine(all[headerLine].text)) return null;   // a block on one line holds no text of its own
  const outer = indentOf(all[headerLine].text);
  let open = -1;
  for (let i = headerLine + 1; i < all.length && open < 0; i++) {
    const trimmed = all[i].text.trim();
    if (trimmed === '}' && indentOf(all[i].text) === outer) return null;
    if (trimmed.startsWith(name) && trimmed.slice(name.length).trimStart().startsWith('{')) open = i;
  }
  if (open < 0) return null;
  const indent = indentOf(all[open].text), lines = [];
  let end = all.length, text = '';
  for (let i = open + 1; i < all.length; i++) {
    if (closes(all[i].text, all[open].text) || (name === 'source' && isOutside(all[i].text, indent))) { end = i; break; }
  }
  for (let i = open + 1; i < end; i++) {
    const line = all[i].text, strip = Math.min(indent + 2, indentOf(line));
    lines.push({ song: all[i].at + strip, length: line.length - strip, strip });
    text += `${line.slice(strip)}\n`;
  }
  // the place behind the last line, where new lines are put
  lines.push({ song: end < all.length ? all[end].at : song.length, length: 0, strip: 0 });
  return new EmbeddedText(text, lines, open + 1, ' '.repeat(indent + 2), song.includes('\r\n') ? '\r\n' : '\n');
}
