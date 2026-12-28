// Reads what the canvas keeps of the owner's own arrangement besides the blocks: the groups, the size of blocks and the pinned blocks. It stands in the song file as a
// `view { ... }` block at the end (the language checks it, the song does not depend on it), so it goes along with the song (backup, history, git, another computer).
// Songs from before kept the same in comment lines (`# view group {json}`, `# view size <block> <scale>`, `# view pin <block>`): those are still read, and the next
// edit writes the block instead. The block also holds what the Playlist remembers: `section "Drop" at 33 for 32`, `line kick "Kick stack"` (a name for the line of a
// block) and `order kick snare` (the order of the lines), the free
// tracks (`track 2 "Ideas"`, `on 2 bass 5`), the colours of drum voices (`color beat kick lightcoral`) and the named bars (`marker "Drop" at 33`).
// Pure, tested without a DOM. This file only reads: every change of the block is a song edit, made by
// src/Ample.Language/SongEdits/ViewEdits.cs (docs/song-edits.md) and asked for with `viewEdits` of web/app/store.js. @ample:view-lines

const GROUP = '# view group ';
const SIZE = '# view size ';
const PIN = '# view pin ';
const WORDS = /"(?:[^"\\]|\\.)*"|\S+/g;
const KEY = /^[A-Za-z][A-Za-z0-9_-]*$/;

const words = (row) => row.match(WORDS) ?? [];
const unword = (w) => (w.startsWith('"') ? JSON.parse(w) : w);
const LAST_TRACK = 500;
const trackNumber = (w) => (/^\d+$/.test(w ?? '') && Number(w) >= 1 && Number(w) <= LAST_TRACK ? Number(w) : null);
const barOf = (w) => (/^(\d+\.?\d*|\.\d+)$/.test(w) && Number(w) >= 1 && Number(w) <= 100000 ? Number(w) : null);
const markerBar = (w) => (/^\d{1,5}$/.test(w) && Number(w) >= 1 ? Number(w) : null);
const restAfter = (row, n) => { let rest = row.trim(); for (let i = 0; i < n; i++) rest = rest.slice(words(rest)[0].length).trim(); return rest; };

/** Reads the view of a song text (the block, and the older comment lines): { found, groups, sizes, pins, sections, lineNames, order, unread, and
 * colors, tracks, places and markers when there are any }. `unread` holds the lines of the block that are not understood, to be kept. */
export function parseView(text) {
  const groups = {}, sizes = {}, pins = [], sections = [], lineNames = {}, unread = [], colors = {}, tracks = {}, places = [], markers = [];
  let order = [];
  let found = false, inView = false, group = null;
  for (const line of String(text || '').split('\n')) {
    const row = line.replace(/\r$/, '').trim();
    if (!inView && row === 'view {') { inView = true; continue; }
    if (inView) {
      try {
        if (row === '}') {
          if (group) { if (typeof group.id === 'string') { groups[group.id] = group; found = true; } group = null; } else { inView = false; found = true; }
        } else if (!row) {
          // blank
        } else if (row.startsWith('#')) {
          if (!group) unread.push(row);
        } else if (group) {
          const [key, value] = words(row);
          const rest = restAfter(row, 1);
          if (key === 'member') group.members.push(unword(value));
          else if (key === 'label') { const label = words(rest); (group.labels ??= {})[unword(label[0])] = JSON.parse(restAfter(rest, 1)); }
          else if (KEY.test(key)) group[key] = JSON.parse(rest);
        } else {
          const w = words(row);
          if (w[0] === 'group' && w[2] === '{') group = { id: unword(w[1]), members: [] };
          else if (w[0] === 'pin' && w[1]) { pins.push(unword(w[1])); found = true; }
          else if (w[0] === 'size' && w.length === 3) { const scale = Number(w[2]); if (Number.isFinite(scale) && scale > 0) { sizes[unword(w[1])] = scale; found = true; } }
          else if (w[0] === 'section' && w.length === 6 && w[2] === 'at' && w[4] === 'for' && Number.isInteger(Number(w[3])) && Number.isInteger(Number(w[5]))) { sections.push({ name: unword(w[1]), at: Number(w[3]), length: Number(w[5]) }); found = true; }
          else if (w[0] === 'marker' && w.length === 4 && w[2] === 'at' && markerBar(w[3])) { markers.push({ name: unword(w[1]), at: markerBar(w[3]) }); found = true; }
          else if (w[0] === 'line' && w.length === 3) { lineNames[unword(w[1])] = unword(w[2]); found = true; }
          else if (w[0] === 'order' && w.length >= 2) { order = w.slice(1).map(unword); found = true; }
          else if (w[0] === 'color' && w.length === 4) { const [block, voice, colour] = w.slice(1).map(unword); (colors[block] ??= {})[voice] = colour; found = true; }
          else if (w[0] === 'track' && w.length === 3 && trackNumber(w[1])) { tracks[trackNumber(w[1])] = unword(w[2]); found = true; }
          else if (w[0] === 'on' && trackNumber(w[1]) && (w.length === 3 || (w.length === 4 && barOf(w[3])))) {
            places.push({ track: trackNumber(w[1]), block: unword(w[2]), ...(w.length === 4 && { at: barOf(w[3]) }) }); found = true;
          } else unread.push(row);
        }
      } catch { /* a line that was edited by hand */ }
    } else if (row.startsWith(GROUP)) {
      try { const g = JSON.parse(row.slice(GROUP.length)); if (g && typeof g.id === 'string' && Array.isArray(g.members)) { groups[g.id] = g; found = true; } } catch { /* a line that was edited by hand */ }
    } else if (row.startsWith(PIN)) {
      const name = row.slice(PIN.length).trim();
      if (name) { pins.push(name); found = true; }
    } else if (row.startsWith(SIZE)) {
      const rest = row.slice(SIZE.length), cut = rest.lastIndexOf(' ');
      const scale = Number(rest.slice(cut + 1));
      if (cut > 0 && Number.isFinite(scale) && scale > 0) { sizes[rest.slice(0, cut)] = scale; found = true; }
    }
  }
  const some = (key, value) => (Object.keys(value).length ? { [key]: value } : {});
  return { found, groups, sizes, pins, sections, lineNames, order, unread, ...some('colors', colors), ...some('tracks', tracks), ...some('places', places), ...some('markers', markers) };
}

/** The free track a clip lies on: its own line first, else that of its block; null when the song does not say. Twin of ViewTracks.TrackOf. */
export const trackOf = (places, block, at) => (places?.findLast((p) => p.block === block && p.at !== undefined && Math.abs(p.at - at) < 1e-6)
  ?? places?.findLast((p) => p.block === block && p.at === undefined))?.track ?? null;

/** The song text without its view: the block and the older comment lines. */
function withoutView(text) {
  const kept = [];
  let depth = 0;
  for (const line of String(text || '').split('\n')) {
    const row = line.trim();
    if (depth > 0) { depth += row.startsWith('#') ? 0 : row.endsWith('{') ? 1 : row === '}' ? -1 : 0; continue; }
    if (row === 'view {') { depth = 1; continue; }
    if (!row.startsWith('# view ') && !row.startsWith('# view:')) kept.push(line);
  }
  return kept;
}

/** The song text without its view: two texts that are equal here differ only in what the editors remember, never in what the song sounds like. */
export const withoutViewText = (text) => withoutView(text).join('\n').trimEnd();

/** The size of a llama (0.5 to 1.25 in steps of 0.05, 1 is as big as it is by itself): `size "llama:<block>" <scale>` in the view. */
export const snapLlama = (scale) => (Number.isFinite(scale) ? Math.min(1.25, Math.max(0.5, Math.round(scale * 20) / 20)) : 1);
