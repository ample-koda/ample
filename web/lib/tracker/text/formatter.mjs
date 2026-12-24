// The twin of src/Ample.Tracker/Text/Formatter.cs: the same names, the same order of work, the same bits.
import { TrackerInstrumentK, TuningKind, trackerTuning } from '../model/instrument.mjs';
import { lexerQuoted } from './lexer.mjs';
import { samplePathsOf } from './sample-paths.mjs';
import { songWriterBars, songWriterBlock, songWriterChannel, songWriterChunk, songWriterMacros, songWriterOrigin, songWriterPeriods, songWriterPlugin, songWriterProfile, songWriterSequence, songWriterSong, songWriterTuning } from './song-writer.mjs';
import { soundWriterHasSound, soundWriterInstrument, soundWriterIsNothing, soundWriterPattern, soundWriterSample } from './sound-writer.mjs';
import { TextWords } from './text-words.mjs';

// Writes a module as text, always in the same way.
export const Formatter = {
  // Data of this many bytes and less stays in the text.
  Inline: 4096,
};

// The text of a module.
export function formatterFormat(m, options) {
  let lines = ['tracker 1'];
  let p = m.profile;
  if (m.title.length > 0) lines.push('title ' + lexerQuoted(m.title));
  if (m.artist.length > 0) lines.push('artist ' + lexerQuoted(m.artist));
  if (m.madeWith.length > 0 || m.savedWith.length > 0) {
    lines.push('made-with ' + lexerQuoted(m.madeWith) + (m.savedWith.length > 0 ? ' saved-with ' + lexerQuoted(m.savedWith) : ''));
  }

  if (m.provenance !== null && !options.withHashes) lines.push(songWriterOrigin(m.provenance));
  lines.push('format ' + TextWords.Formats[p.format]);
  lines.push(songWriterProfile(p));
  let tempo = m.sequences.length > 0 ? m.sequences[0].tempo : 1250000, speed = m.sequences.length > 0 ? m.sequences[0].speed : 6;
  lines.push(...songWriterSong(p, tempo, speed));
  if (m.message.length > 0) formatterGroup(lines, songWriterBars('message', m.message.split('\n')));
  lines.push('');
  for (let i = 0; i < m.channels.length; i++) lines.push(songWriterChannel(i + 1, m.channels[i]));
  formatterSamples(lines, m, options);
  let nothing = soundWriterInstrument(1, TrackerInstrumentK.Empty)[0];
  for (let i = 0; i < m.instruments.length; i++) {
    let one = soundWriterInstrument(1, m.instruments[i]);
    if (one.length > 1 || one[0] !== nothing || i + 1 === m.instruments.length) formatterGroup(lines, soundWriterInstrument(i + 1,
      m.instruments[i]));
  }

  for (let i = 0; i < m.patterns.length; i++) {
    if (i + 1 === m.patterns.length || !soundWriterIsNothing(m.patterns[i])) formatterGroup(lines, soundWriterPattern(i, m.patterns[i],
      p.format));
  }

  lines.push('');
  if (m.sequences.length === 0) lines.push('sequence 1 { }');
  for (let i = 0; i < m.sequences.length; i++) lines.push(...songWriterSequence(i + 1, m.sequences[i], tempo, speed));
  let scale = songWriterTuning(1, trackerTuning('', TuningKind.General, 0, [], 0, 0, 0, []))[0];
  for (let i = 0; i < m.tunings.length; i++) {
    if (i + 1 === m.tunings.length || songWriterTuning(1, m.tunings[i])[0] !== scale) formatterGroup(lines, songWriterTuning(i + 1,
      m.tunings[i]));
  }

  for (const plugin of m.plugins) {
    formatterGroup(lines, songWriterPlugin(plugin, formatterAway(options, `plugin-${plugin.slot}`, plugin.data)));
  }
  let macros = songWriterMacros(m.macros);
  if (macros.length > 0) formatterGroup(lines, macros);
  if (m.midiMappings.length > 0) formatterGroup(lines, songWriterBlock('midi-map', m.midiMappings, ''));
  if (m.editHistory.length > 0) formatterGroup(lines, songWriterBars('history', [...m.editHistory]));
  for (let i = 0; i < m.extras.length; i++) {
    formatterGroup(lines, songWriterChunk(m.extras[i], formatterAway(options, `part-${i + 1}`, m.extras[i].data)));
  }
  formatterPeriods(lines, m);
  let text = [];
  for (const line of lines) {
    text.push(line);
    text.push('\n');
  }

  return text.join('');
}

// A group of lines with an empty line in front of it.
export function formatterGroup(lines, more) {
  lines.push('');
  lines.push(...more);
}

// The path of data that is too long for the text; empty when it stays in it.
export function formatterAway(options, name, data) { return options.fileForChunks !== null
  && data.length > Formatter.Inline ? options.fileForChunks(name + '.bin', data) : ''; }

// The path that a sample has in the text.
export function formatterPathOf(m, number, options) {
  if (options.samplePath !== null) return options.samplePath(number);
  let s = m.samples[number - 1];
  return s.textPath.length > 0 ? s.textPath : samplePathsOf('samples', number, m.samples.length, s.name);
}

export function formatterSamples(lines, m, options) {
  if (m.samples.length > 0) lines.push('');
  for (let i = 1; i <= m.samples.length; i++) {
    let s = m.samples[i - 1];
    let line = soundWriterSample(i, s, soundWriterHasSound(s) ? formatterPathOf(m, i, options) : '', options.withHashes);
    if (i === m.samples.length || line !== `sample ${i} empty`) lines.push(line);
  }
}

export function formatterPeriods(lines, m) {
  let some = [];
  for (let i = 0; i < m.rawPeriods.length; i++) {
    some.push(m.rawPeriods[i]);
    if (i + 1 < m.rawPeriods.length && m.rawPeriods[i + 1].pattern === m.rawPeriods[i].pattern) continue;
    formatterGroup(lines, songWriterPeriods(m.rawPeriods[i].pattern, some));
    some = [];
  }
}
