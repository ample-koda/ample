import * as model from '../../../app/lyrics-model.js';

const row = (r) => ({ bar: r.tag ? undefined : r.bar, text: r.text, tag: !!r.tag });

export default {
  tags: () => model.TAGS,
  parse: ({ text }) => { const { rows, bad } = model.parseLyrics(text); return { rows: rows.map(row), bad }; },
  format: ({ rows }) => model.lyricsText(rows),
  isSorted: ({ rows }) => model.isSorted(rows),
  sortByTime: ({ rows }) => model.sortByTime(rows).map(row),
  checks: ({ rows, start, end, tempo, beatsPerBar, first5s }) => model
    .lyricChecks(rows, { parts: [{ at: start, length: end - start }], params: { first5s: first5s ? 'check' : '' } }, tempo, beatsPerBar)
    .map(({ i, sev, msg }) => ({ row: i, severity: sev, message: msg })),
  currentRow: ({ rows, bar }) => model.currentRowIndex(rows, bar),
  nextBar: ({ rows, start }) => model.nextBar(rows, start),
  import: ({ text, tempo, beatsPerBar }) => model.importLyrics(text, tempo, beatsPerBar).map(row),
  export: ({ rows, tempo, beatsPerBar }) => model.exportLrc(rows, tempo, beatsPerBar),
  lrcTime: ({ seconds }) => model.lrcTime(seconds),
};
