// The tracker blocks of a song text, as Remix needs them: their name, their settings and where the value of a setting stands. The Studio has the song from its parser; this page
// only has the text. Pure text work. @ample:lite-tracker-blocks
import { findEmbedded, songLines } from '../lib/tracker-host/embedded-text.mjs';
import { spreadSong } from '../lib/one-line-block.mjs';
import { escapesFrom4 } from '../lib/quotes.mjs';

const HEADER = /^(\s*)tracker\s+("[^"]*"|[\w-]+)(?:\s+(.*?))?\s*\{\s*(?:#.*)?$/;

/** The value of a line without the comment behind it; a # between quotes belongs to the value. */
function valueOf(text) {
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    if (escapesFrom4(text, i, quoted)) { i++; continue; }
    if (text[i] === '"') quoted = !quoted;
    else if (text[i] === '#' && !quoted && (i === 0 || /\s/.test(text[i - 1]))) return text.slice(0, i).trimEnd();
  }
  return text.trimEnd();
}
const plain = (value) => value.replace(/^"(.*)"$/s, '$1');

// the placements of a header, at 1 for 4, 9 for 4 as verse, with the names that the player reads (trackerPlaces); what a name in quotes says is no placement
const placementsOf = (words) => [...words.replace(/"(?:[^"\\]|\\.)*"/g, '""').matchAll(/(?:\bat|,)\s*(\d+)\s+for\s+(\d+)/g)].map((m) => ({ at: Number(m[1]), length: Number(m[2]) }));

/** [{ name, line, source, params, lines: { name: { from, to } }, sections: [{ kind, label, params }], parts: [{ at, length }] }]; line counts from 0. */
export function findTrackers(song) {
  const spread = spreadSong(song);
  if (spread) {   // a tracker block on one line: read as the block over several lines, each value at its place in the text
    return findTrackers(spread.text).map((b) => ({
      ...b, line: spread.line(b.line), lines: Object.fromEntries(Object.entries(b.lines).map(([k, v]) => [k, { from: spread.offset(v.from), to: spread.offset(v.to) }])),
    }));
  }
  const all = songLines(song), found = [];
  for (let i = 0; i < all.length; i++) {
    const header = HEADER.exec(all[i].text);
    if (!header) continue;
    const block = {
      name: plain(header[2]), line: i, source: findEmbedded(song, i, 'source') !== null, params: {}, lines: {}, sections: [],
      parts: placementsOf(header[3] ?? ''),
    };
    let depth = 1, section = null, j = i + 1;
    for (; j < all.length && depth > 0; j++) {
      const text = all[j].text, trimmed = text.trim();
      if (trimmed === '' || trimmed.startsWith('#')) continue;
      if (trimmed.startsWith('}')) { depth--; section = null; continue; }
      const opens = /^([\w-]+)(?:\s+(\S+))?\s*\{\s*$/.exec(trimmed);
      if (opens) {
        depth++;
        if (depth === 2 && opens[1] !== 'source') { section = { kind: opens[1], label: opens[2] ?? '', params: {} }; block.sections.push(section); }
        continue;
      }
      const setting = /^([\w-]+)(\s+)(.*)$/.exec(trimmed);
      if (!setting || (depth === 2 && !section) || depth > 2) continue;
      const value = valueOf(setting[3]), from = all[j].at + text.indexOf(trimmed) + setting[1].length + setting[2].length;
      if (section) section.params[setting[1]] = plain(value);
      else { block.params[setting[1]] = plain(value); block.lines[setting[1]] = { from, to: from + value.length }; }
    }
    found.push(block);
    i = j - 1;
  }
  return found;
}
