// The twin of src/Ample.Tracker/Editing/Statements.cs: the same names, the same order of work, the same bits.
import { lexerQuoted } from '../text/lexer.mjs';
import { songWriterBars, songWriterBlock, songWriterChannel, songWriterChunk, songWriterMacros, songWriterOrigin, songWriterPeriods, songWriterPlugin, songWriterProfile, songWriterSequence, songWriterSong, songWriterTuning } from '../text/song-writer.mjs';
import { soundWriterInstrument, soundWriterIsNothing, soundWriterPattern, soundWriterSample } from '../text/sound-writer.mjs';
import { TextWords } from '../text/text-words.mjs';

// A word of the song and its value.
export class SongPair {
  // The word, such as `tempo`.
  key = null;
  // Its value as it is written.
  value = null;

  // Makes it.
  constructor(key, value) {
    this.key = key;
    this.value = value;
  }
}

// What each statement of a text says when it is written anew. Two modules differ in the statements whose lines differ.
export const Statements = {
  // Every kind of statement, in the order of a new text.
  Kinds: ['tracker', 'title', 'artist', 'made-with', 'origin', 'format', 'profile', 'song', 'flags', 'message', 'channel', 'sample',
    'instrument', 'pattern', 'sequence', 'tuning', 'plugin', 'macros', 'midi-map', 'history', 'chunk', 'raw-periods'],
  // The kinds that are there once.
  Single: ['title', 'artist', 'made-with', 'origin', 'format', 'profile', 'flags', 'message', 'macros', 'midi-map', 'history'],
  // The kinds with a number.
  Numbered: ['channel', 'sample', 'instrument', 'pattern', 'sequence', 'tuning', 'plugin', 'raw-periods'],
};

// The lowest number of a kind.
export function statementsFirst(kind) { return kind === 'pattern' || kind === 'raw-periods' ? 0 : 1; }

// The highest number of a kind.
export function statementsLast(m, kind) { return (kind === 'channel'
  ? m.channels.length : kind === 'sample' ? m.samples.length
  : kind === 'instrument' ? m.instruments.length : kind === 'sequence'
  ? m.sequences.length : kind === 'tuning' ? m.tunings.length
  : kind === 'plugin' ? (m.plugins.length === 0 ? 0 : m.plugins[m.plugins.length - 1].slot) : m.patterns.length - 1); }

export function statementsTempoOf(m) { return m.sequences.length > 0 ? m.sequences[0].tempo : 1250000; }

export function statementsSpeedOf(m) { return m.sequences.length > 0 ? m.sequences[0].speed : 6; }

// The values of the song that are written, by word; the flags are not among them.
export function statementsSong(m) {
  let pairs = [];
  for (const line of songWriterSong(m.profile, statementsTempoOf(m), statementsSpeedOf(m))) {
    if (line.startsWith('flags')) continue;
    let words = line.replaceAll('  ', ' ').split(' ');
    for (let i = 0; i + 1 < words.length; i += 2) pairs.push(new SongPair(words[i], words[i + 1]));
  }

  return pairs;
}

// The line of the flags; empty when all are as usual.
export function statementsFlags(m) {
  for (const line of songWriterSong(m.profile, statementsTempoOf(m), statementsSpeedOf(m))) {
    if (line.startsWith('flags')) return line;
  }

  return '';
}

export function statementsOrNothing(line) { return line.length === 0 ? [] : [line]; }

// The lines of a statement that is there once; none when it says nothing.
export function statementsOnce(m, kind) {
  let p = m.profile;
  switch (kind) {
    case 'title':
      return statementsOrNothing(m.title.length > 0 ? 'title ' + lexerQuoted(m.title) : '');
    case 'artist':
      return statementsOrNothing(m.artist.length > 0 ? 'artist ' + lexerQuoted(m.artist) : '');
    case 'made-with':
      let saved = m.savedWith.length > 0 ? ' saved-with ' + lexerQuoted(m.savedWith) : '';
      return statementsOrNothing(m.madeWith.length > 0 || saved.length > 0 ? 'made-with ' + lexerQuoted(m.madeWith) + saved : '');
    case 'origin':
      return m.provenance === null ? [] : [songWriterOrigin(m.provenance)];
    case 'format':
      return ['format ' + TextWords.Formats[p.format]];
    case 'profile':
      return [songWriterProfile(p)];
    case 'flags':
      return statementsOrNothing(statementsFlags(m));
    case 'message':
      return m.message.length > 0 ? songWriterBars('message', m.message.split('\n')) : [];
    case 'macros':
      return songWriterMacros(m.macros);
    case 'midi-map':
      return m.midiMappings.length > 0 ? songWriterBlock('midi-map', m.midiMappings, '') : [];
    default:
      return m.editHistory.length > 0 ? songWriterBars('history', [...m.editHistory]) : [];
  }
}

// The slot of a module, or null.
export function statementsPluginAt(m, slot) {
  for (const p of m.plugins) {
    if (p.slot === slot) return p;
  }

  return null;
}

// The lines of a statement with a number, to compare: with another number in them, and every value written out. None when nothing would be
// written.
export function statementsCompared(m, kind, number) {
  if (number < statementsFirst(kind) || number > statementsLast(m, kind)) return [];
  if (kind === 'sequence') return songWriterSequence(1, m.sequences[number - 1], -1, -1);
  let lines = statementsLines(m, kind, number, 1, '', false);
  if (kind === 'sample' && lines.length > 0 && statementsIsAway(m.samples[number - 1])) lines.push('away '
    + m.samples[number - 1].textPath);
  return lines;
}

// Whether the sound of a sample stands in a file that was not read.
export function statementsIsAway(s) { return s.missing && s.textPath.length > 0; }

// The lines of a statement with a number, as they are written. A path is that of data beside the text.
export function statementsLines(m, kind, number, shown, path, hash) {
  let last = number === statementsLast(m, kind);
  switch (kind) {
    case 'channel':
      return [songWriterChannel(shown, m.channels[number - 1])];
    case 'sample':
      let s = m.samples[number - 1];
      let line = soundWriterSample(shown, s, s.textPath, hash);
      return last || line !== `sample ${shown} empty` ? [line] : [];
    case 'instrument':
      let one = soundWriterInstrument(shown, m.instruments[number - 1]);
      return last || one.length > 1 || one[0] !== `instrument ${shown} { }` ? one : [];
    case 'pattern':
      let p = m.patterns[number];
      return last || !soundWriterIsNothing(p) ? soundWriterPattern(shown, p, m.profile.format) : [];
    case 'sequence':
      return songWriterSequence(shown, m.sequences[number - 1], statementsTempoOf(m), statementsSpeedOf(m));
    case 'tuning':
      let scale = songWriterTuning(shown, m.tunings[number - 1]);
      return last || scale[0] !== `tuning ${shown} type general { }` ? scale : [];
    case 'plugin':
      let plugin = statementsPluginAt(m, number);
      return plugin === null ? [] : songWriterPlugin(({ ...plugin, slot: shown }), path);
    default:
      let periods = [];
      for (const r of m.rawPeriods) {
        if (r.pattern === number) periods.push(r);
      }

      return periods.length === 0 ? [] : songWriterPeriods(shown, periods);
  }
}

export function statementsSame(a, b) {
  if (a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) {
    if (a[i] !== b[i]) return false;
  }

  return true;
}

// Whether a statement of one module says what one of another says. A number below the first one is no statement.
export function statementsSameNumbered(a, from, b, to, kind) {
  let lasts = (from === statementsLast(a, kind)) === (to === statementsLast(b, kind));
  if (from >= statementsFirst(kind) && from <= statementsLast(a, kind) && to <= statementsLast(b, kind) && lasts) {
    // Most of a module is untouched by an edit, and then it is the same object.
    if (kind === 'pattern' && a.patterns[from] === b.patterns[to] && a.profile.format === b.profile.format) return true;
    if (kind === 'sample' && a.samples[from - 1] === b.samples[to - 1]) return true;
    if (kind === 'instrument' && a.instruments[from - 1] === b.instruments[to - 1]) return true;
  }

  return statementsSame(statementsCompared(a, kind, from), statementsCompared(b, kind, to));
}

// Whether a statement that is there once says the same in two modules.
export function statementsSameOnce(a, b, kind) { return statementsSame(statementsOnce(a, kind), statementsOnce(b, kind)); }

// The value of a word of the song, or an empty text.
export function statementsValueOf(pairs, key) {
  for (const p of pairs) {
    if (p.key === key) return p.value;
  }

  return '';
}

// The words of the song that do not have the same value.
export function statementsSongChanges(a, b) {
  let one = statementsSong(a), two = statementsSong(b);
  let keys = [];
  for (const p of one) {
    if (statementsValueOf(two, p.key) !== p.value) keys.push(p.key);
  }

  for (const p of two) {
    if (statementsValueOf(one, p.key).length === 0) keys.push(p.key);
  }

  return keys;
}

// A kept part, to compare or to write.
export function statementsChunkLines(m, index, path) { return index < m.extras.length ? songWriterChunk(m.extras[index], path) : []; }

// Whether a kept part is the same in two modules.
export function statementsSameChunk(a, b, index) { return statementsSame(statementsChunkLines(a, index, ''), statementsChunkLines(b,
  index, '')); }

// Every statement in which two modules differ, such as `pattern 3`, `title` or `song tempo`.
export function statementsChanges(a, b) {
  let keys = [];
  for (const kind of Statements.Single) {
    if (!statementsSameOnce(a, b, kind)) keys.push(kind);
  }

  for (const key of statementsSongChanges(a, b)) keys.push('song ' + key);
  for (const kind of Statements.Numbered) {
    for (let n = statementsFirst(kind); n <= Math.max(statementsLast(a, kind), statementsLast(b, kind)); n++) {
      if (!statementsSameNumbered(a, n, b, n, kind)) keys.push(`${kind} ${n}`);
    }
  }

  for (let i = 0; i < Math.max(a.extras.length, b.extras.length); i++) {
    if (!statementsSameChunk(a, b, i)) keys.push(`chunk ${i}`);
  }

  return keys;
}
