// The text of a song in which a drums block plays one hit, for a kit that only the server can make (M25, LK3): the page asks the server to build that block from
// this text once, and plays the hit under a pad. Nothing of the song itself changes. Pure.

import { songOverLines } from './one-line-block.mjs';

// where the hits fall, not how they sound; `from` brings patterns and rhythm in as well
const RHYTHM = new Set(['pattern', 'patterns', 'song', 'steps', 'swing', 'humanize', 'nudge', 'bars', 'from']);
const plain = (line) => line.replace(/"(?:[^"\\]|\\.)*"/g, '""').replace(/#.*$/, '');   // no brace in a quoted text or a comment counts
const depthOf = (line) => { const text = plain(line); return (text.match(/\{/g)?.length ?? 0) - (text.match(/\}/g)?.length ?? 0); };
const opensQuote = (line) => (line.replace(/\\./g, '').match(/"/g)?.length ?? 0) % 2 === 1;

/**
 * The song with the drums block `name` playing `lane` on the first step of two bars, and nothing else in that block's pattern. Its kit, map, voices, choke and level stay.
 * Null when the block is not found or does not stand on lines of its own.
 */
export function drumHitText(text, name, lane, steps = 16) {
  const lines = songOverLines(text).split(/\r?\n/), escaped = name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const header = new RegExp(`^drums\\s+"?${escaped}"?((?:\\s+pinned\\s*@\\s*[\\d.]+)?)(?:\\s[^{]*)?\\{\\s*(?:#.*)?$`);
  const start = lines.findIndex((line) => header.test(line));
  if (start < 0) return null;
  const pinned = header.exec(lines[start])[1], body = [];
  let depth = 1, end = -1;
  for (let i = start + 1; i < lines.length; i++) {
    const first = depth === 1 ? /^\s*([\w-]+)/.exec(lines[i])?.[1] : undefined, drops = RHYTHM.has(first);
    const from = i, before = depth;
    while (opensQuote(lines.slice(from, i + 1).join('\n')) && i + 1 < lines.length) i++;   // a value over several lines
    const whole = lines.slice(from, i + 1).join('\n');
    depth += depthOf(whole.replace(/\n/g, ' '));
    if (depth <= 0) { end = i; break; }
    if (drops) { while (depth > before && i + 1 < lines.length) { i++; depth += depthOf(lines[i]); } continue; }
    body.push(whole);
  }
  if (end < 0) return null;
  const hit = `  pattern "${lane}:X${'.'.repeat(Math.max(0, steps - 1))}"`;
  return [...lines.slice(0, start), `drums ${/^[\w-]+$/.test(name) ? name : `"${name}"`}${pinned} at 1 for 2 {`, ...body, hit, '}', ...lines.slice(end + 1)].join('\n');
}
