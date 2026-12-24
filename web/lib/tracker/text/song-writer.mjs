// The twin of src/Ample.Tracker/Text/SongWriter.cs: the same names, the same order of work, the same bits.
import { int32BitsToSingle, singleToInt32Bits } from '../base.mjs';
import { numParse, numShortest, numShortest32, numText, numToHex } from '../foundations/num.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { ModuleFacts } from '../model/module.mjs';
import { TrackerSequenceK } from '../model/pattern.mjs';
import { TrackerPluginK } from '../model/plugin.mjs';
import { PitchLaw } from '../model/profile.mjs';
import { profilesDefaultName, profilesOf } from '../model/profiles.mjs';
import { Quirk, quirkNames } from '../model/quirk.mjs';
import { base64TextWrite } from './base64-text.mjs';
import { lexerQuoted } from './lexer.mjs';
import { sectionParserJoined } from './section-parser.mjs';
import { TextWords } from './text-words.mjs';

// Writes the statements about the whole song, the channels, the order lists, the tunings and the plugins.

// A word and a number, when the number is not the usual one.
export function songWriterPart(word, value, usual) { return value === usual ? '' : ` ${word} ${numText(value)}`; }

// A number and a name behind the first word of a statement.
export function songWriterHead(word, number,
  name) { return `${word} ${numText(number)}${(name.length > 0 ? ' ' + lexerQuoted(name) : '')}`; }

// A tempo.
export function songWriterTempo(tempo) { return numShortest(tempo / 10000.0); }

// The line of the profile, with the behaviours that differ from it.
export function songWriterProfile(p) {
  let usual = profilesOf(p.name) ?? profilesOf(profilesDefaultName(p.format));
  let line = 'profile ' + usual.name;
  for (let q = 0; q < Quirk.Count; q++) {
    if ((p.quirks.bits[q] !== 0) !== (usual.quirks.bits[q] !== 0)) line += (p.quirks.bits[q] !== 0 ? ' +' : ' -') + quirkNames()[q];
  }

  return line;
}

// The values of the song: speed and tempo always, the others when they are not those of the profile.
export function songWriterSong(p, tempo, speed) {
  let usual = profilesOf(p.name) ?? profilesOf(profilesDefaultName(p.format));
  let lines = [`speed ${numText(speed)}  tempo ${songWriterTempo(tempo)}`];
  let gains = songWriterPart('volume', p.globalVolume, usual.globalVolume) + songWriterPart('mix', p.samplePreAmp,
    usual.samplePreAmp) + songWriterPart('synth-gain', p.synthPreAmp, usual.synthPreAmp) + songWriterPart('separation', p.panSeparation,
    usual.panSeparation);
  if (gains.length > 0) lines.push(gains.slice(1, 1 + (gains.length - 1)));
  let rows = songWriterPart('rows-per-beat', p.rowsPerBeat, usual.rowsPerBeat) + songWriterPart('rows-per-measure', p.rowsPerMeasure,
    usual.rowsPerMeasure);
  if (p.tempo !== usual.tempo) rows += ' tempo-mode ' + TextWords.Tempos[p.tempo];
  if (p.swing.length > 0) rows += ' swing ' + sectionParserJoined(p.swing);
  if (rows.length > 0) lines.push(rows.slice(1, 1 + (rows.length - 1)));
  let laws = p.mix !== usual.mix ? ' mix-levels ' + TextWords.Mixes[p.mix] : '';
  if (p.resampling !== usual.resampling) laws += ' resampling ' + TextWords.Resamplings[p.resampling];
  if (p.pitch !== usual.pitch && !songWriterHasFlag(p)) laws += ' pitch-law ' + TextWords.Pitches[p.pitch];
  if (p.ramp !== usual.ramp) laws += ' ramp ' + TextWords.Ramps[p.ramp];
  laws += songWriterPart('pitch-wheel', p.pitchWheelDepth, usual.pitchWheelDepth);
  if (laws.length > 0) lines.push(laws.slice(1, 1 + (laws.length - 1)));
  let flags = songWriterFlags(p, usual);
  if (flags.length > 0) lines.push('flags' + flags);
  return lines;
}

// Whether the pitch law of a profile is one of the two that the flag linear-slides chooses from.
export function songWriterHasFlag(p) { return p.format === TrackerFormat.Xm
  ? p.pitch === PitchLaw.Ft2Linear || p.pitch === PitchLaw.Ft2Amiga : p.pitch === PitchLaw.ItLinear || p.pitch === PitchLaw.ItPeriods; }

export function songWriterFlag(name, on, usual) { return on === usual ? '' : (on ? ' ' : ' no-') + name; }

export function songWriterFlags(p, usual) {
  let flags = songWriterFlag('stereo', p.stereo, usual.stereo);
  if (p.pitch !== usual.pitch && songWriterHasFlag(p)) {
    flags += p.pitch === PitchLaw.Ft2Linear || p.pitch === PitchLaw.ItLinear ? ' linear-slides' : ' no-linear-slides';
  }
  return flags + songWriterFlag('amiga-limits', p.amigaLimits, usual.amigaLimits) + songWriterFlag('fast-volume-slides',
    p.fastVolumeSlides, usual.fastVolumeSlides) + songWriterFlag('old-effects', p.oldEffects,
    usual.oldEffects) + songWriterFlag('compatible-gxx', p.compatibleGxx, usual.compatibleGxx) + songWriterFlag('extended-filter',
    p.extendedFilterRange, usual.extendedFilterRange) + songWriterFlag('vblank', p.vBlank, usual.vBlank) + songWriterFlag('instruments',
    p.instrumentMode, usual.instrumentMode) + songWriterFlag('silent-notes', p.playZeroVolume, usual.playZeroVolume);
}

// Lines that start with a bar, in a block.
export function songWriterBars(word, text) {
  let lines = [word + ' {'];
  for (const t of text) lines.push('  |' + t);
  lines.push('}');
  return lines;
}

// Where the module came from.
export function songWriterOrigin(o) {
  let line = 'origin ' + lexerQuoted(o.fileName);
  if (o.sha256.length === 64) line += ' sha256=' + o.sha256;
  if (o.length > 0) line += ' bytes ' + numText(o.length);
  if (o.dialect.length > 0) line += ' dialect ' + lexerQuoted(o.dialect);
  return line + (o.edited ? ' edited' : '');
}

// A colour.
export function songWriterColor(color) { return color === null ? '' : ' color #' + numToHex(color, 6); }

// A channel.
export function songWriterChannel(number, c) {
  let line = songWriterHead('channel', number, c.name);
  if (c.surround && c.pan === 128) line += ' pan surround';
  else line += songWriterPart('pan', c.pan, 128) + (c.surround ? ' surround' : '');
  return line + songWriterPart('volume', c.volume, 64) + (c.muted ? ' muted' : '') + songWriterPart('plugin', c.plugin,
    0) + songWriterColor(c.color) + songWriterPart('s3m-type', c.s3mType, 255);
}

// An order.
export function songWriterOrder(order) { return order === TrackerSequenceK.Skip
  ? '+' : order === TrackerSequenceK.End ? '-' : numText(order); }

// An order list; the speed and tempo of the song are those of the first one.
export function songWriterSequence(number, s, tempo, speed) {
  let lines = [];
  let head = songWriterHead('sequence', number, s.name) + ' {', tail = '}' + songWriterPart('restart', s.restart,
    0) + (s.tempo === tempo ? '' : ' tempo ' + songWriterTempo(s.tempo)) + songWriterPart('speed', s.speed, speed);
  let wide = s.orders.length > 32;
  let line = [];
  for (let i = 0; i < s.orders.length; i++) {
    if (wide && i % 16 === 0 && i > 0) {
      lines.push(' ' + line.join(''));
      line.length = 0;
    }

    line.push(' ');
    line.push(songWriterOrder(s.orders[i]));
  }

  if (!wide) return [head + line.join('') + ' ' + tail];
  lines.splice(0, 0, head);
  lines.push(' ' + line.join(''));
  lines.push(tail);
  return lines;
}

// A scale. The names of notes that have a ratio stand behind it.
export function songWriterTuning(number, t) {
  let head = `${songWriterHead('tuning', number, t.name)} type ${TextWords.Tunings[t.kind]}${songWriterPart('first', t.firstNote, 0)}${songWriterPart('group', t.groupSize, 0)}`;
  if (t.groupRatio !== 0) head += ' ratio ' + numShortest32(t.groupRatio);
  head += songWriterPart('fine', t.fineSteps, 0);
  let names = new Array(t.ratios.length).fill(null);
  names.fill('');
  for (const n of t.noteNames) {
    if (n.index >= 0 && n.index < names.length && names[n.index].length === 0) names[n.index] = ' ' + lexerQuoted(n.name);
    else head += ` name ${numText(n.index)} ${lexerQuoted(n.name)}`;
  }

  if (t.ratios.length === 0) return [head + ' { }'];
  let lines = [head + ' {'];
  let line = '';
  for (let i = 0; i < t.ratios.length; i++) {
    line += (i % 8 === 0 ? '  ' : ' ') + numShortest32(t.ratios[i]) + names[i];
    if (i % 8 !== 7 && i + 1 < t.ratios.length) continue;
    lines.push(line);
    line = '';
  }

  lines.push('}');
  return lines;
}

// Bytes as pairs of hex digits.
export function songWriterHex(data) {
  let text = [];
  for (let i = 0; i < data.length; i++) {
    text.push(' ');
    text.push(numToHex(data[i], 2));
  }

  return text.join('');
}

// Bytes as lines of base64 in a block, behind the words in front of it.
export function songWriterBlock(words, data, indent) {
  let all = base64TextWrite(data);
  if (all.length <= 80) return [`${indent}${words} { ${all}${(all.length > 0 ? ' ' : '')}}`];
  let lines = [`${indent}${words} {`];
  for (let at = 0; at < all.length; at += 120) lines.push(`${indent}  ${all.slice(at, at + Math.min(120, all.length - at))}`);
  lines.push(indent + '}');
  return lines;
}

// The parameters of a built-in effect as numbers; empty when its data is not that.
export function songWriterValues(p) {
  let d = p.data;
  if (p.magic !== TrackerPluginK.Dmo || d.length < 8 || d.length % 4 !== 0
    || d[0] !== 0 || d[1] !== 0 || d[2] !== 0 || d[3] !== 0) return '';
  let text = [];
  for (let i = 4; i < d.length; i += 4) {
    let bits = d[i] | (d[i + 1] << 8) | (d[i + 2] << 16) | (d[i + 3] << 24);
    let v = int32BitsToSingle(bits);
    if (!(v >= -1000000 && v <= 1000000)) return '';
    let number = numShortest32(v);
    if (singleToInt32Bits(Math.fround(numParse(number))) !== bits) return '';
    text.push(' ');
    text.push(number);
  }

  return text.join('');
}

// A plugin slot. A path means that its data stands in a file.
export function songWriterPlugin(p, path) {
  let lines = [songWriterHead('plugin', p.slot, p.name) + ' {', `  id ${numToHex(p.magic, 8)} ${numToHex(p.id, 8)}`];
  if (p.library.length > 0) lines.push('  library ' + lexerQuoted(p.library));
  let way = (p.output === 0 ? '' : ' to ' + numText(p.output)) + songWriterPart('mix', p.mixMode, 0) + songWriterPart('gain', p.gain, 10);
  if (p.routing !== 0) {
    way += ' routing';
    for (let i = 0; i < TextWords.Routings.length; i++) {
      if ((p.routing & (1 << i)) !== 0) way += ' ' + TextWords.Routings[i];
    }

    let rest = p.routing & 0xE0;
    if (rest !== 0) way += ' ' + numText(rest);
  }

  if (p.dryWet !== 0 && Math.abs(p.dryWet) <= 1000000) way += ' dry ' + numShortest32(p.dryWet);
  way += songWriterPart('program', Math.max(0, p.program), 0);
  if (way.length > 0) lines.push(' ' + way);
  if (p.reserved.length > 0) lines.push('  reserved' + songWriterHex(p.reserved));
  let values = songWriterValues(p);
  if (values.length > 0) lines.push('  values' + values);
  else if (path.length > 0) lines.push('  data file ' + lexerQuoted(path));
  else if (p.data.length > 0) lines.push(...songWriterBlock('data', p.data, '  '));
  lines.push('}');
  return lines;
}

// The macros that differ from the usual ones; no lines when none do.
export function songWriterMacros(m) {
  let usual = ModuleFacts.Macros;
  let lines = [];
  for (let i = 0; i < m.global.length; i++) {
    if (m.global[i] !== usual.global[i]) lines.push(`  global ${TextWords.Globals[i]} ${lexerQuoted(m.global[i])}`);
  }

  for (let i = 0; i < m.parametered.length; i++) {
    if (m.parametered[i] !== usual.parametered[i]) lines.push(`  sfx ${numToHex(i, 1)} ${lexerQuoted(m.parametered[i])}`);
  }

  for (let i = 0; i < m.fixed.length; i++) {
    if (m.fixed[i] !== usual.fixed[i]) lines.push(`  zxx ${numToHex(i + 128, 2)} ${lexerQuoted(m.fixed[i])}`);
  }

  if (lines.length === 0) return lines;
  lines.splice(0, 0, 'macros {');
  lines.push('}');
  return lines;
}

// A part of a file that is kept. A path means that it stands in a file.
export function songWriterChunk(e, path) {
  let words = `chunk ${lexerQuoted(e.id)} at ${TextWords.Places[e.place]}${songWriterPart('order', e.order, 0)}`;
  return path.length > 0 ? [`${words} file ${lexerQuoted(path)}`] : songWriterBlock(words, e.data, '');
}

// The raw periods of a pattern.
export function songWriterPeriods(pattern, periods) {
  let lines = [`raw-periods ${numText(pattern)} {`];
  let line = ' ';
  for (let i = 0; i < periods.length; i++) {
    let p = periods[i];
    line += ` ${numText(p.row)}:${numText(p.channel)}=${numText(p.value)}`;
    if (i % 8 !== 7 && i + 1 < periods.length) continue;
    lines.push(line);
    line = ' ';
  }

  lines.push('}');
  return lines;
}
