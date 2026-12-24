// The twin of src/Ample.Tracker/Text/SectionParser.cs: the same names, the same order of work, the same bits.
import { singleToInt32Bits } from '../base.mjs';
import { ModuleDraft } from '../formats/module-draft.mjs';
import { numHex, numInt, numParse, numText } from '../foundations/num.mjs';
import { oplPatch } from '../foundations/opl-patch.mjs';
import { TrackerSeverity, trackerIssue } from '../model/enums.mjs';
import { trackerTuning, tuningName } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { ModuleFacts } from '../model/module.mjs';
import { TrackerSequenceK, trackerChannel, trackerSequence } from '../model/pattern.mjs';
import { rawPeriod, trackerExtra, trackerMidiMacros, trackerPlugin, trackerProvenance } from '../model/plugin.mjs';
import { profilesNames } from '../model/profiles.mjs';
import { quirkNames, quirkOf } from '../model/quirk.mjs';
import { LoopKind, SampleEncoding, autoVibrato, sampleSource, trackerLoop, trackerSample } from '../model/sample.mjs';
import { instrumentParserRead } from './instrument-parser.mjs';
import { WordKind, lexerIsSpace } from './lexer.mjs';
import { patternParserRead } from './pattern-parser.mjs';
import { samplePathsWrong } from './sample-paths.mjs';
import { SampleText, SectionResult, SongValue } from './section-result.mjs';
import { TextWords, textWordsIsSongKey, textWordsIsStatement, textWordsNear } from './text-words.mjs';
import { WordCursor } from './word-cursor.mjs';

// Reads one statement.

// What a statement says; the format decides what the letters in the cells mean.
export function sectionParserRead(s, format) {
  let r = new SectionResult(textWordsIsSongKey(s.keyword) ? 'song' : s.keyword);
  if (!textWordsIsStatement(s.keyword)) {
    sectionParserNoStatement(s, r);
    return r;
  }

  if (s.keyword === 'pattern') {
    patternParserRead(s, r, format);
  } else {
    let c = new WordCursor(s.text, s.keyword, r.issues);
    if (r.kind !== 'song') c.take();
    sectionParserStatement(s.keyword, c, r);
    c.finish();
  }

  if (!s.closed && r.issues.length < 50) {
    let what = `The ${s.keyword} is not closed: a brace is missing at its end.`;
    r.issues.push(trackerIssue('AMP7005', TrackerSeverity.Error, what, WordCursor.placeOf(s.text, 0, s.keyword.length),
      'add a line with } behind it'));
  }

  return r;
}

export function sectionParserNoStatement(s, r) {
  let end = 0;
  while (end < s.text.length && !lexerIsSpace(s.text[end]) && s.text[end] !== '\n') end++;
  let word = s.text.slice(0, end), near = textWordsNear(word, [...TextWords.Statements, ...TextWords.SongKeys]);
  let place = WordCursor.placeOf(s.text, 0, end);
  if (word === 'fill') {
    r.issues.push(trackerIssue('AMP7015', TrackerSeverity.Error,
      'This fill line is expanded by AMPLE before the tracker reads the text; here it was not.', place));
    return;
  }

  let message = `${word} starts no statement${(near.length > 0 ? `; ${near} was meant?` : '. A statement starts with a word such as pattern, sample or title.')}`;
  r.issues.push(trackerIssue('AMP7000', TrackerSeverity.Error, message, place, near.length > 0 ? `write ${near}` : null));
}

export function sectionParserStatement(word, c, r) {
  switch (word) {
    case 'tracker':
      r.at = c.peek;
      r.number = c.int('The version', 0, 999, 1);
      break;
    case 'title':
    case 'artist':
      r.text = c.text(`The ${word}`);
      break;
    case 'made-with':
      r.text = c.text('The program');
      if (c.takeIf('saved-with')) r.second = c.text('The program');
      break;
    case 'origin':
      sectionParserOrigin(c, r);
      break;
    case 'format':
      r.at = c.peek;
      r.number = c.choice('The format', TextWords.Formats);
      break;
    case 'profile':
      sectionParserProfile(c, r);
      break;
    case 'flags':
      sectionParserFlags(c, r);
      break;
    case 'message':
    case 'history':
      sectionParserLines(c, r);
      break;
    case 'channel':
      sectionParserChannel(c, r);
      break;
    case 'sample':
      sectionParserSample(c, r);
      break;
    case 'instrument':
      instrumentParserRead(c, r);
      break;
    case 'sequence':
      sectionParserSequence(c, r);
      break;
    case 'tuning':
      sectionParserTuning(c, r);
      break;
    case 'plugin':
      sectionParserPlugin(c, r);
      break;
    case 'macros':
      sectionParserMacros(c, r);
      break;
    case 'midi-map':
      r.data = c.base64('The MIDI map');
      break;
    case 'chunk':
      sectionParserChunk(c, r);
      break;
    case 'raw-periods':
      sectionParserRawPeriods(c, r);
      break;
    default:
      sectionParserSong(c, r);
      break;
  }
}

export function sectionParserOrigin(c, r) {
  let file = c.text('The file'), hash = '', dialect = '';
  let bytes = 0;
  let edited = false;
  while (!c.done) {
    if (c.takeIf('sha256')) hash = c.hash();
    else if (c.takeIf('bytes')) bytes = (Math.trunc(c.number('The length', 0, 4294967295, 0)) + 0);
    else if (c.takeIf('dialect')) dialect = c.text('The dialect');
    else if (c.takeIf('edited')) edited = true;
    else c.unknown('origin');
  }

  r.origin = trackerProvenance(file, hash, bytes, dialect, edited);
}

export function sectionParserProfile(c, r) {
  r.at = c.peek;
  r.number = c.choice('The profile', [...profilesNames()]);
  while (!c.done) {
    let w = c.take();
    let sign = w.value.length > 0 ? w.value.slice(0, 1) : '', name = w.value.length > 1 ? w.value.slice(1, 1 + (w.value.length - 1)) : '';
    if (sign !== '+' && sign !== '-') {
      c.error('AMP7007', `Behind the profile stand behaviours with + or - in front, not ${w.value}.`, w, `write +${w.value}`);
      continue;
    }

    if (name.length === 0 && c.peek.kind === WordKind.Word) name = c.take().value;
    let quirk = quirkOf(name);
    if (quirk >= 0) {
      r.values.push(new SongValue(sign, quirk, name, w));
      continue;
    }

    let near = textWordsNear(name, [...quirkNames()]);
    c.error('AMP7007', `${name} is no behaviour that AMPLE knows${(near.length > 0 ? `; ${near} was meant?` : '.')}`, w,
      near.length > 0 ? `write ${sign}${near}` : null);
  }
}

export function sectionParserFlags(c, r) {
  while (!c.done) {
    let w = c.take();
    let on = !w.value.startsWith('no-');
    let name = on ? w.value : w.value.slice(3, 3 + (w.value.length - 3));
    let flag = w.kind === WordKind.Word ? TextWords.Flags.indexOf(name) : -1;
    if (flag >= 0) {
      r.values.push(new SongValue(name, on ? 1 : 0, w.value, w));
      continue;
    }

    let near = textWordsNear(name, TextWords.Flags);
    c.error('AMP7007',
      `${w.value} is no flag${(near.length > 0 ? `; ${near} was meant?` : `. The flags are: ${TextWords.Flags.join(', ')}; no- in front switches one off.`)}`,
      w, near.length > 0 ? `write ${near}` : null);
  }
}

export function sectionParserLines(c, r) {
  if (!c.open(`The ${r.kind}`)) return;
  while (c.inside()) {
    let w = c.take();
    if (w.kind === WordKind.Line) r.lines.push(w.value);
    else {
      c.error('AMP7011', `Every line of the ${r.kind} starts with a bar |.`, w, 'put | in front of the line');
    }
  }
}

export function sectionParserSong(c, r) {
  while (!c.done) {
    let w = c.peek;
    let key = w.value, word = '';
    if (w.kind !== WordKind.Word || !textWordsIsSongKey(key)) {
      c.unknown('');
      continue;
    }

    c.take();
    let value = c.peek;
    let number = 0;
    switch (key) {
      case 'speed':
        number = c.int('The speed', 1, 255, 6);
        break;
      case 'tempo':
        number = c.tempo('The tempo', 1250000);
        break;
      case 'volume':
        number = c.int('The global volume', 0, 256, 256);
        break;
      case 'mix':
      case 'sample-gain':
      case 'synth-gain':
        number = c.int('The gain', 0, 2000, 48);
        break;
      case 'separation':
        number = c.int('The separation', 0, 128, 128);
        break;
      case 'rows-per-beat':
        number = c.int('Rows per beat', 0, ModelLimits.Rows, 4);
        break;
      case 'rows-per-measure':
        number = c.int('Rows per measure', 0, ModelLimits.Rows, 16);
        break;
      case 'highlight':
        c.take();
        let slash = value.value.indexOf('/');
        let beat = slash > 0 ? numInt(value.value.slice(0, slash), -1) : -1;
        let measure = slash > 0 ? numInt(value.value.slice(slash + 1, slash + 1 + (value.value.length - slash - 1)), -1) : -1;
        if (beat < 0 || measure < 0 || beat > ModelLimits.Rows || measure > ModelLimits.Rows) c.error('AMP7003',
          'The highlight is two numbers with a slash, such as 4/16.', value);
        r.values.push(new SongValue('rows-per-beat', Math.min(ModelLimits.Rows, Math.max(0, beat)), '', value));
        r.values.push(new SongValue('rows-per-measure', Math.min(ModelLimits.Rows, Math.max(0, measure)), '', value));
        continue;
      case 'tempo-mode':
        number = c.choice('The tempo mode', TextWords.Tempos);
        break;
      case 'mix-levels':
        number = c.choice('The mix levels', TextWords.Mixes);
        break;
      case 'resampling':
        number = c.choice('The resampling', TextWords.Resamplings);
        break;
      case 'pitch-law':
        number = c.choice('The pitch law', TextWords.Pitches);
        break;
      case 'ramp':
        number = c.choice('The ramp', TextWords.Ramps);
        break;
      case 'pitch-wheel':
        number = c.int('The pitch wheel', 0, 255, 0);
        break;
      default:
        word = sectionParserJoined(c.swing('The swing'));
        break;
    }

    if (number >= 0) r.values.push(new SongValue(key, number, word, w));
  }
}

// Weights as they are written.
export function sectionParserJoined(weights) {
  let text = '';
  for (let i = 0; i < weights.length; i++) text += (i > 0 ? ',' : '') + numText(weights[i]);
  return text;
}

// The number and the name behind the first word of a statement.
export function sectionParserHeading(c, r, what, from, to) {
  r.at = c.peek;
  r.number = c.int(`The number of the ${what}`, from, to, -1);
  return c.peek.kind === WordKind.Text ? c.take().value : '';
}

export function sectionParserChannel(c, r) {
  let name = sectionParserHeading(c, r, 'channel', 1, ModelLimits.Channels);
  let channel = trackerChannel(name);
  while (!c.done) {
    if (c.takeIf('pan')) {
      if (c.takeIf('surround')) channel = ({ ...channel, surround: true });
      else channel = ({ ...channel, pan: c.int('The pan', 0, 256, 128) });
    } else if (c.takeIf('surround')) channel = ({ ...channel, surround: true });
    else if (c.takeIf('volume')) channel = ({ ...channel, volume: c.int('The volume of a channel', 0, 64, 64) });
    else if (c.takeIf('muted')) channel = ({ ...channel, muted: true });
    else if (c.takeIf('plugin')) channel = ({ ...channel, plugin: c.int('The plugin', 0, ModelLimits.Plugins, 0) });
    else if (c.takeIf('color')) channel = ({ ...channel, color: c.color() });
    else if (c.takeIf('s3m-type')) channel = ({ ...channel, s3mType: (c.int('The S3M type', 0, 255, 255) & 255) });
    else c.unknown('channel');
  }

  r.channel = channel;
}

export function sectionParserSample(c, r) {
  let name = sectionParserHeading(c, r, 'sample', 1, ModelLimits.Samples);
  let t = new SampleText();
  let s = trackerSample({ name });
  let deep = 0;
  while (!c.done) {
    if (c.takeKind(WordKind.Open)) {
      deep++;
    } else if (deep > 0 && c.takeKind(WordKind.Close)) {
      deep--;
    } else if (c.takeIf('file')) {
      t.at = c.peek;
      t.path = c.text('The sample file');
      let wrong = samplePathsWrong(t.path);
      if (wrong.length > 0) c.error('AMP7020', wrong, t.at);
      if (wrong.length > 0) t.path = '';
    } else if (c.takeIf('sha256')) t.hash = c.hash();
    else if (c.takeIf('file-name') || c.takeIf('name')) s = ({ ...s, fileName: c.text('The file name') });
    else if (c.takeIf('opl')) {
      let at = c.peek;
      let bytes = c.hex();
      if (bytes.length === 12 || bytes.length === 24 || bytes.length === 11) {
        s = ({ ...s, encoding: SampleEncoding.Opl, opl: oplPatch([...bytes, ...new Uint8Array(bytes.length === 11 ? 1 : 0)]) });
      } else {
        c.error('AMP7026', `An FM patch is 12 bytes of two hex digits, or 24 for four operators; here are ${bytes.length}.`, at);
      }
    } else if (c.takeIf('external')) s = ({ ...s, externalPath: c.text('The file outside'), missing: true });
    else if (c.takeIf('empty')) t.path = '';
    else if (c.takeIf('missing')) s = ({ ...s, missing: true });
    else if (c.takeIf('stereo')) s = ({ ...s, channels: 2 });
    else if (c.takeIf('bits')) {
      let bits = c.choice('The bits', ['8', '16']);
      t.bits = bits === 0 ? 8 : 16;
      if (s.encoding !== SampleEncoding.Opl) s = ({ ...s, encoding: bits === 0 ? SampleEncoding.Pcm8 : SampleEncoding.Pcm16 });
    } else if (c.takeIf('rate')) {
      s = ({ ...s, c5Rate: c.int('The rate', 1, ModelLimits.Rate, 8363) });
      t.hasRate = true;
    } else if (c.takeIf('transpose')) s = ({ ...s, relativeNote: (c.int('The transpose', -128, 127, 0) << 24 >> 24) });
    else if (c.takeIf('finetune')) s = ({ ...s, finetune: (c.int('The finetune', -128, 127, 0) << 24 >> 24) });
    else if (c.takeIf('volume')) s = ({ ...s, volume: c.int('The volume of a sample', 0, 64, 64) });
    else if (c.takeIf('global')) s = ({ ...s, globalVolume: c.int('The global volume of a sample', 0, 64, 64) });
    else if (c.takeIf('pan')) s = ({ ...s, pan: c.int('The pan', 0, 256, 128) });
    else if (c.takeIf('loop')) {
      s = ({ ...s, loop: sectionParserLoop(c, 'The loop') });
      t.hasLoop = true;
    } else if (c.takeIf('sustain')) {
      s = ({ ...s, sustain: sectionParserLoop(c, 'The sustain loop') });
      t.hasLoop = true;
    } else if (c.takeIf('vibrato')) s = ({ ...s, vibrato: sectionParserVibrato(c) });
    else if (c.takeIf('cues')) {
      let cues = [];
      while (c.peek.kind === WordKind.Word && c.peek.value[0] >= '0'
        && c.peek.value[0] <= '9' && cues.length < 9) cues.push(c.int('A cue point', 0, ModelLimits.Frames, 0));
      s = ({ ...s, cues: [...cues] });
    } else if (c.takeIf('stored')) {
      let storage = Math.max(0, c.choice('The way it is stored', TextWords.Storages));
      let plain = c.takeIf('unsigned'), swapped = c.takeIf('big-endian');
      s = ({ ...s, source: sampleSource(storage, plain, swapped) });
    } else c.unknown('sample');
  }

  t.sample = s;
  r.sample = t;
}

export function sectionParserLoop(c, what) {
  let range = c.range(what, ModelLimits.Frames);
  let pingPong = c.takeIf('ping-pong'), whole = c.takeIf('first-whole');
  return range === null ? null : trackerLoop(range[0], range[1], pingPong ? LoopKind.PingPong : LoopKind.Forward, whole);
}

export function sectionParserVibrato(c) {
  let speed = 0, depth = 0, sweep = 0, wave = 0;
  while (true) {
    if (c.takeIf('speed')) speed = c.int('The speed of the vibrato', 0, 255, 0);
    else if (c.takeIf('depth')) depth = c.int('The depth of the vibrato', 0, 255, 0);
    else if (c.takeIf('sweep')) sweep = c.int('The sweep of the vibrato', 0, 255, 0);
    else if (c.takeIf('wave')) wave = Math.max(0, c.choice('The wave', TextWords.Waves));
    else break;
  }

  return autoVibrato((speed & 255), (depth & 255), (sweep & 255), wave);
}

export function sectionParserSequence(c, r) {
  let name = sectionParserHeading(c, r, 'sequence', 1, ModelLimits.Sequences);
  let orders = [];
  let restart = 0, tempo = 0, speed = 0;
  if (c.open('A sequence')) {
    while (c.inside()) {
      let w = c.peek;
      r.orders.push(w);
      if (c.takeIf('+')) orders.push(TrackerSequenceK.Skip);
      else if (c.takeIf('-')) orders.push(TrackerSequenceK.End);
      else if (c.isNumber) orders.push((c.int('An order', 0, ModelLimits.Patterns - 1, 0) & 65535));
      else c.unknown('sequence');
    }

    if (orders.length > ModelLimits.Orders) {
      c.error('AMP7030', `A sequence has at most ${ModelLimits.Orders} orders; here are ${orders.length}.`, r.at);
    }
  }

  while (!c.done) {
    if (c.takeIf('restart')) restart = c.int('The restart', -1, ModelLimits.Orders, 0);
    else if (c.takeIf('tempo')) tempo = c.tempo('The tempo', 1250000);
    else if (c.takeIf('speed')) speed = c.int('The speed', 1, 255, 6);
    else c.unknown('sequence');
  }

  r.sequence = trackerSequence(name, [...orders], restart, tempo, speed);
}

export function sectionParserTuning(c, r) {
  let name = sectionParserHeading(c, r, 'tuning', 1, ModelLimits.Tunings);
  let kind = 0, first = 0, group = 0, fine = 0;
  let ratio = 0;
  let ratios = [];
  let names = [];
  while (!c.done && c.peek.kind !== WordKind.Open) {
    if (c.takeIf('type')) kind = Math.max(0, c.choice('The type of a tuning', TextWords.Tunings));
    else if (c.takeIf('first')) first = c.int('The first note', -32768, 32767, 0);
    else if (c.takeIf('group')) group = c.int('The group', 0, 32767, 0);
    else if (c.takeIf('ratio')) ratio = Math.fround(c.number('The ratio of a group', 0, 1000000, 2));
    else if (c.takeIf('fine')) fine = c.int('The fine steps', 0, 1000, 0);
    else if (c.takeIf('name')) {
      let note = c.int('The note', -32768, 32767, 0);
      names.push(tuningName(note, c.text('The name of the note')));
    } else c.unknown('tuning');
  }

  if (c.open('A tuning')) {
    while (c.inside()) {
      if (c.peek.kind === WordKind.Text && ratios.length > 0) names.push(tuningName(ratios.length - 1, c.take().value));
      else if (c.isNumber) ratios.push(Math.fround(c.number('A ratio', 0, 1000000, 1)));
      else c.unknown('tuning');
    }
  }

  if (ratios.length > 1024) c.error('AMP7030', `A tuning has at most 1024 ratios; here are ${ratios.length}.`, r.at);
  r.tuning = trackerTuning(name, kind, first, [...ratios], group, ratio, fine, [...ModuleDraft.sortNames(names)]);
}

export function sectionParserPlugin(c, r) {
  let name = sectionParserHeading(c, r, 'plugin', 1, ModelLimits.Plugins);
  let p = trackerPlugin(Math.max(1, r.number), 0, 0, { name });
  if (!c.open('A plugin')) return;
  while (c.inside()) {
    if (c.takeIf('id')) {
      let at = c.peek;
      let magic = numHex(c.take().value), id = numHex(c.take().value);
      if (magic < 0 || id < 0) c.error('AMP7026', 'The id of a plugin is two numbers of 8 hex digits.', at);
      p = ({ ...p, magic: (Math.max(0, magic) >>> 0), id: (Math.max(0, id) >>> 0) });
    } else if (c.takeIf('library')) p = ({ ...p, library: c.text('The library') });
    else if (c.takeIf('to')) {
      p = ({ ...p, output: c.takeIf('master') ? 0 : c.int('The slot it goes to', 0, ModelLimits.Plugins, 0) });
    } else if (c.takeIf('mix')) p = ({ ...p, mixMode: (c.int('The mix mode', 0, 255, 0) & 255) });
    else if (c.takeIf('gain')) p = ({ ...p, gain: (c.int('The gain', 0, 255, 10) & 255) });
    else if (c.takeIf('routing')) p = ({ ...p, routing: (sectionParserRouting(c) & 255) });
    else if (c.takeIf('dry')) p = ({ ...p, dryWet: Math.fround(c.number('The dry part', -1000000, 1000000, 0)) });
    else if (c.takeIf('program')) p = ({ ...p, program: c.int('The program', 0, 999999999, 0) });
    else if (c.takeIf('reserved')) p = ({ ...p, reserved: c.hex() });
    else if (c.takeIf('values')) p = ({ ...p, data: sectionParserValues(c) });
    else if (c.takeIf('data')) {
      if (c.takeIf('file')) r.dataPath = sectionParserDataFile(c);
      else p = ({ ...p, data: c.base64('The data of a plugin') });
    } else c.unknown('plugin');
  }

  r.plugin = p;
}

export function sectionParserDataFile(c) {
  let at = c.peek;
  let path = c.text('The file'), wrong = samplePathsWrong(path);
  if (wrong.length === 0) return path;
  c.error('AMP7020', wrong, at);
  return '';
}

export function sectionParserRouting(c) {
  let bits = 0;
  while (c.peek.kind === WordKind.Word) {
    let bit = TextWords.Routings.indexOf(c.peek.value), number = numInt(c.peek.value, -1);
    if (bit >= 0) bits |= 1 << bit;
    else if (number >= 0 && number < 256) bits |= number;
    else break;
    c.take();
  }

  return bits;
}

// The data of a built-in effect: a zero, then a number of 32 bits for each parameter.
export function sectionParserValues(c) {
  let data = [0, 0, 0, 0];
  while (c.peek.kind === WordKind.Word && !Number.isNaN(numParse(c.peek.value))) {
    let bits = singleToInt32Bits(Math.fround(c.number('A value', -1000000, 1000000, 0)));
    for (let i = 0; i < 4; i++) data.push(((bits >> (i * 8)) & 255));
  }

  return Uint8Array.from(data);
}

export function sectionParserMacros(c, r) {
  let standard = ModuleFacts.Macros;
  let global = [...standard.global], parametered = [...standard.parametered], single = [...standard.fixed];
  if (!c.open('The macros')) return;
  while (c.inside()) {
    if (c.takeIf('global')) {
      let which = c.choice('The macro', TextWords.Globals);
      let text = c.text('The macro');
      if (which >= 0) global[which] = text;
    } else if (c.takeIf('sfx') || c.peek.value === 'zxx') {
      let sfx = c.peek.kind !== WordKind.Word || c.peek.value !== 'zxx';
      if (!sfx) c.take();
      let w = c.take();
      let n = numHex(w.value);
      let text = c.text('The macro');
      if (sfx && n >= 0 && n < 16) parametered[n] = text;
      else if (!sfx && n >= 128 && n < 256) single[n - 128] = text;
      else {
        c.error('AMP7003', sfx ? 'The number of an sfx macro is 0 to F.' : 'The number of a zxx macro is 80 to FF.', w);
      }
    } else c.unknown('macros');
  }

  r.macros = trackerMidiMacros([...global], [...parametered], [...single]);
}

export function sectionParserChunk(c, r) {
  let id = c.text('The name of the part');
  let place = 0, order = 0;
  let data = false;
  while (!c.done && !data) {
    if (c.takeIf('at')) place = Math.max(0, c.choice('The place', TextWords.Places));
    else if (c.takeIf('order')) order = c.int('The order', 0, 999999, 0);
    else if (c.takeIf('file')) {
      r.dataPath = sectionParserDataFile(c);
      data = true;
    } else if (c.peek.kind === WordKind.Open) {
      r.data = c.base64('A part of a file');
      data = true;
    } else c.unknown('chunk');
  }

  r.extra = trackerExtra(id, place, order, r.data);
}

export function sectionParserRawPeriods(c, r) {
  r.at = c.peek;
  r.number = c.int('The pattern', 0, ModelLimits.Patterns - 1, -1);
  if (!c.open('The raw periods')) return;
  while (c.inside()) {
    let w = c.take();
    let colon = w.value.indexOf(':');
    let row = colon > 0 ? numInt(w.value.slice(0, colon), -1) : -1, channel = colon > 0 ? numInt(w.value.slice(colon + 1,
      colon + 1 + (w.value.length - colon - 1)), -1) : -1;
    let equals = c.takeKind(WordKind.Equals);
    let value = equals ? numInt(c.take().value, -1) : -1;
    if (row >= 0 && row < 64 && channel >= 1 && channel <= ModelLimits.Channels
      && value >= 0 && value < 4096) r.periods.push(rawPeriod(Math.max(0, r.number), row, channel, value));
    else {
      c.error('AMP7003', 'A raw period is row:channel=value with a value below 4096, such as 0:1=429.', w);
    }
  }
}
