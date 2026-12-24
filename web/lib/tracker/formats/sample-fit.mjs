// The twin of src/Ample.Tracker/Formats/SampleFit.cs: the same names, the same order of work, the same bits.
import { fitTextField, fitTextPageOf } from './fit-text.mjs';
import { FormatRules } from './format-rules.mjs';
import { xmReaderRateOf } from './xm-reader.mjs';
import { TrackerFormat, TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { Quirk } from '../model/quirk.mjs';
import { LoopKind, SampleEncoding, SampleStorage, TrackerSampleK, VibratoWave, autoVibrato, sampleSource, trackerLoop } from '../model/sample.mjs';

// Makes a sample into one that a format holds, so that it sounds the same where that can be: loops are written out, moved by a frame or
// repeated before anything is left out.
export class SampleFit {
  rules = null;
  name = null;
  losses = null;
  oneShots = false;
  page = 0;
  own = false;
  place = TrackerPlaceK.None;
  // Whether the file gets four channels: then a MOD has no loop of 8 frames or less at the start of a longer sample.
  four = false;

  constructor(rules, profile, own, losses) {
    this.rules = rules;
    this.own = own;
    this.losses = losses;
    this.page = fitTextPageOf(rules, profile);
    this.name = FormatRules.of(rules.format).name;
    this.oneShots = profile.quirks.bits[Quirk.ModOneShotLoops] !== 0;
  }

  isTiny(s) { return this.rules.format === TrackerFormat.Mod
    && this.four && s.loop !== null && s.loop.start === 0 && s.loop.end <= 8 && s.frames > s.loop.end; }

  lose(what, sound) { this.losses.add(what, this.place, sound); }

  // The sample as it will be read back.
  fit(s, number) {
    this.place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
      undefined, `sample ${number}`);
    let made = ({ ...s, name: fitTextField(s.name, this.nameLength, this.page, this.losses, this.place),
      fileName: this.file(s.fileName) });
    made = this.settings(made);
    if (s.opl !== null) return this.fm(made);
    if (s.externalPath !== null) return this.away(made);
    made = ({ ...made, opl: null });
    if (s.frames === 0) return this.silent(made);
    made = this.narrow(this.mono(made));
    made = this.loops(made);
    if (made.frames > this.rules.frames) {
      this.losses.refuse(`Sample ${number} is ${made.frames} frames long; ${this.name} (${this.rules.flavour}) holds at most ${this.rules.frames}.`,
        this.place);
    }
    return ({ ...made, source: this.stored(made), missing: false });
  }

  get nameLength() { return (this.rules.format === TrackerFormat.S3m
    ? 28 : this.rules.format === TrackerFormat.It || this.rules.format === TrackerFormat.Mptm ? 26 : 22); }

  file(file) {
    if (this.rules.format === TrackerFormat.Mod || this.rules.format === TrackerFormat.Xm) {
      if (file.length > 0) {
        this.lose(`The file names of samples and instruments: ${this.name} does not have them.`, false);
      }
      return '';
    }

    return fitTextField(file, 12, this.page, this.losses, this.place);
  }

  silent(s) {
    let keeps = this.rules.format === TrackerFormat.Xm;
    let wide = s.encoding === SampleEncoding.Pcm16 && (this.rules.format !== TrackerFormat.Mod
      && this.rules.format !== TrackerFormat.S3m);
    return ({ ...s, encoding: wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8, channels: keeps && this.rules.stereo ? s.channels : 1,
      loop: null, sustain: null, data: TrackerSampleK.Empty.data,
      source: sampleSource(keeps ? SampleStorage.Delta : SampleStorage.Raw) });
  }

  fm(s) {
    if (this.rules.format === TrackerFormat.S3m || (this.rules.extended && this.rules.format !== TrackerFormat.Xm)) {
      return ({ ...s, encoding: SampleEncoding.Opl, frames: 0, channels: 1, data: TrackerSampleK.Empty.data, loop: null, sustain: null,
        source: sampleSource(SampleStorage.Raw) });
    }
    this.lose(`FM instruments (OPL): ${this.name} does not have them, so they are silent.`, true);
    return this.silent(({ ...s, opl: null, frames: 0, encoding: SampleEncoding.Pcm8 }));
  }

  away(s) {
    if (this.rules.extended && this.rules.format !== TrackerFormat.Xm) {
      return ({ ...this.silent(({ ...s, frames: 0 })), externalPath: s.externalPath, missing: true });
    }
    this.lose(`Samples that are another file on the disk: ${this.name} does not have them, so they are silent.`, true);
    return this.silent(({ ...s, externalPath: null, frames: 0 }));
  }

  // Everything but the sound and its loops.
  settings(s) {
    let made = ({ ...s, volume: Math.min(64, Math.max(0, s.volume)) });
    let it = this.rules.format === TrackerFormat.It || this.rules.format === TrackerFormat.Mptm;
    if (!it && s.globalVolume !== 64) {
      this.lose(`The global volume of samples: ${this.name} does not have it, so it goes into their volume.`, true);
      made = ({ ...made, globalVolume: 64, volume: Math.trunc((made.volume * s.globalVolume + 32) / 64) });
    }

    made = ({ ...made, pan: this.pan(s.pan) });
    if ((this.rules.format === TrackerFormat.Mod || this.rules.format === TrackerFormat.S3m)
      && s.vibrato.depth !== 0) this.lose(`The vibrato of samples: ${this.name} does not have it.`, true);
    if (this.rules.format === TrackerFormat.Mod || this.rules.format === TrackerFormat.S3m) made = ({ ...made, vibrato: autoVibrato() });
    if (it) made = ({ ...made, vibrato: this.wave(s.vibrato) });
    if (s.cues.length > 0 && !this.rules.extended) {
      this.lose(`The cue points of samples: ${this.name} does not have them.`, true);
      made = ({ ...made, cues: [] });
    }

    if (s.cues.length > 9) {
      this.lose('Cue points after the ninth.', true);
      made = ({ ...made, cues: [...SampleFit.firstCues(s)] });
    }

    return this.pitch(made);
  }

  static firstCues(s) {
    let first = new Int32Array(9);
    for (let i = 0; i < first.length; i++) first[i] = s.cues[i];
    return first;
  }

  wave(v) {
    let wave = v.wave === VibratoWave.RampUp ? VibratoWave.RampDown : v.wave;
    if (wave !== v.wave && v.depth !== 0) {
      this.lose(`The rising saw of a sample's vibrato is written as a falling one: ${this.name} has no other.`, true);
    }
    let depth = Math.min(v.depth, 127);
    if (depth !== v.depth) this.lose(`A vibrato of a sample is deeper than ${this.name} can say.`, true);
    return autoVibrato(v.speed, (depth & 255), v.sweep, wave);
  }

  pan(pan) {
    if (this.rules.format === TrackerFormat.Xm) {
      if (pan === null) return 128;
      if (pan > 255) this.lose('The pan of samples: XM has no place for the last step to the right.', true);
      return Math.min(pan, 255);
    }

    if (pan === null) return null;
    if (this.rules.format === TrackerFormat.Mod || this.rules.format === TrackerFormat.S3m) {
      if (this.own) this.lose(`The pan of samples: ${this.name} does not have it.`, true);
      return null;
    }

    let step = Math.trunc((pan + 2) / 4) * 4;
    if (step !== pan) this.lose(`The pan of samples is rounded to the 65 places of ${this.name}.`, true);
    return step;
  }

  pitch(s) {
    switch (this.rules.format) {
      case TrackerFormat.Mod:
        if (s.relativeNote !== 0 || s.finetune < -8 || s.finetune > 7) {
          this.lose('The transpose of samples and a finetune outside -8 to 7: MOD does not have them.', true);
        }

        return ({ ...s, relativeNote: 0, finetune: (Math.min(7, Math.max(-8, s.finetune)) << 24 >> 24) });
      case TrackerFormat.Xm:
        let rate = xmReaderRateOf(s.relativeNote, s.finetune);
        if (rate !== s.c5Rate) {
          this.lose('The rate of a sample is written as the transpose and finetune that come nearest.', true);
        }
        return ({ ...s, c5Rate: rate });
      default:
        return ({ ...s, relativeNote: 0, finetune: 0, c5Rate: this.rate(s) });
    }
  }

  // The lowest rate that programs read from a file of a format: they take a lower one for this.
  static lowestRate(format) { return format === TrackerFormat.S3m ? 1024 : 256; }

  rate(s) {
    let rate = Math.min(ModelLimits.Rate, Math.max(SampleFit.lowestRate(this.rules.format), s.c5Rate));
    if (rate !== s.c5Rate && (s.frames > 0 || s.opl !== null)) this.lose(`The rate of a sample is at least ${rate} in this format.`,
      true);
    return rate;
  }

  mono(s) {
    if (s.channels === 1 || this.rules.stereo) return s;
    this.lose(`Stereo samples: ${this.name} (${this.rules.flavour}) has mono ones, so both sides are mixed.`, true);
    let old = s.data;
    let data = new Int16Array(s.frames);
    for (let i = 0; i < data.length; i++) data[i] = (((old[i * 2] + old[i * 2 + 1]) >> 1) << 16 >> 16);
    return ({ ...s, channels: 1, data });
  }

  narrow(s) {
    if (s.encoding !== SampleEncoding.Pcm16 || this.rules.wide) return s;
    this.lose(`Samples of 16 bits: ${this.name} (${this.rules.flavour}) has 8 bits, so they get noisier.`, true);
    let old = s.data;
    let data = new Int16Array(old.length);
    for (let i = 0; i < data.length; i++) data[i] = (Math.min((old[i] + 128) >> 8, 127) << 16 >> 16);
    return ({ ...s, encoding: SampleEncoding.Pcm8, data });
  }

  loops(s) {
    let made = s;
    let it = this.rules.format === TrackerFormat.It || this.rules.format === TrackerFormat.Mptm;
    if (!it && made.sustain !== null) {
      this.lose(`Sustain loops: ${this.name} does not have them; without another loop they become the loop.`, true);
      made = ({ ...made, loop: made.loop ?? made.sustain, sustain: null });
    }

    if (made.loop === null) return this.rules.format === TrackerFormat.Mod ? SampleFit.even(made) : made;
    if (made.loop.oneShotFirst && (this.rules.format !== TrackerFormat.Mod
      || !this.oneShots || this.isTiny(made))) made = this.wholeFirst(made);
    if (made.loop.kind === LoopKind.PingPong && (this.rules.format === TrackerFormat.Mod
      || this.rules.format === TrackerFormat.S3m)) made = this.backAndForth(made);
    return this.rules.format === TrackerFormat.Mod ? this.words(made) : made;
  }

  static with(s, data, start, end) { return ({ ...s, data, frames: Math.trunc(data.length / s.channels), loop: trackerLoop(start, end,
    s.loop.kind) }); }

  // The frames up to the end of the loop, and behind them the loop another number of times.
  static longer(s, start, end, kept, more) {
    let channels = s.channels;
    let old = s.data;
    let data = new Int16Array((kept + more) * channels);
    for (let i = 0; i < kept + more; i++) {
      let from = i < kept ? i : start + (i - kept) % (end - start);
      for (let c = 0; c < channels; c++) data[i * channels + c] = old[from * channels + c];
    }

    return data;
  }

  // ProTracker plays such a sample to its end and only then its loop: with the loop written behind the sound every program does.
  wholeFirst(s) {
    let loop = s.loop;
    if (loop.end >= s.frames) return ({ ...s, loop: ({ ...loop, oneShotFirst: false }) });
    this.lose('Samples that play whole before their loop, as ProTracker does: the loop is written once more behind the sound.', false);
    return SampleFit.with(s, SampleFit.longer(s, loop.start, loop.end, s.frames, loop.end - loop.start), s.frames,
      s.frames + loop.end - loop.start);
  }

  backAndForth(s) {
    let loop = s.loop;
    this.lose(`Loops that go back and forth: ${this.name} does not have them, so the way back is written out.`, true);
    let size = loop.end - loop.start, channels = s.channels;
    let data = SampleFit.longer(s, loop.start, loop.end, loop.end, size);
    let old = s.data;
    for (let i = 0; i < size; i++) {
      for (let c = 0; c < channels; c++) data[(loop.end + i) * channels + c] = old[(loop.end - 1 - i) * channels + c];
    }

    return ({ ...s, data, frames: loop.end + size, loop: trackerLoop(loop.start, loop.end + size) });
  }

  // A MOD counts in words: an odd sample gets a silent frame.
  static even(s) {
    let frames = Math.max(4, s.frames + s.frames % 2);
    if (frames === s.frames) return s;
    let data = new Int16Array(frames);
    data.set(s.data);
    return ({ ...s, data, frames });
  }

  // A loop of whole words, of two at least, with nothing behind it that the first round would play.
  words(s) {
    let loop = s.loop;
    let start = loop.start, end = loop.end, size = end - start;
    let fits = !this.isTiny(s) && start % 2 === 0 && size % 2 === 0 && size >= 4 && s.frames % 2 === 0;
    if (fits && (loop.oneShotFirst || start > 0 || end === s.frames || !this.oneShots)) {
      return loop.oneShotFirst && (start > 0 || end === s.frames) ? ({ ...s, loop: trackerLoop(start, end) }) : s;
    }
    if (loop.oneShotFirst) {
      this.lose('A loop whose length is no whole number of words is moved to the nearest one.', true);
      let even = Math.min(Math.max(4, size + size % 2), s.frames + s.frames % 2);
      return ({ ...SampleFit.even(s), loop: trackerLoop(0, even, LoopKind.Forward, even < s.frames + s.frames % 2) });
    }

    let first = start + start % 2, times = 1;
    while (size * times % 2 !== 0 || size * times < 4) times++;
    let last = first + size * times;
    return SampleFit.with(s, SampleFit.longer(s, start, end, end, last - end), first, last);
  }

  stored(s) {
    let storage = s.source.storage;
    switch (this.rules.format) {
      case TrackerFormat.Mod:
        return sampleSource(SampleStorage.Raw);
      case TrackerFormat.S3m:
        return sampleSource(SampleStorage.Raw, true);
      case TrackerFormat.Xm:
        return sampleSource(SampleStorage.Delta);
    }

    if (this.rules.flavour === 'it214') return sampleSource(SampleStorage.It214);
    if (this.rules.flavour === 'it215') return sampleSource(SampleStorage.It215);
    if (this.own && (storage === SampleStorage.It214 || storage === SampleStorage.It215)) return sampleSource(storage);
    return this.own && (storage === SampleStorage.Raw || storage === SampleStorage.Delta) ? s.source : sampleSource(SampleStorage.Raw);
  }
}
