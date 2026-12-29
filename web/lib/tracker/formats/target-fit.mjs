// After OpenMPT soundlib/Load_xm.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
// The twin of src/Ample.Tracker/Formats/TargetFit.cs: the same names, the same order of work, the same bits.
import { checkToken, same } from '../base.mjs';
import { cellBytesBack, cellBytesOf, cellBytesTidy } from './cell-bytes.mjs';
import { fitTextField, fitTextMessage, fitTextPageOf, fitTextUnicode } from './fit-text.mjs';
import { FlavourRules } from './flavour-rules.mjs';
import { FormatConversion } from './format-conversion.mjs';
import { FormatRules } from './format-rules.mjs';
import { InstrumentFit } from './instrument-fit.mjs';
import { itHistoryBack } from './it-history.mjs';
import { modReaderGain, modReaderNoteOf, modReaderPeriodOf } from './mod-reader.mjs';
import { ModFacts, modRulesIsByScreen, modRulesMark, modRulesMean, modRulesOf, modRulesRestart } from './mod-rules.mjs';
import { ModuleDraft } from './module-draft.mjs';
import { OrderFit } from './order-fit.mjs';
import { profileFitHasMacroEffects, profileFitModName, profileFitOf, profileFitTell } from './profile-fit.mjs';
import { s3mPanNearest } from './s3m-pan.mjs';
import { rateFitRun } from './rate-fit.mjs';
import { SampleFit } from './sample-fit.mjs';
import { CodePage, textCodecDecode, textCodecEncode } from './text-codec.mjs';
import { writerMarkIsNeeded } from './writer-mark.mjs';
import { numFixed, numText } from '../foundations/num.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerCell, trackerNoteIsNote, trackerNoteIsParameter } from '../model/cell.mjs';
import { TrackerFormat, TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { tuningName } from '../model/instrument.mjs';
import { ModelLimits, TrackerLimitsK } from '../model/limits.mjs';
import { ModuleFacts } from '../model/module.mjs';
import { trackerChannel, trackerPattern } from '../model/pattern.mjs';
import { ExtraPlace, trackerMidiMacros } from '../model/plugin.mjs';
import { TempoMode } from '../model/profile.mjs';
import { profilesOf, profilesStoredBits, profilesWith } from '../model/profiles.mjs';
import { Quirk } from '../model/quirk.mjs';
import { trackerSample } from '../model/sample.mjs';
import { trackerPlayOptions } from '../playing/options.mjs';
import { TrackerPlayer } from '../playing/player.mjs';
import { tuningRatiosFromLowest } from '../playing/tuning-ratios.mjs';

// A module that fits a flavour, and what a writer cannot see in it.
export class FittedModule {
  // The module.
  module = null;
  // For XM: how many of the samples, in their order, belong to each instrument.
  owned = null;

  // Makes it.
  constructor(module, owned) {
    this.module = module;
    this.owned = owned;
  }
}

// Makes of a module exactly what a file of a flavour will hold, and lists everything that this changes. The writers write the result
// without another decision, and a reader gives it back.
export class TargetFit {
  static mostText = 65000;
  source = null;
  m = null;
  rules = null;
  losses = null;
  token = null;
  d = null;
  name = null;
  own = false;
  isIt = false;
  page = 0;
  tempoFactor = 1;
  wanted = null;

  constructor(source, converted, rules, losses, token) {
    this.source = source;
    this.m = converted;
    this.rules = rules;
    this.losses = losses;
    this.token = token;
    this.name = FormatRules.of(rules.format).name;
    this.own = source.profile.format === rules.format;
    this.isIt = rules.format === TrackerFormat.It || rules.format === TrackerFormat.Mptm;
    this.page = fitTextPageOf(rules, this.m.profile);
    this.wanted = this.m.profile;
    this.d = Object.assign(new ModuleDraft(this.m.profile), { madeWith: this.m.madeWith, savedWith: this.m.savedWith });
    this.d.channels.push(...this.m.channels);
    this.d.patterns.push(...this.m.patterns);
  }

  // Fits a module.
  static fit(source, converted, rules, sequence, losses, token) { return new TargetFit(source, converted, rules, losses,
    token).run(sequence); }

  get dialect() { return `${this.name} (${this.rules.flavour})`; }

  static get song() { return TrackerPlaceK.None; }

  run(sequence) {
    this.sequences(sequence);
    this.texts();
    this.parts();
    this.width();
    this.modStart();
    this.samples();
    this.instruments();
    checkToken(this.token);
    if (this.rules.format === TrackerFormat.S3m) rateFitRun(this.d, this.losses);
    this.cells();
    if (this.rules.format === TrackerFormat.S3m) this.mixedChannels();
    this.patternSettings();
    if (this.rules.format !== TrackerFormat.Mptm) this.orders(sequence);
    this.modEnd();
    if (this.rules.format !== TrackerFormat.Mod) this.keep(profileFitOf(this.d.profile, this.rules));
    this.strips();
    this.limits();
    this.extras();
    return new FittedModule(({ ...this.d.build(), rawPeriods: [...this.periods()] }), [...this.d.owned]);
  }

  keep(next) {
    profileFitTell(this.d.profile, next, this.dialect, this.m, this.losses);
    this.d.profile = next;
  }

  // A MOD has no name of its rules: the mark that its channels give says which they are. What the samples need of them is asked first.
  modStart() {
    if (this.rules.format !== TrackerFormat.Mod) return;
    this.wanted = this.d.profile;
    let next = profileFitModName(this.wanted.name, this.d.channels.length, this.d.patterns.length);
    let made = ({ ...profilesOf(next), samplePreAmp: modReaderGain(this.d.channels.length) });
    this.d.profile = profilesWith(made, Quirk.ModOneShotLoops,
      next === 'protracker-2.3' && this.wanted.quirks.bits[Quirk.ModOneShotLoops] !== 0);
  }

  // With the cells and the samples as they will stand in the file, the rules are those that a reader finds in them.
  modEnd() {
    if (this.rules.format !== TrackerFormat.Mod) return;
    let channels = this.d.channels.length;
    let next = this.d.profile.name, mark = modRulesMark(next, channels, this.d.patterns.length);
    let first = this.d.profile.quirks.bits[Quirk.ModOneShotLoops] !== 0;
    let facts = this.facts(mark);
    if (facts.sevenBit) {
      // players double a pan that never goes past the middle; the short form of the effect they leave alone
      this.shortPans();
      facts = this.facts(mark);
    }

    let changed = modRulesMean(this.d.patterns, next, mark, facts);
    if (changed !== null) {
      let what = next === 'startrekker' ? 'Extended effects and tempos: StarTrekker does not have them.'
        : 'Pattern breaks to another row than the first: in a file with so few kinds of effects players take them for those of NoiseTracker.';
      this.losses.add(what, changed, true);
      facts = this.facts(mark);
    }

    if (modRulesIsByScreen(mark, facts, this.d.patterns, this.d.orders)) next = 'protracker-vblank';
    let made = modRulesOf(next, mark, channels, modRulesRestart(this.d.restart, channels, first), facts);
    this.d.profile = this.wanted;
    this.keep(made);
    if (first && !(made.quirks.bits[Quirk.ModOneShotLoops] !== 0)) this.samples();
  }

  facts(mark) {
    let facts = new ModFacts();
    facts.cells(this.d.patterns, mark === 'FLT8');
    for (const s of this.d.samples) facts.sample(Math.trunc(s.frames / 2), 1, s.volume);
    return facts;
  }

  shortPans() {
    for (let n = 0; n < this.d.patterns.length; n++) {
      let p = this.d.patterns[n];
      let cells = [...p.cells];
      for (let i = 0; i < cells.length; i++) {
        if (cells[i].effect !== TrackerEffect.Panning8) continue;
        cells[i] = ({ ...cells[i], effect: TrackerEffect.ModExtended, param: ((0x80 | Math.min(15,
          Math.trunc((cells[i].param + 8) / 17))) & 65535) });
        this.losses.add('Pans that never go right of the middle are written in 16 steps: players take the fine ones for those of an old program and double them.',
          trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, n, Math.trunc(i / p.channels),
          i % p.channels + 1), true);
      }

      this.d.patterns[n] = ({ ...p, cells: [...cells] });
    }
  }

  // ---- Sequences and the start of the song ----

  sequences(sequence) {
    if (this.rules.format === TrackerFormat.Mptm) {
      for (let i = 0; i < this.m.sequences.length; i++) {
        let s = this.m.sequences[i];
        let place = trackerPlace(undefined, undefined, undefined, undefined, undefined, i);
        if (s.orders.length > this.rules.orders) {
          this.losses.refuse(`Sequence ${i} has ${s.orders.length} orders; ${this.name} holds at most ${this.rules.orders}.`, place);
        }
        let kept = fitTextUnicode(s.name, 4096);
        if (kept !== s.name) {
          this.losses.add('Names that are too long or have letters that the format does not know are cut or get question marks.', place,
            false);
        }
        this.d.sequences.push(({ ...s, name: kept, restart: s.restart < s.orders.length ? s.restart : 0, speed: Math.min(255,
          Math.max(1, s.speed)) }));
      }

      if (this.d.sequences.length > ModelLimits.Sequences) {
        this.losses.refuse(`${this.d.sequences.length} sequences are more than ${this.name} holds: at most ${ModelLimits.Sequences}.`,
          TargetFit.song);
      }
      return;
    }

    if (sequence < 0 || sequence >= Math.max(1, this.m.sequences.length)) {
      this.losses.refuse(`The song has no sequence ${sequence}.`, trackerPlace(undefined, undefined, undefined, undefined, undefined,
        sequence));
      return;
    }

    if (this.m.sequences.length === 0) return;
    for (let i = 0; i < this.m.sequences.length; i++) {
      if (i !== sequence) {
        this.losses.add(`Other sequences: ${this.name} holds one song. Each of them can be written to a file of its own.`,
          trackerPlace(undefined, undefined, undefined, undefined, undefined, i), false);
      }
    }

    let chosen = this.m.sequences[sequence];
    if (chosen.name.length > 0) {
      this.losses.add(`The name of a sequence: ${this.name} does not have it.`, trackerPlace(undefined, undefined, undefined, undefined,
        undefined, sequence), false);
    }
    this.d.orders.push(...chosen.orders);
    this.d.restart = chosen.restart;
    this.d.speed = chosen.speed;
    this.d.tempo = chosen.tempo;
    this.clock(sequence);
  }

  // The speed and the tempo in the numbers that the head of the file, or an effect, can have.
  clock(sequence) {
    let p = this.m.profile;
    let tempo = this.d.tempo / 10000.0;
    if (!this.rules.extended && p.tempo !== TempoMode.Classic) {
      let beat = p.rowsPerBeat === 0 ? 4 : p.rowsPerBeat;
      this.tempoFactor = p.tempo === TempoMode.Alternative ? 2.5 : this.d.speed * beat / 24.0;
      tempo *= this.tempoFactor;
      let way = p.tempo === TempoMode.Alternative ? 'alternative' : 'modern';
      this.losses.song(`The ${way} way to count the tempo: ${this.dialect} has the old one only, so the tempos are worked out for the speed at the start.`,
        true);
    }

    if (!this.rules.extended && p.swing.length > 0) {
      this.losses.song(`The swing of the rows: ${this.dialect} does not have it, so all rows are as long.`, true);
    }

    if (this.rules.extended && p.swing.length > 0 && Math.max(1, p.rowsPerBeat) % p.swing.length !== 0) {
      this.losses.song(`The swing of the rows: ${this.dialect} has one weight for each row of a beat, so the pattern of the weights starts again at every beat.`,
        true);
    }

    let most = (this.rules.format === TrackerFormat.S3m ? 254
      : this.rules.format === TrackerFormat.Mod ? 31 : this.rules.format === TrackerFormat.Xm ? (this.own ? 255 : 31) : 255);
    let speed = Math.min(most, Math.max(1, this.d.speed));
    if (speed !== this.d.speed) {
      this.losses.song(`The speed ${this.d.speed} becomes ${speed}: ${this.name} has 1 to ${most}.`, true);
    }
    this.d.speed = speed;
    let low = this.rules.extended ? 1 : this.rules.format === TrackerFormat.S3m ? 33 : this.rules.format === TrackerFormat.It ? 31 : 32;
    let high = this.rules.extended || this.rules.format === TrackerFormat.Xm ? 1000 : 255;
    let nearest = this.rules.extended ? Math.floor(tempo * 10000 + 0.5) / 10000 : Math.floor(tempo + 0.5), written = Math.min(high,
      Math.max(low, nearest));
    this.d.tempo = (Math.floor(written * 10000 + 0.5) | 0);
    if (written === tempo) return;
    let drift = this.drift(sequence, tempo, written);
    let has = `${this.dialect} has whole numbers from ${low} to ${high}`;
    this.losses.song(`The tempo ${numFixed(tempo, 4)} becomes ${numText((Math.trunc(written) + 0))}: ${has}. The song gets ${drift} ms longer or shorter.`,
      true);
  }

  // How much the length of the song changes when all of it goes at another tempo.
  drift(sequence, before, after) {
    let plan = TrackerPlayer.prepare(this.source, trackerPlayOptions({ sequence }), TrackerLimitsK.Default, this.token);
    return (Math.trunc(Math.floor(Math.abs(plan.songFrames / 44.1 * (before / after - 1)) + 0.5)) + 0);
  }

  orders(sequence) {
    let fit = new OrderFit(this.rules, this.d, this.source.profile.format === TrackerFormat.Mod
      || this.source.profile.format === TrackerFormat.S3m, this.losses);
    fit.run();
    if (this.rules.format === TrackerFormat.S3m || (this.rules.format === TrackerFormat.It && !this.rules.extended)) fit.writeRestart();
    if (this.rules.format === TrackerFormat.Mod && this.d.restart === 120 && this.d.channels.length === 4) {
      this.losses.song('The song starts again at order 120, which means the start in a MOD.', true);
      this.d.restart = 0;
    }

    if (this.rules.format === TrackerFormat.Mod) {
      if (this.d.speed !== 6 && !fit.writeStart(TrackerEffect.Speed, this.d.speed)) this.noStart('speed', sequence);
      if (this.d.tempo !== 1250000 && !fit.writeStart(TrackerEffect.Tempo, Math.trunc(this.d.tempo / 10000))) this.noStart('tempo',
        sequence);
      this.d.speed = 6;
      this.d.tempo = 1250000;
    }

    if (this.rules.format !== TrackerFormat.Xm || this.rules.extended || this.d.profile.globalVolume === 256) return;
    if (this.d.profile.globalVolume % 4 !== 0) {
      this.losses.song(`The global volume at the start is rounded to the 65 steps of ${this.name}.`, true);
    }
    if (!fit.writeStart(TrackerEffect.GlobalVolume, Math.min(64,
      Math.trunc((this.d.profile.globalVolume + 2) / 4)))) this.noStart('global volume', sequence);
    this.d.profile = ({ ...this.d.profile, globalVolume: 256 });
  }

  noStart(what,
    sequence) { this.losses.add(`The ${what} at the start: ${this.dialect} has it as an effect only, and the first row has no free place for it.`,
    trackerPlace(undefined, undefined, undefined, undefined, undefined, sequence, 0, undefined, 0), true); }

  // ---- Texts and the parts of the song ----

  texts() {
    let length = (this.rules.format === TrackerFormat.S3m ? 28
      : this.rules.format === TrackerFormat.It || this.rules.format === TrackerFormat.Mptm ? 26 : 20);
    this.d.title = fitTextField(this.m.title, length, this.page, this.losses, trackerPlace(undefined, undefined, undefined, undefined,
      undefined, undefined, undefined, undefined, undefined, undefined, 'title'));
    if (this.rules.extended) this.d.artist = fitTextUnicode(this.m.artist, TargetFit.mostText);
    else if (this.m.artist.length > 0) this.losses.song(`The name of the artist: ${this.dialect} does not have it.`, false);
    if (this.isIt || this.rules.extended) {
      this.d.message = fitTextMessage(this.m.message, this.page, TargetFit.mostText, this.losses);
    } else if (this.m.message.length > 0) this.losses.song(`The message of the song: ${this.dialect} does not have it.`, false);
    if (this.isIt) this.d.editHistory.push(...this.history());
    else if (this.m.editHistory.length > 0) this.losses.song(`The edit history: ${this.name} does not have it.`, false);
  }

  history() {
    let kept = [];
    for (const line of this.m.editHistory) {
      let back = itHistoryBack(line);
      if (back.length > 0) kept.push(back);
      if (back !== line) {
        this.losses.song('Lines of the edit history that are no date, time and number of seconds as IT has them.', false);
      }
    }

    return kept;
  }

  parts() {
    if (this.rules.extended) {
      for (const p of this.m.plugins) {
        if (p.magic === 0 && p.id === 0) continue;
        let place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
          undefined, `plugin ${p.slot}`);
        let far = p.output > 128;
        if (far) {
          this.losses.add(`The output of a plugin to a slot over 128: ${this.name} has no number for it, so it goes to the mix.`, place,
            true);
        }
        let title = fitTextField(p.name, 32, CodePage.Windows, this.losses, place), library = fitTextField(p.library, 64,
          CodePage.Windows, this.losses, place);
        this.d.plugins.push(({ ...p, output: far ? 0 : p.output, name: title, library }));
      }

      this.d.midiMappings = this.m.midiMappings.slice();
      if (this.d.midiMappings.length > 65535) this.losses.refuse(`The MIDI mappings are too large for ${this.name}.`, TargetFit.song);
    } else {
      for (const p of this.m.plugins) {
        this.losses.add(`Plugins: ${this.dialect} does not have them.`, trackerPlace(undefined, undefined, undefined, undefined,
          undefined, undefined, undefined, undefined, undefined, undefined, `plugin ${p.slot}`), true);
      }
      if (this.m.midiMappings.length > 0) this.losses.song(`The MIDI mappings: ${this.dialect} does not have them.`, false);
    }

    if (this.isIt || this.rules.extended) {
      this.d.macros = trackerMidiMacros([...this.macros(this.m.macros.global)], [...this.macros(this.m.macros.parametered)],
        [...this.macros(this.m.macros.fixed)]);
    } else if (!TargetFit.sameMacros(this.m.macros, ModuleFacts.Macros) || (this.rules.format === TrackerFormat.Xm && profileFitHasMacroEffects(this.m))) {
      // the reader makes the macros of a file of FastTracker 2 silent, as OpenMPT does (Load_xm.cpp 1058-1063)
      if (this.rules.format === TrackerFormat.Xm) this.d.macros = ModuleDraft.quiet(ModuleFacts.Macros, this.m.patterns);
      this.losses.song(`The macros of the effects Zxx: ${this.dialect} does not have them.`, true);
    }

    if (this.rules.format !== TrackerFormat.Mptm) {
      for (let i = 0; i < this.m.tunings.length; i++) {
        this.losses.add(`Tunings: ${this.name} does not have them.`, trackerPlace(undefined, undefined, undefined, undefined, undefined,
          undefined, undefined, undefined, undefined, undefined, `tuning ${i + 1}`), true);
      }
      return;
    }

    let names = [];
    for (const t of this.m.tunings) this.d.tunings.push(this.tuning(t, names));
  }

  macros(all) {
    let kept = [];
    for (const text of all) {
      let back = textCodecDecode(textCodecEncode(text, CodePage.Latin1, 32).data, CodePage.Latin1);
      if (back !== text) this.losses.song('Macros of more than 32 letters are cut.', true);
      kept.push(back);
    }

    return kept;
  }

  // Whether two sets of macros say the same.
  static sameMacros(a, b) { return TargetFit.sameTexts(a.global, b.global) && TargetFit.sameTexts(a.parametered,
    b.parametered) && TargetFit.sameTexts(a.fixed, b.fixed); }

  static sameTexts(a, b) {
    if (a.length !== b.length) return false;
    for (let i = 0; i < a.length; i++) {
      if (a[i] !== b[i]) return false;
    }

    return true;
  }

  // Instruments find their tuning by its name: two of one name would be one.
  tuning(t, names) {
    let low = tuningRatiosFromLowest(t);
    let kept = fitTextUnicode(t.name, 200);
    for (let n = 2; names.indexOf(kept) >= 0; n++) kept = `${fitTextUnicode(t.name, 200)} (${n})`;
    if (kept !== t.name) {
      this.losses.add('Names of tunings that are too long or used twice get another name.', trackerPlace(undefined, undefined,
        undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, `tuning ${names.length + 1}`), false);
    }
    names.push(kept);
    let ratios = [];
    for (const r of low.ratios) ratios.push(Math.fround(r));
    let words = [];
    for (const w of t.noteNames) words.push(tuningName(w.index, fitTextUnicode(w.name, 255)));
    return ({ ...low, name: kept, ratios: [...ratios], groupRatio: Math.fround(t.groupRatio),
      noteNames: [...ModuleDraft.sortNames(words)] });
  }

  // ---- Sounds ----

  samples() {
    let all = [...this.m.samples];
    while (all.length > this.rules.samples && TargetFit.isNothing(all[all.length - 1])) all.splice(all.length - 1, 1);
    let fit = Object.assign(new SampleFit(this.rules, this.d.profile, this.own, this.losses), { four: this.d.channels.length === 4 });
    this.d.samples.length = 0;
    for (let i = 0; i < all.length; i++) {
      checkToken(this.token);
      this.d.samples.push(fit.fit(all[i], i + 1));
    }

    if (this.rules.format !== TrackerFormat.Mod) return;
    let rate = FormatConversion.modRate(this.d.profile.name);
    while (this.d.samples.length < 31) this.d.samples.push(trackerSample({ c5Rate: rate }));
    for (let i = 0; i < this.d.samples.length; i++) this.d.samples[i] = ({ ...this.d.samples[i], c5Rate: rate });
  }

  static isNothing(s) { return s.frames === 0 && s.opl === null && s.externalPath === null && s.name.length === 0; }

  instruments() {
    if (this.rules.instruments === 0) return;
    let all = [...this.m.instruments];
    while (all.length > this.rules.instruments && all[all.length - 1].map.length === 0
      && all[all.length - 1].name.length === 0) all.splice(all.length - 1, 1);
    this.d.instruments.push(...all);
    new InstrumentFit(this.rules, this.d, this.losses).run();
  }

  // ---- Patterns ----

  // The highest channel with something in it, counted from 1.
  used() {
    let used = 0;
    for (const p of this.d.patterns) {
      for (let i = 0; i < p.cells.length; i++) {
        let c = p.cells[i];
        if (c.note === 0 && c.instrument === 0 && c.volumeCommand === VolumeCommand.None
          && c.effect === TrackerEffect.None && c.param === 0) continue;
        used = Math.max(used, i % p.channels + 1);
      }
    }

    return used;
  }

  width() {
    let count = this.d.channels.length, used = this.used();
    if (count > this.rules.channels) count = Math.max(used, this.rules.channels);
    if (count > this.rules.channels) {
      this.losses.refuse(`${count} channels are more than ${this.dialect} holds: at most ${this.rules.channels}.`,
        trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
        this.rules.channels + 1));
      count = this.rules.channels;
    }

    if (this.rules.format === TrackerFormat.Mod && this.rules.flavour === 'pt') count = 4;
    if (this.rules.format === TrackerFormat.Xm && !this.rules.extended && !this.own) count += count % 2;
    if (this.rules.format === TrackerFormat.It && !this.rules.extended && count === 64) count = Math.max(used, this.unlike());
    count = Math.max(count, 1);
    this.d.needChannels(count);
    while (this.d.channels.length > count) this.d.channels.splice(this.d.channels.length - 1, 1);
    for (let p = 0; p < this.d.patterns.length; p++) this.d.patterns[p] = ModuleDraft.widen(this.d.patterns[p], count);
  }

  // An IT file with settings for all 64 channels: the last ones that are all alike do not count when they are empty.
  unlike() {
    let count = 64;
    while (count > 1 && TargetFit.same(this.d.channels[count - 1], this.d.channels[63])) count--;
    return count;
  }

  static same(a, b) { return a.pan === b.pan && a.volume === b.volume && a.surround === b.surround && a.muted === b.muted; }

  cells() {
    for (let p = 0; p < this.d.patterns.length; p++) {
      checkToken(this.token);
      let old = this.d.patterns[p];
      let cells = null;
      for (let i = 0; i < old.cells.length; i++) {
        let c = old.cells[i];
        if (c.note === 0 && c.instrument === 0 && c.volumeCommand === VolumeCommand.None
          && c.volume === 0 && c.effect === TrackerEffect.None && c.param === 0) continue;
        let made = this.cell(c, trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, p,
          Math.trunc(i / old.channels), i % old.channels + 1));
        if (same(made, c)) continue;
        if (cells === null) cells = [...old.cells];
        cells[i] = made;
      }

      if (cells !== null) this.d.patterns[p] = ({ ...old, cells: [...cells] });
    }
  }

  // Scream Tracker 3 gives a channel to samples or to the FM chip. The file holds both and other players play both, so this is said and nothing changes.
  mixedChannels() {
    let first = new Array(this.d.channels.length).fill(0);
    for (let p = 0; p < this.d.patterns.length; p++) {
      let { cells, channels } = this.d.patterns[p];
      for (let i = 0; i < cells.length; i++) {
        let sample = this.d.samples[cells[i].instrument - 1], channel = i % channels;
        if (sample === undefined || (sample.opl === null && sample.frames === 0)) continue;
        let kind = sample.opl === null ? 1 : 2;
        if (first[channel] === 0) first[channel] = kind;
        if (first[channel] === kind || first[channel] === 3) continue;
        first[channel] = 3;
        this.losses.add('Channels that play samples and FM instruments: Scream Tracker 3 does not support that. OpenMPT plays them.',
          trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, p, Math.trunc(i / channels), channel + 1), false);
      }
    }
  }

  cell(cell, place) {
    let c = cellBytesTidy(this.rules.format, cell);
    if (trackerNoteIsParameter(c.note) && this.rules.format === TrackerFormat.Mptm) {
      return trackerCell(c.note, c.instrument, VolumeCommand.None, (Math.min(c.volume, 999) & 65535), TrackerEffect.None,
        (Math.min(c.param, 999) & 65535));
    }
    if (this.tempoFactor !== 1 && c.effect === TrackerEffect.Tempo && c.param >= 32) {
      c = ({ ...c, param: (Math.min(255, Math.max(32, (Math.floor(c.param * this.tempoFactor + 0.5) | 0))) & 65535) });
    }
    if (!this.own && this.rules.flavour === 'pt' && trackerNoteIsNote(c.note)
      && (c.note < FlavourRules.lowPaula || c.note > FlavourRules.highPaula)) {
      this.losses.add('Notes outside C-4 to B-6, which ProTracker does not have, are left out.', place, true);
      c = ({ ...c, note: TrackerNote.None, instrument: 0 });
    }

    let back = cellBytesBack(this.rules.format, cellBytesOf(this.rules.format, c));
    if (!same(back, c)) {
      this.losses.add(`Cells with a note, a number or a command that ${this.name} has no bytes for: that part is left out.`, place, true);
    }
    return back;
  }

  patternSettings() {
    let all = this.rules.format === TrackerFormat.Mptm;
    for (let i = 0; i < this.d.patterns.length; i++) {
      let p = this.d.patterns[i];
      let place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, i);
      let kept = this.rules.extended ? fitTextField(p.name, 32, this.page, this.losses, place) : '';
      if (!this.rules.extended && p.name.length > 0) {
        this.losses.add(`The names of patterns: ${this.dialect} does not have them.`, place, false);
      }
      if (!all && (p.color !== null || p.rowsPerBeat !== 0 || p.rowsPerMeasure !== 0)) {
        this.losses.add(`The colour and the beat of patterns: ${this.name} does not have them.`, place, false);
      }
      if (!all && p.swing.length > 0) this.losses.add(`The swing of patterns: ${this.name} does not have it.`, place, true);
      let there = p.exists || !this.isIt || p.rows !== 64 || !TargetFit.isEmpty(p);
      let beat = p.rowsPerBeat, measure = p.rowsPerMeasure;
      if (all && (beat !== 0 || measure !== 0 || p.swing.length > 0) && (beat === 0 || measure < beat)) {
        // OpenMPT takes a beat only with a measure that is not shorter, and a swing only with a beat
        if (beat === 0) beat = Math.max(1, this.d.profile.rowsPerBeat);
        if (measure === 0) measure = this.d.profile.rowsPerMeasure;
        measure = Math.max(measure, beat);
        this.losses.add(`The beat of patterns: ${this.name} has it only together with a measure, so both are written.`, place, false);
      }

      if (kept === p.name && all && there === p.exists && beat === p.rowsPerBeat && measure === p.rowsPerMeasure) continue;
      this.d.patterns[i] = trackerPattern(p.rows, p.channels, p.cells, { name: kept, exists: there, color: all ? p.color : null,
        rowsPerBeat: all ? beat : 0, rowsPerMeasure: all ? measure : 0, swing: all ? p.swing : [] });
    }
  }

  static isEmpty(p) {
    for (const c of p.cells) {
      if (c.note !== 0 || c.instrument !== 0 || c.volumeCommand !== VolumeCommand.None
        || c.effect !== TrackerEffect.None || c.param !== 0) return false;
    }

    return true;
  }

  // Whether a period stands later in a file than another one.
  static behind(a, b) { return a.pattern !== b.pattern ? a.pattern > b.pattern
    : a.row !== b.row ? a.row > b.row : a.channel > b.channel; }

  // The periods of a MOD that no note of the table has, where the cell still has the note that they are nearest to.
  periods() {
    let kept = [];
    if (this.rules.format !== TrackerFormat.Mod || !this.own) return kept;
    for (const r of this.m.rawPeriods) {
      if (r.pattern >= this.d.patterns.length || r.channel < 1 || r.channel > this.d.channels.length) continue;
      let note = this.d.patterns[r.pattern].cells[r.row * this.d.channels.length + r.channel - 1].note, period = r.value & 0xFFF;
      if (note !== (period === 0 ? 0 : modReaderNoteOf(period))) continue;
      if (modReaderPeriodOf(note) === period && (r.value & 0xE000) === 0) continue;
      let at = kept.length;
      while (at > 0 && TargetFit.behind(kept[at - 1], r)) at--;
      kept.splice(at, 0, r);
    }

    return kept;
  }

  // ---- Channels ----

  // What only an unused channel has is let go without a word.
  strips() {
    let used = this.used();
    for (let i = 0; i < this.d.channels.length; i++) {
      let c = this.d.channels[i];
      let place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, i + 1);
      let plays = i < used;
      let kept = this.rules.extended ? fitTextField(c.name, 20, this.page, this.losses, place) : '';
      if (!this.rules.extended && c.name.length > 0) {
        this.losses.add(`The names of channels: ${this.dialect} does not have them.`, place, false);
      }
      if (!this.rules.extended && c.color !== null) {
        this.losses.add(`The colours of channels: ${this.dialect} does not have them.`, place, false);
      }
      if (!this.rules.extended && c.plugin !== 0) {
        this.losses.add(`The plugins of channels: ${this.dialect} does not have them.`, place, true);
      }
      let made = ({ ...this.strip(c, i, place, plays), name: kept, color: this.rules.extended ? c.color : null,
        plugin: this.rules.extended ? c.plugin : 0 });
      if (made.volume !== c.volume && plays) this.losses.add(`The volume of channels: ${this.name} does not have it.`, place, true);
      if (made.surround !== c.surround && plays) this.losses.add(`The surround of channels: ${this.name} does not have it.`, place, true);
      if (made.muted !== c.muted && plays) {
        this.losses.add(`Channels that are off: ${this.name} has no such setting, so they play.`, place, true);
      }
      this.d.channels[i] = made;
    }
  }

  strip(c, index, place, plays) {
    switch (this.rules.format) {
      case TrackerFormat.Mod:
        let side = index % 4 === 0 || index % 4 === 3 ? 0 : 256;
        if (plays && c.pan !== side) {
          this.losses.add(`The pan of channels: in a ${this.name} the first and the last of every four are left and the others right.`,
            place, true);
        }
        return trackerChannel('', side);
      case TrackerFormat.Xm:
        if (plays && this.own && c.pan !== 128) this.losses.add(`The pan of channels: ${this.name} does not have it.`, place, true);
        return trackerChannel();
      case TrackerFormat.S3m:
        return this.s3mStrip(c, index, place, plays);
      default:
        let pan = c.surround ? 128 : Math.trunc((c.pan + 2) / 4) * 4;
        if (plays && pan !== c.pan && !c.surround) {
          this.losses.add(`The pan of channels is rounded to the 65 places of ${this.name}.`, place, true);
        }
        return trackerChannel('', pan, Math.min(64, Math.max(0, c.volume)), c.surround, c.muted);
    }
  }

  s3mStrip(c, index, place, plays) {
    let type = c.s3mType;
    if (type === 255 && (!c.muted || !plays)) type = index % 16;
    type = c.muted ? type | 128 : type & 127;
    let pan = s3mPanNearest(c.pan, type, this.m.profile.stereo);
    if (plays && pan !== c.pan) {
      this.losses.add(`The pan of channels is rounded to the 16 places of ${this.name}.`, place, true);
    }
    return trackerChannel('', pan, 64, false, c.muted, 0, null, (type & 255));
  }

  // ---- Limits ----

  over(count, what, most, place) {
    if (count > most) {
      this.losses.refuse(`${count} ${what} are more than ${this.dialect} holds: at most ${most}.`, place);
    }
  }

  limits() {
    while (this.d.patterns.length > this.rules.patterns && TargetFit.isEmpty(this.d.patterns[this.d.patterns.length - 1])
      && !this.isOrdered(this.d.patterns.length - 1)) this.d.patterns.splice(this.d.patterns.length - 1, 1);
    this.over(this.d.patterns.length, 'patterns', this.rules.patterns, trackerPlace(undefined, undefined, undefined, undefined,
      undefined, undefined, undefined, this.rules.patterns));
    this.over(this.d.orders.length, 'orders', this.rules.orders, trackerPlace(undefined, undefined, undefined, undefined, undefined, 0,
      this.rules.orders));
    this.over(this.d.samples.length, 'samples', this.rules.samples, trackerPlace(undefined, undefined, undefined, undefined, undefined,
      undefined, undefined, undefined, undefined, undefined, `sample ${this.rules.samples + 1}`));
    this.over(this.d.instruments.length, 'instruments', this.rules.instruments, trackerPlace(undefined, undefined, undefined, undefined,
      undefined, undefined, undefined, undefined, undefined, undefined, `instrument ${this.rules.instruments + 1}`));
    let bytes = 0;
    for (const s of this.d.samples) bytes += s.frames * s.channels * 2;
    if (bytes > 1 * 2 ** 30) this.losses.refuse('The samples are too large for one file.', TargetFit.song);
    if (this.rules.format === TrackerFormat.Mod) this.unordered();
  }

  isOrdered(pattern) { return this.d.orders.indexOf((pattern & 65535)) >= 0; }

  // A MOD has as many patterns as the highest number among its 128 orders says: the ones behind the song have to name it.
  unordered() {
    let highest = 0;
    for (const o of this.d.orders) highest = Math.max(highest, o);
    if (this.d.orders.length < 128) return;
    while (this.d.patterns.length > highest + 1) {
      let last = this.d.patterns.length - 1;
      if (!TargetFit.isEmpty(this.d.patterns[last])) {
        this.losses.add('Patterns that the song does not play: a MOD with 128 orders has no place to name them.',
          trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, last), false);
      }
      this.d.patterns.splice(this.d.patterns.length - 1, 1);
    }
  }

  // ---- What AMPLE does not know ----

  extras() {
    for (const e of this.source.extras) {
      if (this.own && this.holds(e)) continue;
      this.losses.add(`Parts of the file that AMPLE does not know: ${this.dialect} has no place for them.`, trackerPlace(undefined,
        undefined, undefined, undefined, e.id), false);
    }

    if (!this.own) return;
    let places = [ExtraPlace.Reserved, ExtraPlace.Instruments, ExtraPlace.Song, ExtraPlace.Container, ExtraPlace.End];
    for (const place of places) {
      let here = [];
      for (const e of this.source.extras) {
        if (e.place === place && this.holds(e)) here.push(e);
      }

      let first = this.d.extras.length;
      for (const e of here) {
        if (TargetFit.isEarly(e)) this.d.extras.push(this.current(e));
      }

      for (const e of here) {
        if (!TargetFit.isEarly(e)) this.d.extras.push(e);
      }

      for (let i = first; i < this.d.extras.length; i++) {
        if (this.d.extras[i].id !== 'current sequence') this.d.extras[i] = ({ ...this.d.extras[i], order: i - first });
      }
    }
  }

  // The ones that a file has among the parts that are known, and so before the others.
  static isEarly(e) { return (e.id === '.FSM' && e.place === ExtraPlace.Song)
    || (e.place === ExtraPlace.Container && (e.id === '0' || e.id === 'current sequence')); }

  holds(e) {
    switch (e.place) {
      case ExtraPlace.Reserved:
        return (this.rules.format === TrackerFormat.S3m || this.rules.format === TrackerFormat.It
          || this.rules.format === TrackerFormat.Mptm) && !writerMarkIsNeeded(this.m.profile);
      case ExtraPlace.Instruments:
        return this.rules.extended && this.d.instruments.length === this.source.instruments.length;
      case ExtraPlace.Song:
        return this.rules.extended;
      case ExtraPlace.Container:
        if (e.id === '0' && this.d.tunings.length > 0) return false;
        if (e.id === 'current sequence') {
          return this.rules.format === TrackerFormat.Mptm && e.data.length > 0 && e.data[0] < this.d.sequences.length;
        }
        return this.rules.format === TrackerFormat.Mptm;
      case ExtraPlace.End:
        return this.rules.format !== TrackerFormat.Mptm;
      default:
        return false;
    }
  }

  // The bits of behaviour that AMPLE does not know stay, the others follow the profile.
  current(e) {
    if (e.id !== '.FSM') return e;
    let bits = e.data.slice(), known = profilesStoredBits(this.m.profile.quirks);
    for (let q = 0; q < Quirk.Stored && Math.trunc(q / 8) < bits.length; q++) {
      let mark = 1 << (q % 8);
      bits[Math.trunc(q / 8)] = (((bits[Math.trunc(q / 8)] & ~mark) | (known[Math.trunc(q / 8)] & mark)) & 255);
    }

    return ({ ...e, data: bits });
  }
}
