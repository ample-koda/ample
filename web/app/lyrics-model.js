// Lyrics file format and checks. Pure, no DOM. @ample:lyrics-editor
//
// One line per row. A timed line is "[bar 9] words". A section tag is a line of its own, "[Verse]", with no bar: it is not sung, it tells ACE
// what comes next, and in the editor it is a heading row that sits before the timed line(s) it introduces.

import { barBeats } from '../lib/meter.mjs';
const TAG = /^\s*\[([^\]]+)\]\s*$/;

export const isTag = (r) => !!r.tag;

/** The tags offered in the editor. */
export const TAGS = ['[Intro]', '[Verse]', '[Pre-Chorus]', '[Chorus]', '[Bridge]', '[Instrumental]', '[Outro]'];

export function parseLyrics(text) {
  const rows = [], bad = [];
  text.replaceAll('\r', '').split('\n').forEach((l, i) => {
    if (!l.trim()) return;
    const m = /^\[bar\s+(\d+\.?\d*|\.\d+)\]\s*(.*)$/.exec(l);
    if (m) rows.push({ bar: Number(m[1]), text: m[2] });
    else if (TAG.test(l) && !/^\s*\[bar\b/i.test(l)) rows.push({ tag: true, text: `[${TAG.exec(l)[1].trim()}]` });
    else bad.push(i + 1);
  });
  return { rows, bad };
}

export const lyricsText = (rows) => `${rows.map((r) => (r.tag ? r.text : `[bar ${r.bar}] ${r.text}`)).join('\n')}\n`;

/** The timed rows only, each with its index in the full list. */
export const timedRows = (rows) => rows.map((r, i) => ({ r, i })).filter((x) => !x.r.tag);

/** True when the timed rows are in time order (tags do not count). */
export const isSorted = (rows) => timedRows(rows).every((x, k, a) => !k || x.r.bar >= a[k - 1].r.bar);

/** Sorts the timed rows by bar; a tag stays in front of the timed line that follows it (a tag at the end stays at the end). */
export function sortByTime(rows) {
  const groups = [];
  let pending = [];
  rows.forEach((r) => {
    if (r.tag) pending.push(r);
    else { groups.push({ bar: r.bar, items: [...pending, r] }); pending = []; }
  });
  groups.sort((a, b) => a.bar - b.bar);
  return [...groups.flatMap((g) => g.items), ...pending];
}

/** A bar as a message says it: at most two decimals. */
const barText = (bar) => String(Math.round(bar * 100) / 100);

/** time: the tempo of the song, or a function that gives the seconds of a bar (a song with later tempos). */
export function lyricChecks(rows, node, time, beatsPerBar = barBeats()) {
  const out = [];
  const seg = node && node.parts && node.parts[0];
  const start = seg ? seg.at : 1;
  const end = seg ? seg.at + seg.length : null;
  const first5 = node && node.params && node.params.first5s === 'check';
  const sec = typeof time === 'function' ? time : (b) => ((b - 1) * beatsPerBar * 60) / time;
  const timed = timedRows(rows);
  timed.forEach(({ r, i }, k) => {
    const prev = k ? timed[k - 1].r : null;
    const next = timed[k + 1] ? timed[k + 1].r : null;
    if (!r.text.trim()) out.push({ i, sev: 'warning', msg: `line ${i + 1} has no text` });
    if (prev && r.bar < prev.bar) out.push({ i, sev: 'error', msg: `line ${i + 1} (bar ${barText(r.bar)}) comes before the line above it (bar ${barText(prev.bar)})` });
    else if (prev && r.bar === prev.bar) out.push({ i, sev: 'info', msg: `lines ${timed[k - 1].i + 1} and ${i + 1} start on the same bar` });
    if (r.bar < start) out.push({ i, sev: 'warning', msg: `line ${i + 1} starts before the lyrics part (bar ${barText(start)})` });
    if (end != null && r.bar >= end) out.push({ i, sev: 'warning', msg: `line ${i + 1} starts after the lyrics part ends (bar ${barText(end)})` });
    if (r.text.length > 60) out.push({ i, sev: 'info', msg: `line ${i + 1} is long (${r.text.length} characters): hard to sing in one go` });
    const words = r.text.trim().split(/\s+/).filter(Boolean).length;
    if (next && next.bar > r.bar) {
      const dt = sec(next.bar) - sec(r.bar);
      if (words / dt > 4) out.push({ i, sev: 'warning', msg: `line ${i + 1}: ${words} words in ${dt.toFixed(1)} s is more than 4 words per second` });
    }
  });
  rows.forEach((r, i) => { if (r.tag && !r.text.replace(/[[\]\s]/g, '')) out.push({ i, sev: 'warning', msg: `line ${i + 1} is an empty tag` }); });
  if (first5 && timed.length) {
    const s = sec(timed[0].r.bar) - sec(start);
    out.push(s > 5 ? { i: timed[0].i, sev: 'warning', msg: `first5s check: the first line starts ${s.toFixed(1)} s into the part (limit 5 s)` } : { i: timed[0].i, sev: 'info', msg: `first5s check passed (${s.toFixed(1)} s)` });
  }
  if (!timed.length) out.push({ i: -1, sev: 'warning', msg: 'there are no lyric lines yet' });
  return out;
}

/** Index (in the full row list) of the timed line that is being sung at `bar`: the last one that starts at or before it; -1 before the first. */
export function currentRowIndex(rows, bar) {
  let found = -1;
  rows.forEach((r, i) => { if (!r.tag && r.bar <= bar && (found < 0 || r.bar >= rows[found].bar)) found = i; });
  return found;
}

/** A time in seconds as an .lrc time stamp, mm:ss.xx. rounded to hundredths first, then split: a rest of 59.995 s or more wrote [00:60.00] instead of [01:00.00] (bug 15) */
export const lrcTime = (s) => { const cs = Math.max(0, Math.round(s * 100)); const m = Math.floor(cs / 6000); const x = (cs % 6000) / 100; return `${String(m).padStart(2, '0')}:${x.toFixed(2).padStart(5, '0')}`; };

/** The bar a new line at the end gets: two bars after the last timed line, or the start of the block's placement. */
export const nextBar = (rows, partStart) => { const last = timedRows(rows).at(-1); return last ? last.r.bar + 2 : partStart; };

/** Text without markup, also a tag that only appears after another is removed ("<<b>b>"). */
function stripTags(text) { let before; do { before = text; text = text.replace(/<[^>]*>/g, ''); } while (text !== before); return text; }

const LRC = /^\s*\[(\d{1,4}):(\d{1,2}(?:\.\d+)?)\]\s*(.*)$/, SRT = /^\s*(\d{1,4}):(\d{1,2}):(\d{1,2})[,.](\d{1,6})\s*-->/;

/** Reads pasted .lrc lines ([mm:ss.xx] words) or .srt blocks as rows; the times become bars (two decimals).
 * time: the tempo of the song, or a function that gives the bar of a second (a song with later tempos). */
export function importLyrics(text, time, beatsPerBar) {
  const lines = String(text ?? '').replace(/\r/g, '').split('\n'), rows = [];
  const bars = typeof time === 'function' ? time : (seconds) => seconds * time / (beatsPerBar * 60) + 1;
  const bar = (seconds) => Math.round(bars(seconds) * 100) / 100;
  lines.forEach((line, i) => {
    const lrc = LRC.exec(line), srt = lrc ? null : SRT.exec(line);
    if (lrc) rows.push({ bar: bar(Number(lrc[1]) * 60 + Number(lrc[2])), text: stripTags(lrc[3]).trim() });
    if (!srt) return;
    const words = [];
    for (let k = i + 1; k < lines.length && lines[k].trim(); k++) words.push(lines[k].trim());
    rows.push({ bar: bar(Number(srt[1]) * 3600 + Number(srt[2]) * 60 + Number(srt[3]) + Number(`0.${srt[4]}`)), text: words.join(' ') });
  });
  return rows;
}

/** The timed rows as .lrc text (seconds from the start of the song); time: the tempo of the song, or a function that gives the seconds of a bar. */
export const exportLrc = (rows, time, beatsPerBar) => {
  const seconds = typeof time === 'function' ? time : (bar) => ((bar - 1) * beatsPerBar * 60) / time;
  return `${timedRows(rows).map(({ r }) => `[${lrcTime(seconds(r.bar))}] ${r.text}`).join('\n')}\n`;
};
