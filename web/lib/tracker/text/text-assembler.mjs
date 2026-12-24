// The twin of src/Ample.Tracker/Text/TextAssembler.cs: the same names, the same order of work, the same bits.
import { addTo, checkToken } from '../base.mjs';
import { FormatRules } from '../formats/format-rules.mjs';
import { ModuleDraft } from '../formats/module-draft.mjs';
import { numParse, numShortest, numText } from '../foundations/num.mjs';
import { emptyCell } from '../model/cell.mjs';
import { TrackerFormat, TrackerPlaceK, TrackerSeverity, trackerIssue, trackerPlace } from '../model/enums.mjs';
import { TrackerInstrumentK, TuningKind, trackerTuning } from '../model/instrument.mjs';
import { modelLimitsOver } from '../model/limits.mjs';
import { ModuleFacts, trackerModule } from '../model/module.mjs';
import { TrackerSequenceK, trackerChannel, trackerPattern, trackerSequence } from '../model/pattern.mjs';
import { PitchLaw } from '../model/profile.mjs';
import { profilesDefaultName, profilesNames, profilesOf, profilesWith } from '../model/profiles.mjs';
import { TrackerSampleK } from '../model/sample.mjs';
import { TrackerText } from './options.mjs';
import { sampleLoaderLoad } from './sample-loader.mjs';
import { WordCursor } from './word-cursor.mjs';

// Makes a module of the statements of a text.
export class TextAssembler {
  static once = ['tracker', 'title', 'artist', 'made-with', 'origin', 'format', 'profile', 'message', 'macros', 'midi-map', 'history'];
  sections = null;
  format = 0;
  samplesField = null;
  limits = null;
  issues = null;
  rules = null;
  seen = new Set();
  patterns = [];
  channels = [];
  sampleSections = [];
  instruments = [];
  sequencesField = [];
  tunings = [];
  pluginsField = [];
  extras = [];
  periods = [];
  profile = null;
  speed = 6;
  tempo = 1250000;
  title = '';
  artist = '';
  message = '';
  madeWith = '';
  savedWith = '';
  macros = ModuleFacts.Macros;
  midiMap = Uint8Array.of();
  history = [];
  origin = null;

  // Makes it for the statements of a text.
  constructor(sections, format, samples, limits, issues) {
    this.sections = sections;
    this.format = format;
    this.samplesField = samples;
    this.limits = limits;
    this.issues = issues;
    this.rules = FormatRules.of(format);
    this.profile = profilesOf(profilesDefaultName(format));
  }

  // An issue of a statement with its place in the whole text.
  pass(s, i) {
    let right = i.place.line === 0 ? s.indent : 0;
    this.issues.put(({ ...i, place: ({ ...i.place, line: i.place.line + s.line, column: i.place.column + right,
      endColumn: i.place.endColumn + right }) }));
  }

  put(s, code, severity, what, at, fix = null) {
    let place = at === null ? WordCursor.placeOf(s.text, 0, s.keyword.length) : WordCursor.placeOf(s.text, at.start, at.end);
    this.pass(s, trackerIssue(code, severity, what, place, fix));
  }

  // The module.
  make(token) {
    this.version();
    for (const s of this.sections) {
      if (s.keyword === 'profile' && s.result.number >= 0) {
        this.profile = ({ ...profilesOf(profilesNames()[s.result.number]), format: this.format });
      }
    }

    for (const s of this.sections) {
      for (const i of s.result.issues) this.pass(s, i);
      if (this.twice(s)) continue;
      this.take(s, s.result);
    }

    return this.build(token);
  }

  version() {
    if (this.sections.length === 0 || this.sections[0].keyword !== 'tracker') {
      let first = trackerPlace(this.sections.length === 0 ? 1 : this.sections[0].line, 1, 2);
      this.issues.error('AMP7001', 'The first line of a tracker text is: tracker 1', first, 'write tracker 1 as the first line');
      return;
    }

    let version = this.sections[0].result.number;
    let wrong = version > TrackerText.Version
      ? `This text is version ${version}, made by a newer AMPLE; this one reads version ${TrackerText.Version}.`
      : `There is no version ${version} of the tracker text; it is tracker 1.`;
    if (version > TrackerText.Version || version < 1) {
      this.put(this.sections[0], 'AMP7002', TrackerSeverity.Error, wrong, this.sections[0].result.at);
    }
  }

  // Whether a statement is there for the second time.
  twice(s) {
    let numbered = s.keyword === 'pattern' || s.keyword === 'channel'
      || s.keyword === 'sample' || s.keyword === 'instrument'
      || s.keyword === 'sequence' || s.keyword === 'tuning' || s.keyword === 'plugin' || s.keyword === 'raw-periods';
    if (!numbered && TextAssembler.once.indexOf(s.keyword) < 0) return false;
    let name = numbered ? `${s.keyword} ${s.result.number}` : s.keyword;
    if (numbered && s.result.number < 0) return true;
    if (addTo(this.seen, name)) return false;
    this.put(s, 'AMP7006', TrackerSeverity.Error, `${name} is there twice; the first one counts.`, s.result.at);
    return true;
  }

  take(s, r) {
    switch (r.kind) {
      case 'title':
        this.title = r.text;
        break;
      case 'artist':
        this.artist = r.text;
        break;
      case 'made-with':
        this.madeWith = r.text;
        this.savedWith = r.second;
        break;
      case 'origin':
        this.origin = r.origin;
        break;
      case 'message':
        this.message = r.lines.join('\n');
        break;
      case 'history':
        this.history = r.lines;
        break;
      case 'midi-map':
        this.midiMap = r.data;
        break;
      case 'macros':
        this.macros = r.macros ?? this.macros;
        break;
      case 'profile':
        for (const v of r.values) this.profile = profilesWith(this.profile, (v.number | 0), v.key === '+');
        break;
      case 'flags':
        for (const v of r.values) this.flag(s, v);
        break;
      case 'song':
        for (const v of r.values) this.song(s, v);
        break;
      case 'pattern':
        if (r.pattern !== null) this.patterns.push(s);
        break;
      case 'channel':
        this.channels.push(s);
        break;
      case 'sample':
        this.sampleSections.push(s);
        break;
      case 'instrument':
        this.instruments.push(s);
        break;
      case 'sequence':
        this.sequencesField.push(s);
        break;
      case 'tuning':
        this.tunings.push(s);
        break;
      case 'plugin':
        if (r.plugin !== null) this.pluginsField.push(s);
        break;
      case 'chunk':
        this.extras.push(({ ...r.extra, data: this.bytes(s, r) }));
        break;
      case 'raw-periods':
        for (const p of r.periods) this.periods.push(p);
        break;
      default:
        break;
    }
  }

  // The bytes of a part, from the text or from its file.
  bytes(s, r) {
    if (r.dataPath.length === 0) return r.data;
    let file = this.samplesField(r.dataPath);
    if (file !== null) return file.wav.slice();
    this.put(s, 'AMP7021', TrackerSeverity.Error, `The file ${r.dataPath} is not there.`, null, 'put the file back');
    return Uint8Array.of();
  }

  flag(s, v) {
    let on = v.number !== 0;
    if (!addTo(this.seen, 'flag ' + v.key)) this.put(s, 'AMP7006', TrackerSeverity.Error, `The flag ${v.key} is there twice.`, v.at);
    switch (v.key) {
      case 'stereo':
        this.profile = ({ ...this.profile, stereo: on });
        break;
      case 'linear-slides':
        let xm = this.format === TrackerFormat.Xm;
        this.profile = ({ ...this.profile, pitch: on ? (xm ? PitchLaw.Ft2Linear
          : PitchLaw.ItLinear) : (xm ? PitchLaw.Ft2Amiga : PitchLaw.ItPeriods) });
        break;
      case 'amiga-limits':
        this.profile = ({ ...this.profile, amigaLimits: on });
        break;
      case 'fast-volume-slides':
        this.profile = ({ ...this.profile, fastVolumeSlides: on });
        break;
      case 'old-effects':
        this.profile = ({ ...this.profile, oldEffects: on });
        break;
      case 'compatible-gxx':
        this.profile = ({ ...this.profile, compatibleGxx: on });
        break;
      case 'extended-filter':
        this.profile = ({ ...this.profile, extendedFilterRange: on });
        break;
      case 'vblank':
        this.profile = ({ ...this.profile, vBlank: on });
        break;
      case 'instruments':
        this.profile = ({ ...this.profile, instrumentMode: on });
        break;
      default:
        this.profile = ({ ...this.profile, playZeroVolume: on });
        break;
    }
  }

  song(s, v) {
    let key = v.key === 'sample-gain' ? 'mix' : v.key;
    let n = (v.number | 0);
    if (!addTo(this.seen, 'song ' + key)) {
      this.put(s, 'AMP7006', TrackerSeverity.Error, `${key} is there twice; the last one counts.`, v.at);
    }
    switch (key) {
      case 'speed':
        this.speed = n;
        break;
      case 'tempo':
        this.tempo = n;
        if (n < this.rules.lowTempo * 10000 || n > this.rules.highTempo * 10000 || (n % 10000 !== 0 && this.format < TrackerFormat.Xm)) {
          let range = `${this.rules.name} files hold whole tempos from ${this.rules.lowTempo} to ${this.rules.highTempo}`;
          this.put(s, 'AMP7004', TrackerSeverity.Warning, `${range}; AMPLE plays ${numShortest(n / 10000.0)}, an export changes it.`,
            v.at);
        }

        break;
      case 'volume':
        this.profile = ({ ...this.profile, globalVolume: n });
        break;
      case 'mix':
        this.profile = ({ ...this.profile, samplePreAmp: n });
        break;
      case 'synth-gain':
        this.profile = ({ ...this.profile, synthPreAmp: n });
        break;
      case 'separation':
        this.profile = ({ ...this.profile, panSeparation: n });
        break;
      case 'rows-per-beat':
        this.profile = ({ ...this.profile, rowsPerBeat: n });
        break;
      case 'rows-per-measure':
        this.profile = ({ ...this.profile, rowsPerMeasure: n });
        break;
      case 'tempo-mode':
        this.profile = ({ ...this.profile, tempo: n });
        break;
      case 'mix-levels':
        this.profile = ({ ...this.profile, mix: n });
        break;
      case 'resampling':
        this.profile = ({ ...this.profile, resampling: n });
        break;
      case 'pitch-law':
        this.profile = ({ ...this.profile, pitch: n });
        break;
      case 'ramp':
        this.profile = ({ ...this.profile, ramp: n });
        break;
      case 'pitch-wheel':
        this.profile = ({ ...this.profile, pitchWheelDepth: n });
        break;
      default:
        this.profile = ({ ...this.profile, swing: [...TextAssembler.weights(v.word)] });
        break;
    }
  }

  static weights(text) {
    if (text.length === 0) return Uint32Array.of();
    let parts = text.split(',');
    let weights = new Uint32Array(parts.length);
    for (let i = 0; i < parts.length; i++) weights[i] = (numParse(parts[i]) >>> 0);
    return weights;
  }

  static highest(of) {
    let most = 0;
    for (const s of of) most = Math.max(most, s.result.number);
    return most;
  }

  over(sentence) {
    if (sentence !== null) this.issues.error('AMP7030', sentence, TrackerPlaceK.None);
  }

  build(token) {
    let width = Math.max(1, TextAssembler.highest(this.channels)), rows = 0,
      count = this.patterns.length === 0 ? 0 : TextAssembler.highest(this.patterns) + 1;
    for (const s of this.patterns) {
      width = Math.max(width, s.result.pattern.channels);
      rows += s.result.pattern.rows;
    }

    let over = modelLimitsOver(count, 0, width, 0, 0, (rows + (count - this.patterns.length) * 64) * width, 0, this.limits);
    this.over(over);
    let grids = new Array(over === null ? count : 0).fill(null);
    for (const s of this.patterns) {
      let r = s.result;
      if (over !== null) break;
      if (r.wide === null || r.wide.channels !== width) r.wide = ModuleDraft.widen(r.pattern, width);
      grids[r.number] = r.wide;
      if (r.pattern.rows < this.rules.lowRows || r.pattern.rows > this.rules.highRows) {
        let most = this.rules.lowRows === this.rules.highRows
          ? `${this.rules.lowRows}` : `${this.rules.lowRows} to ${this.rules.highRows}`;
        this.put(s, 'AMP7004', TrackerSeverity.Warning,
          `${this.rules.name} patterns have ${most} rows, not ${r.pattern.rows}: it plays, an export has to change it.`, r.at);
      }
    }

    for (let i = 0; i < grids.length; i++) {
      grids[i] ??= trackerPattern(64, width, [...new Array(64 * width).fill(emptyCell)], { exists: false });
    }
    if (width > this.rules.channels) {
      this.issues.warn('AMP7004', `${width} channels are more than a ${this.rules.name} file has (${this.rules.channels}).`,
        TrackerPlaceK.None);
    }
    if (count > this.rules.patterns) {
      this.issues.warn('AMP7004', `${count} patterns are more than a ${this.rules.name} file has (${this.rules.patterns}).`,
        TrackerPlaceK.None);
    }
    let strips = new Array(width).fill(null);
    for (let i = 0; i < width; i++) strips[i] = trackerChannel();
    for (const s of this.channels) strips[s.result.number - 1] = s.result.channel;
    let sounds = this.samples(token);
    let played = new Array(TextAssembler.highest(this.instruments)).fill(null);
    for (let i = 0; i < played.length; i++) played[i] = TrackerInstrumentK.Empty;
    for (const s of this.instruments) played[s.result.number - 1] = s.result.instrument;
    if (this.instruments.length > 0 && !this.profile.instrumentMode && (this.rules.format === TrackerFormat.It || this.rules.format === TrackerFormat.Mptm)) {
      this.put(this.instruments[0], 'AMP7031', TrackerSeverity.Warning,
        'Without "flags instruments" the numbers in the patterns are samples, and no instrument is used.', null, 'flags instruments');
    }

    let scales = new Array(TextAssembler.highest(this.tunings)).fill(null);
    for (let i = 0; i < scales.length; i++) scales[i] = trackerTuning('', TuningKind.General, 0, [], 0, 0, 0, []);
    for (const s of this.tunings) scales[s.result.number - 1] = s.result.tuning;
    this.uses(played.length, sounds.length);
    return trackerModule({ title: this.title, artist: this.artist, message: this.message, madeWith: this.madeWith,
      savedWith: this.savedWith, profile: this.profile, channels: [...strips], samples: [...sounds], instruments: [...played],
      patterns: [...grids], sequences: [...this.sequences(grids)], plugins: [...this.plugins()], tunings: [...scales],
      macros: this.macros, rawPeriods: [...this.periods], midiMappings: this.midiMap, editHistory: [...this.history],
      extras: [...this.extras], provenance: this.origin });
  }

  samples(token) {
    let sounds = new Array(TextAssembler.highest(this.sampleSections)).fill(null);
    for (let i = 0; i < sounds.length; i++) sounds[i] = TrackerSampleK.Empty;
    let bytes = 0;
    for (const s of this.sampleSections) {
      checkToken(token);
      let t = s.result.sample;
      let sound = sampleLoaderLoad(s.text, t, this.samplesField);
      for (const i of t.issues) this.pass(s, i);
      bytes += sound.data.length * 2;
      if (bytes > this.limits.maxSampleBytes) {
        this.over(modelLimitsOver(0, 0, 0, 0, 0, 0, bytes, this.limits));
        break;
      }

      sounds[s.result.number - 1] = sound;
    }

    if (sounds.length > this.rules.samples) {
      this.issues.warn('AMP7004', `${sounds.length} samples are more than a ${this.rules.name} file has (${this.rules.samples}).`,
        TrackerPlaceK.None);
    }
    return sounds;
  }

  plugins() {
    let slots = [];
    for (const s of this.pluginsField) {
      let p = s.result.plugin;
      if (s.result.dataPath.length > 0) p = ({ ...p, data: this.bytes(s, s.result) });
      let at = slots.length;
      while (at > 0 && slots[at - 1].slot > p.slot) at--;
      slots.splice(at, 0, p);
    }

    return slots;
  }

  sequences(grids) {
    let made = [];
    for (let i = 0; i < TextAssembler.highest(this.sequencesField); i++) made.push(trackerSequence('', [], 0, this.tempo, this.speed));
    for (const s of this.sequencesField) {
      let r = s.result;
      let q = r.sequence;
      made[r.number - 1] = ({ ...q, tempo: q.tempo === 0 ? this.tempo : q.tempo, speed: q.speed === 0 ? this.speed : q.speed });
      for (let i = 0; i < q.orders.length; i++) {
        if (q.orders[i] >= TrackerSequenceK.Skip || q.orders[i] < grids.length) continue;
        this.put(s, 'AMP7013', TrackerSeverity.Warning,
          `There is no pattern ${q.orders[i]}: this order plays as 64 empty rows or is passed over, as the format does it.`, r.orders[i]);
      }
    }

    if (made.length > 0) return made;

    // A text without a sequence plays its patterns by number.
    let orders = [];
    for (let i = 0; i < grids.length; i++) {
      if (grids[i].exists) orders.push((i & 65535));
    }

    made.push(trackerSequence('', [...orders], 0, this.tempo, this.speed));
    return made;
  }

  // Numbers without a definition, each once.
  uses(instrumentCount, sampleCount) {
    let byInstrument = this.profile.instrumentMode && instrumentCount > 0;
    let most = byInstrument ? instrumentCount : sampleCount;
    for (const s of this.patterns) {
      for (const v of s.result.uses) {
        if (v.number <= most || !addTo(this.seen, 'use ' + numText((Math.trunc(v.number) + 0)))) continue;
        this.put(s, 'AMP7014', TrackerSeverity.Warning,
          `There is no ${(byInstrument ? 'instrument' : 'sample')} ${numText((Math.trunc(v.number) + 0))}: its notes are silent.`, v.at);
      }
    }

    for (const s of this.instruments) {
      for (const v of s.result.uses) {
        if (v.number > sampleCount) {
          this.put(s, 'AMP7014', TrackerSeverity.Warning,
            `There is no sample ${numText((Math.trunc(v.number) + 0))}: these keys are silent.`, v.at);
        }
      }
    }
  }
}
