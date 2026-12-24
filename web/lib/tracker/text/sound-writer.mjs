// The twin of src/Ample.Tracker/Text/SoundWriter.cs: the same names, the same order of work, the same bits.
import { numText, numToHex } from '../foundations/num.mjs';
import { TrackerNote } from '../model/cell.mjs';
import { moduleDifferenceSameEnvelope } from '../model/difference.mjs';
import { hashingOfSamples } from '../model/hashing.mjs';
import { FilterMode, TrackerEnvelopeK } from '../model/instrument.mjs';
import { ResamplingChoice } from '../model/profile.mjs';
import { LoopKind, SampleEncoding, SampleStorage, VibratoWave } from '../model/sample.mjs';
import { cellTextIsEmpty, cellTextNoteName } from './cell-text.mjs';
import { lexerQuoted } from './lexer.mjs';
import { rowTextChannelWidth, rowTextRowWidth, rowTextWrite } from './row-text.mjs';
import { sectionParserJoined } from './section-parser.mjs';
import { songWriterColor, songWriterHead, songWriterPart, songWriterTempo } from './song-writer.mjs';
import { TextWords } from './text-words.mjs';

// Writes samples, instruments and patterns.

export function soundWriterLoop(word, loop) {
  if (loop === null) return '';
  let l = loop;
  return ` ${word} ${numText(l.start)}..${numText(l.end)}${(l.kind === LoopKind.PingPong ? ' ping-pong' : '')}${(l.oneShotFirst ? ' first-whole' : '')}`;
}

// Whether a sample has a sound that stands in a WAV file.
export function soundWriterHasSound(s) { return s.encoding !== SampleEncoding.Opl && s.data.length > 0; }

// A sample. The path is that of its WAV file; hash writes its fingerprint too.
export function soundWriterSample(number, s, path, hash) {
  let sound = soundWriterHasSound(s);
  let text = [];
  if (sound) {
    text.push(' file ' + lexerQuoted(path));
    if (hash) text.push(' sha256=' + (s.sha256.length === 64 ? s.sha256 : hashingOfSamples(s.data)));
  } else if (s.opl !== null) {
    text.push(' opl');
    for (let i = 0; i < s.opl.bytes.length; i++) text.push(' ' + numToHex(s.opl.bytes[i], 2));
  } else {
    if (s.externalPath !== null) text.push(' external ' + lexerQuoted(s.externalPath));
    else if (s.missing) text.push(' missing');
    if (s.encoding === SampleEncoding.Pcm16) text.push(' bits 16');
    if (s.channels === 2) text.push(' stereo');
  }

  if (sound || s.c5Rate !== 8363) text.push(' rate ' + numText(Math.max(1, s.c5Rate)));
  text.push(songWriterPart('transpose', s.relativeNote, 0));
  text.push(songWriterPart('finetune', s.finetune, 0));
  if (sound || s.volume !== 64) text.push(' volume ' + numText(s.volume));
  text.push(songWriterPart('global', s.globalVolume, 64));
  if (s.pan !== null) text.push(' pan ' + numText(s.pan));
  text.push(soundWriterLoop('loop', s.loop));
  text.push(soundWriterLoop('sustain', s.sustain));
  let v = s.vibrato;
  if (v.speed !== 0 || v.depth !== 0 || v.sweep !== 0 || v.wave !== VibratoWave.Sine) {
    text.push(` vibrato speed ${numText(v.speed)} depth ${numText(v.depth)} sweep ${numText(v.sweep)} wave ${TextWords.Waves[v.wave]}`);
  }

  if (s.cues.length > 0) text.push(' cues');
  for (let i = 0; i < s.cues.length; i++) text.push(' ' + numText(s.cues[i]));
  if (s.source.storage !== SampleStorage.Raw || s.source.unsigned || s.source.bigEndian) {
    text.push(' stored ' + TextWords.Storages[s.source.storage]
      + (s.source.unsigned ? ' unsigned' : '') + (s.source.bigEndian ? ' big-endian' : ''));
  }

  if (s.fileName.length > 0) text.push(' file-name ' + lexerQuoted(s.fileName));
  let rest = text.join(''), head = songWriterHead('sample', number, s.name);
  return rest.length === 0 ? head + ' empty' : head + rest;
}

// The map of the keys: runs of keys that play the same sample at the same distance, or at the same note.
export function soundWriterMap(map) {
  let lines = [];
  if (map.length === 0) return lines;
  for (let from = 0; from < map.length; ) {
    let sample = map[from].sample, note = map[from].note === 0 ? from + 1 : map[from].note, up = note - from - 1, far = from + 1,
      still = from + 1;
    while (far < map.length && map[far].sample === sample && (map[far].note === 0 ? far + 1 : map[far].note) === far + 1 + up) far++;
    while (still < map.length && map[still].sample === sample && map[still].note === note) still++;
    let fixedNote = up !== 0 && (still > far || (still === far && still === from + 1));
    let to = fixedNote ? still : far;
    if (sample !== 0 || up !== 0) {
      let keys = cellTextNoteName(from + 1) + (to > from + 1 ? '..' + cellTextNoteName(to) : '');
      lines.push(`  map ${keys} = ${numText(sample)}${(fixedNote ? ' note ' + cellTextNoteName(note) : up !== 0 ? ' transpose ' + numText(up) : '')}`);
    }

    from = to;
  }

  if (lines.length === 0) lines.push('  map C-0..B-9 = 0');
  return lines;
}

export function soundWriterRange(word, range) { return range === null ? '' : ` ${word} ${numText(range.start)}..${numText(range.end)}`; }

// An envelope; empty when it is none.
export function soundWriterEnvelope(word, e) {
  if (moduleDifferenceSameEnvelope(e, TrackerEnvelopeK.None)) return '';
  let text = [];
  text.push(`  ${word}${(e.on ? ' on' : '')}${(e.carry ? ' carry' : '')}${soundWriterRange('loop', e.loop)}${soundWriterRange('sustain', e.sustain)}`);
  if (e.releaseNode !== null) text.push(' release ' + numText(e.releaseNode));
  text.push(' {');
  for (let i = 0; i < e.points.length; i++) text.push(` ${numText(e.points[i].tick)}:${numText(e.points[i].value)}`);
  text.push(' }');
  return text.join('');
}

// The lines between the braces of an instrument.
export function soundWriterInstrumentLines(i) {
  let lines = [];
  if (i.fileName.length > 0) lines.push('  file-name ' + lexerQuoted(i.fileName));
  lines.push(...soundWriterMap(i.map));
  let third = i.pitchEnvelope.isFilter ? 'filter-envelope' : 'pitch-envelope';
  let envelopes = [soundWriterEnvelope('volume-envelope', i.volumeEnvelope), soundWriterEnvelope('pan-envelope', i.panEnvelope),
    soundWriterEnvelope(third, i.pitchEnvelope)];
  for (const e of envelopes) {
    if (e.length > 0) lines.push(e);
  }

  let notes = (i.nna === 0 ? '' : ' nna ' + TextWords.NewNotes[i.nna])
    + (i.dct === 0 ? '' : ' dct ' + TextWords.Checks[i.dct])
    + (i.dca === 0 ? '' : ' dca ' + TextWords.Actions[i.dca]) + songWriterPart('fadeout', i.fadeout, 0);
  if (notes.length > 0) lines.push(' ' + notes);
  let place = songWriterPart('volume', i.globalVolume, 128) + (i.pan === null ? '' : ' pan ' + numText(i.pan));
  if (i.pitchPanSeparation !== 0 || i.pitchPanCenter !== TrackerNote.Middle) {
    place += ' pitch-pan ' + numText(i.pitchPanSeparation) + (i.pitchPanCenter === TrackerNote.Middle
      ? '' : ' center ' + cellTextNoteName(Math.min(120, Math.max(1, i.pitchPanCenter))));
  }

  if (place.length > 0) lines.push(' ' + place);
  let filter = (i.cutoff === null ? '' : ' cutoff ' + numText(i.cutoff))
    + (i.resonance === null ? '' : ' resonance ' + numText(i.resonance))
    + (i.filter === FilterMode.LowPass ? ' low-pass' : i.filter === FilterMode.HighPass ? ' high-pass' : '');
  if (filter.length > 0) lines.push('  filter' + filter);
  let random = songWriterPart('volume', i.randomVolume, 0) + songWriterPart('pan', i.randomPan, 0) + songWriterPart('cutoff',
    i.randomCutoff, 0) + songWriterPart('resonance', i.randomResonance, 0);
  if (random.length > 0) lines.push('  random' + random);
  let plugin = songWriterPart('plugin', i.plugin, 0) + (i.velocityStyle === 0
    ? '' : ' velocity ' + TextWords.Velocities[i.velocityStyle])
    + (i.volumeStyle === 0 ? '' : ' plugin-volume ' + TextWords.PluginVolumes[i.volumeStyle]);
  if (plugin.length > 0) lines.push(' ' + plugin);
  let midi = songWriterPart('channel', i.midiChannel, 0) + songWriterPart('program', i.midiProgram, 0) + songWriterPart('bank',
    i.midiBank, 0) + songWriterPart('bend', i.pitchWheelDepth, 2);
  if (midi.length > 0) lines.push('  midi' + midi);
  let other = songWriterPart('ramp', i.volumeRamp, 0) + (i.resampling === ResamplingChoice.Default
    ? '' : ' resampling ' + TextWords.Resamplings[i.resampling])
    + (i.tuning === null ? '' : ' tuning ' + numText(i.tuning))
    + (i.lockTempo === 0 ? '' : ' lock-tempo ' + songWriterTempo(i.lockTempo)) + songWriterPart('xm-type', i.xmTypeByte, 0);
  if (other.length > 0) lines.push(' ' + other);
  return lines;
}

// An instrument.
export function soundWriterInstrument(number, i) {
  let lines = soundWriterInstrumentLines(i);
  let head = songWriterHead('instrument', number, i.name);
  if (lines.length === 0) return [head + ' { }'];
  lines.splice(0, 0, head + ' {');
  lines.push('}');
  return lines;
}

// The first line of a pattern, up to its brace.
export function soundWriterPatternHead(number, p) {
  let swing = p.swing.length > 0 ? ' swing ' + sectionParserJoined(p.swing) : '';
  let beats = songWriterPart('rows-per-beat', p.rowsPerBeat, 0) + songWriterPart('rows-per-measure', p.rowsPerMeasure, 0);
  let absent = p.exists ? '' : ' absent';
  return `${songWriterHead('pattern', number, p.name)} rows ${numText(p.rows)}${songWriterColor(p.color)}${beats}${swing}${absent} {`;
}

// A pattern.
export function soundWriterPattern(number, p, format) {
  let lines = [soundWriterPatternHead(number, p)];
  let rowWidth = rowTextRowWidth(p.rows), channelWidth = rowTextChannelWidth(p);
  for (let row = 0; row < p.rows; row++) {
    let line = rowTextWrite(p, row, rowWidth, channelWidth, format);
    if (line.length > 0) lines.push(line);
  }

  if (lines.length === 1) return [lines[0] + ' }'];
  lines.push('}');
  return lines;
}

// Whether a pattern is what a number without a pattern stands for.
export function soundWriterIsNothing(p) {
  if (p.exists || p.rows !== 64 || p.name.length > 0 || p.color !== null
    || p.rowsPerBeat !== 0 || p.rowsPerMeasure !== 0 || p.swing.length > 0) return false;
  for (let i = 0; i < p.cells.length; i++) {
    if (!cellTextIsEmpty(p.cells[i])) return false;
  }

  return true;
}
