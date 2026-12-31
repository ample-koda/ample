// `offset -2bars` on a midi-clip: the clip begins two bars later in its notes; the bars before are hidden and stay in the text. The twin of ClipWindow (src/Ample.Language).
// The server gives most notes with the window on them (/api/midi/clip-notes); this is for what the browser counts itself. spec-tests/clip-placements/window.json holds both to it.
// Pure: no DOM. @ample:clip-window
import { BarTicks } from './bar-ticks.mjs';
import { barBeats } from './meter.mjs';
import { TIE_TOLERANCE } from './preview-note-sources.mjs';

/** The parameter. */
export const WINDOW = 'offset';
const MOST = 100_000;
const MICRO = 1_000_000;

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

/** Which pieces can be one note, as TiedNotes.Piece reads them: the number, the pitch, the channel (none is the first one) and the round of the loop. */
const voiceOf = ({ tie, pitch, channel = 0, copy = 0 }) => `${tie}:${pitch}:${channel}:${copy}`;
const ppqOf = (params) => (Number(params?.ppq) > 0 ? Number(params.ppq) : MICRO);

/**
 * Rows { bar, beat, length, pitch, tie, channel, copy } without the bars that are hidden and without the rest of a tied note that begins in one: a piece goes on where another one ends.
 * bars: the ticks of the bars of the clip (BarTicks), which can differ in length; ppq: the ticks of a quarter note that the text is written in.
 */
export function heardRows(rows, hidden, { ppq = MICRO, bars = BarTicks.ofBeats(barBeats(), ppq) } = {}) {
  if (!hidden) return rows;
  const unit = ppq === MICRO ? MICRO : 1, at = (row) => bars.start(row.bar) + row.beat * unit;   // a text without ppq counts in beats
  return withoutHeld(rows, bars.start(hidden + 1), (row) => ({ at: at(row), end: at(row) + row.length * unit, key: voiceOf(row), goesOn: row.tie !== undefined }), (TIE_TOLERANCE * ppq) / MICRO)
    .filter((row) => row.bar > hidden);
}

/** A word of a notes text (bar:beat:length:pitch:velocity;tie=1, or the nine fields with the channel and the tie) as a row for heardRows; null when it is not a note. */
export function rowOfWord(word) {
  const fields = word.split(';', 1)[0].split(':'), [bar, beat, length, pitch] = fields.map((part) => parseFloat(part)), tie = /;tie=([^;:]+)/.exec(word)?.[1] ?? fields[8];
  return [bar, beat, length, pitch].every(Number.isFinite) ? { bar, beat, length, pitch, tie, channel: Number(fields[5] ?? 0), word } : null;
}

/** The words of a notes text (bar:beat:...) that the clip plays, counted from the bar where it begins: for an excerpt of it. bars: as in heardRows. */
export const windowWords = (text, params, bars) => {
  const hidden = hiddenBars(params), ppq = ppqOf(params);
  return hidden ? heardRows(text.split(/\s+/).map(rowOfWord).filter(Boolean), hidden, { ppq, bars }).map(({ word }) => word.replace(/^\d+/, (bar) => String(bar - hidden))).join(' ') : text;
};

/**
 * The rows of a notes text (`absolute(parse(...))`, at in ticks) as the clip plays them: those of the hidden bars are gone and the others lie earlier. barTicks: the ticks of a bar, or the
 * bars of the clip (BarTicks).
 */
export function windowRows(rows, params, barTicks) {
  const hidden = hiddenBars(params), edge = typeof barTicks === 'number' ? hidden * barTicks : barTicks.start(hidden + 1);
  if (!edge) return rows;
  return withoutHeld(rows, edge, (n) => ({ at: n.at, end: n.at + n.length, key: voiceOf(n), goesOn: n.tie !== undefined }), (TIE_TOLERANCE * ppqOf(params)) / MICRO)
    .filter((n) => n.at >= edge).map((n) => ({ ...n, at: n.at - edge }));
}
