// `offset -2bars` on a midi-clip: the clip begins two bars later in its notes; the bars before are hidden and stay in the text. The twin of ClipWindow (src/Ample.Language).
// The server gives most notes with the window on them (/api/midi/clip-notes); this is for what the browser counts itself. spec-tests/clip-placements/window.json holds both to it.
// Pure: no DOM. @ample:clip-window

/** The parameter. */
export const WINDOW = 'offset';
const MOST = 100_000;

/** ClipWindow.Read: the bars a value hides, or null when it is not zero or a negative number of whole bars. */
export function readWindow(value) {
  const plain = String(value ?? '').trim().replace(/^"+|"+$/g, '').trim();
  if (plain === '' || plain === '0') return 0;
  const n = Number(/^(-?\d{1,6})[ \t]*bars?$/.exec(plain)?.[1]);
  return n <= 0 && n >= -MOST ? Math.abs(n) : null;
}

/** ClipWindow.Text: the value that hides a number of bars, always written the same way. */
export const windowText = (hidden) => `-${hidden}bars`;

/** ClipWindow.Hidden: how many bars of its notes a midi-clip hides, from its parameters. The parameters of an import-audio, which has the word too, do not belong here. */
export const hiddenBars = (params) => readWindow(params?.[WINDOW]) ?? 0;

/**
 * ClipWindow.WithoutHeld: the pieces without those behind the edge that go on with a note from before it. read gives { at, end, key, goesOn } of a piece: key says which pieces can be one
 * note, goesOn whether this one can continue another. The pieces before the edge are still there.
 */
export function withoutHeld(pieces, edge, read, slack = 0) {
  const ends = new Map(), gone = new Set();
  for (const { piece, at, end, key, goesOn } of pieces.map((piece) => ({ piece, ...read(piece) })).sort((a, b) => a.at - b.at)) {
    if (at >= edge - slack) {
      if (!goesOn || !(ends.get(key) ?? []).some((e) => Math.abs(e - at) <= slack)) continue;
      gone.add(piece);
    }
    ends.set(key, [...(ends.get(key) ?? []), end]);
  }
  return gone.size ? pieces.filter((piece) => !gone.has(piece)) : pieces;
}

/** Rows { bar, beat, length, pitch, tie, copy } without the bars that are hidden and without the rest of a tied note that begins in one: a tie goes on at the bar line or where a piece ends. */
export function heardRows(rows, hidden) {
  if (!hidden) return rows;
  const gone = new Map(), kept = new Set();
  for (const row of [...rows].sort((a, b) => a.bar - b.bar || a.beat - b.beat)) {
    const key = `${row.tie}:${row.pitch}:${row.copy ?? 0}`, last = row.tie === undefined ? null : gone.get(key);
    const goesOn = last && (row.bar === last.bar ? Math.abs(row.beat - last.beat - last.length) < 1e-3 : row.bar === last.bar + 1 && row.beat === 0);
    if (row.bar > hidden && !goesOn) kept.add(row); else if (row.tie !== undefined) gone.set(key, row);
  }
  return rows.filter((row) => kept.has(row));
}

/** A word of a notes text (bar:beat:length:pitch:velocity;tie=1) as a row for heardRows; null when it is not a note. */
export function rowOfWord(word) {
  const [bar, beat, length, pitch] = word.split(':').map((part) => parseFloat(part)), tie = /;tie=([^;:]+)/.exec(word)?.[1];
  return [bar, beat, length, pitch].every(Number.isFinite) ? { bar, beat, length, pitch, tie, word } : null;
}

/** The words of a notes text (bar:beat:...) that the clip plays, counted from the bar where it begins: for an excerpt of it. */
export const windowWords = (text, params) => {
  const hidden = hiddenBars(params);
  return hidden ? heardRows(text.split(/\s+/).map(rowOfWord).filter(Boolean), hidden).map(({ word }) => word.replace(/^\d+/, (bar) => String(bar - hidden))).join(' ') : text;
};

/**
 * The rows of a notes text (`absolute(parse(...))`, at in ticks) as the clip plays them: those of the hidden bars are gone and the others lie earlier. barTicks: the ticks of a bar, or the
 * bars of the clip (BarTicks).
 */
export function windowRows(rows, params, barTicks) {
  const hidden = hiddenBars(params), edge = typeof barTicks === 'number' ? hidden * barTicks : barTicks.start(hidden + 1);
  if (!edge) return rows;
  return withoutHeld(rows, edge, (n) => ({ at: n.at, end: n.at + n.length, key: `${n.tie}:${n.pitch}`, goesOn: n.tie !== undefined }), 2)
    .filter((n) => n.at >= edge).map((n) => ({ ...n, at: n.at - edge }));
}
