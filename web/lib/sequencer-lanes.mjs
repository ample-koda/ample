// The lanes of a sequencer block, read from its text for the Playlist: which channels sit on which lane (\`lanes lane1=kick lane2=hat+open ...\`), which channels each
// pattern plays, and where the playlist of the block puts its clips (\`clip pulse track=1 at=1 for=32\`) and sections. Pure, tested without a DOM. @ample:sequencer-lanes

import { asLines } from './one-line-block.mjs';
import { braceBalance } from './sections.mjs';

/** The text of the block that starts at line `start` (0-based): up to its matching closing brace. */
export function blockLines(text, start) {
  const { lines } = asLines(String(text || '').split('\n'), start);   // a block on one line: the same lines as over several
  let depth = 0, seen = false;
  const out = [];
  for (let i = start; i < lines.length; i++) {
    out.push(lines[i]);
    depth += braceBalance(lines[i]);   // a brace in a text or a comment is none
    seen ||= depth > 0;
    if (seen && depth <= 0) break;
  }
  return out;
}

/** { lanes: [{ id, channels }], patterns: { name: { bars, channels } }, clips: [{ pattern, track, at, length, index }], sections: [{ name, at, length }] } from the lines of a block. */
export function parseSequencer(lines) {
  const lanes = [], patterns = {}, clips = [], sections = [];
  let current = null, inPlaylist = false;
  for (const raw of lines) {
    const line = raw.trim();
    if (!line || line.startsWith('#')) continue;
    const words = line.split(/\s+/);
    if (words[0] === 'lanes') {
      for (const w of words.slice(1)) { const [id, list] = w.split('='); if (id && list) lanes.push({ id, channels: list.split('+').filter(Boolean) }); }
      continue;
    }
    if (words[0] === 'pattern' && words[1]) {
      inPlaylist = false;
      const bars = Number((words.find((w) => w.startsWith('bars=')) || 'bars=1').slice(5)) || 1;
      current = patterns[words[1]] = { bars, channels: [] };
      continue;
    }
    if (words[0] === 'playlist') { inPlaylist = true; current = null; continue; }
    if (inPlaylist) {
      const field = (key) => Number((words.find((w) => w.startsWith(`${key}=`)) || '').slice(key.length + 1));
      if (words[0] === 'clip' && words[1]) clips.push({ pattern: words[1], track: field('track'), at: field('at'), length: field('for'), index: clips.length });
      else if (words[0] === 'section' && words[1]) sections.push({ name: words[1], at: field('at'), length: field('for') });
      continue;
    }
    if (current && words.length > 1 && !['sequence', 'sequencer', 'channel'].includes(words[0])) current.channels.push(words[0]);
  }
  return { lanes, patterns, clips, sections };
}

/**
 * The clips of each lane in the bars of the song: a playlist clip lies on a lane when its pattern plays a channel of that lane.
 * `blockAt` is the first bar of the sequencer block in the song; the playlist counts from 1 inside the block.
 */
export function laneClips(parsed, blockAt = 1) {
  return parsed.lanes.map((lane) => ({
    id: lane.id,
    channels: lane.channels,
    clips: parsed.clips
      .filter((c) => parsed.patterns[c.pattern]?.channels.some((ch) => lane.channels.includes(ch)))
      .map((c) => ({ pattern: c.pattern, at: blockAt + c.at - 1, length: c.length, index: c.index, track: c.track })),
  })).filter((lane) => lane.clips.length);
}
