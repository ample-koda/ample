// The twin of src/Ample.Tracker/Playing/Score.cs: the same names, the same order of work, the same bits.
import { TrackerFormat } from '../model/enums.mjs';
import { hashingOfText } from '../model/hashing.mjs';
import { TrackerInstrumentK, envelopeRange } from '../model/instrument.mjs';
import { moduleFactsContentHash } from '../model/module.mjs';
import { MixLaw, PitchLaw, RampLaw, ResamplingChoice } from '../model/profile.mjs';
import { profilesOf } from '../model/profiles.mjs';
import { Quirk } from '../model/quirk.mjs';
import { LoopKind, SampleEncoding, TrackerSampleK, trackerLoop, trackerSample } from '../model/sample.mjs';
import { Engine } from './engine.mjs';
import { levelsOf } from './levels.mjs';
import { macroCompile } from './macro.mjs';
import { optionRulesText } from './option-rules.mjs';
import { TrackerInterpolation, TrackerRamping } from './options.mjs';

// An envelope as flat lists.
export class ScoreEnvelope {
  // The ticks of the points; empty without points.
  ticks = null;
  // The values of the points.
  values = null;
  on = false;
  carry = false;
  isFilter = false;
  // The first tick of the loop, or -1.
  loopStart = -1;
  loopEnd = -1;
  // The first tick of the loop of the held key, or -1.
  holdStart = -1;
  holdEnd = -1;
  // The tick and the value where the release starts, or -1.
  releaseTick = -1;
  releaseValue = -1;

  constructor(envelope) {
    let n = envelope.points.length;
    this.ticks = new Int32Array(n);
    this.values = new Int32Array(n);
    for (let i = 0; i < n; i++) {
      this.ticks[i] = envelope.points[i].tick;
      this.values[i] = envelope.points[i].value;
    }

    this.on = envelope.on && n > 0;
    this.carry = envelope.carry;
    this.isFilter = envelope.isFilter;
    let loop = envelope.loop ?? envelopeRange(0, -1);
    if (loop.end < n && loop.start <= loop.end) {
      this.loopStart = this.ticks[loop.start];
      this.loopEnd = this.ticks[loop.end];
    }

    let hold = envelope.sustain ?? envelopeRange(0, -1);
    if (hold.end < n && hold.start <= hold.end) {
      this.holdStart = this.ticks[hold.start];
      this.holdEnd = this.ticks[hold.end];
    }

    let node = envelope.releaseNode ?? -1;
    if (node >= 0 && node < n) {
      this.releaseTick = this.ticks[node];
      this.releaseValue = this.values[node];
    }
  }

  // The last tick, or -1.
  get lastTick() { return this.ticks.length === 0 ? -1 : this.ticks[this.ticks.length - 1]; }

  // The value of the last point.
  get lastValue() { return this.values.length === 0 ? 0 : this.values[this.values.length - 1]; }

  // The value at a tick, on the line between its two points.
  at(tick, parts) {
    let n = this.ticks.length;
    if (n === 0) return 0;
    if (tick >= this.ticks[n - 1]) return this.values[n - 1];
    let i = 0;
    while (i < n - 1 && tick > this.ticks[i]) i++;
    if (i === 0 || tick === this.ticks[i]) return this.values[i];
    let from = this.ticks[i - 1], to = this.ticks[i];
    let value = this.values[i - 1] * 1024 + Math.trunc((tick - from) * (this.values[i] - this.values[i - 1]) * 1024 / (to - from));
    // rounded as a number from 0 to 64, so a half goes up below the middle as well
    return Math.floor((value * 64 * parts + 32768) / 65536) / parts;
  }
}

// A sample as the voices read it.
export class ScoreSample {
  // The frames, interleaved.
  data = new Int16Array(0);
  stereo = false;
  // What makes a value of the data -1 to 1.
  scale = 0;
  length = 0;
  // The loop; the end is 0 without one.
  loopStart = 0;
  loopEnd = 0;
  pingPong = false;
  oneShot = false;
  // The loop of the held key; the end is 0 without one.
  holdStart = 0;
  holdEnd = 0;
  holdPingPong = false;
  isOpl = false;
  source = null;

  constructor(sample, clearFirst) {
    this.source = sample;
    this.isOpl = sample.opl !== null;
    this.stereo = sample.channels === 2;
    this.scale = sample.encoding === SampleEncoding.Pcm8 ? 1.0 / 128 : 1.0 / 32768;
    this.length = Math.min(sample.frames, Math.trunc(sample.data.length / Math.max(1, sample.channels)));
    this.data = clearFirst && this.length >= 2 && !this.stereo ? ScoreSample.cleared(sample.data) : sample.data;
    let loop = sample.loop ?? trackerLoop(0, 0);
    if (loop.start >= 0 && loop.start < loop.end && loop.start < this.length) {
      this.loopStart = loop.start;
      this.loopEnd = Math.min(loop.end, this.length);
      this.pingPong = loop.kind === LoopKind.PingPong;
      this.oneShot = loop.oneShotFirst;
    }

    let hold = sample.sustain ?? trackerLoop(0, 0);
    if (hold.start >= 0 && hold.start < hold.end && hold.start < this.length) {
      this.holdStart = hold.start;
      this.holdEnd = Math.min(hold.end, this.length);
      this.holdPingPong = hold.kind === LoopKind.PingPong;
    }
  }

  // Whether it sounds at all.
  get hasSound() { return this.length > 0 || this.isOpl; }

  // A copy with its first two values silent, as ProTracker leaves them.
  static cleared(data) {
    const copy = Int16Array.from(data);
    copy[0] = 0;
    copy[1] = 0;
    return copy;
  }
}

// An instrument with its envelopes.
export class ScoreInstrument {
  source = null;
  volume = null;
  pan = null;
  pitch = null;
  // The slot of a plugin that plays its notes, or 0.
  plugin = 0;
  // Whether its notes go to a plugin: its own, or by an old behaviour that of the channel.
  midi = false;

  constructor(instrument, byChannel) {
    this.source = instrument;
    this.volume = new ScoreEnvelope(instrument.volumeEnvelope);
    this.pan = new ScoreEnvelope(instrument.panEnvelope);
    this.pitch = new ScoreEnvelope(instrument.pitchEnvelope);
    this.plugin = instrument.midiChannel > 0 ? instrument.plugin : 0;
    this.midi = instrument.midiChannel > 0 && (instrument.plugin !== 0 || byChannel);
  }
}

// A module and its options as the engine reads them: numbers and flat lists, made once and shared by all players of a plan.
export class Score {
  // What a channel of a MOD plays before it had a number: two frames of silence that go round (Load_mod.cpp 870-880, ModChannel.cpp 22 of OpenMPT).
  // A number alone gives it a volume, and its sample takes over where the silence ends.
  static silence = trackerSample({ frames: 2, data: new Int16Array(2), volume: 0, loop: trackerLoop(0, 2) });

  // The virtual channels of notes from outside, at most.
  static mostOutside = 64;

  // The most cents that a note from outside is bent, up or down.
  static mostCents = 12000;
  // What EngineRevision gives.
  static revision = 1;
  module = null;
  options = null;
  limits = null;
  profile = null;
  quirks = null;
  rate = 0;
  isMod = false;
  isS3m = false;
  isXm = false;
  // IT and MPTM.
  isIt = false;
  isMptm = false;
  // ProTracker itself: its first tick, its limits, its arpeggio.
  isPt = false;
  // Slides are ratios (IT) or have equal steps per semitone (FT2).
  linear = false;
  // The period is a frequency.
  hertz = false;
  // The lowest and the highest period.
  minPeriod = 0;
  maxPeriod = 0;
  byInstruments = false;
  // From 1; 0 is a sample without sound.
  samples = null;
  // From 1; 0 is an empty instrument.
  instruments = null;
  // The orders: patterns, Skip and End.
  orders = null;
  // The order where the song starts again, or -1 for the first.
  restart = 0;
  firstSpeed = 0;
  firstTempo = 0;
  // Channels of the module.
  channels = 0;
  // Channels of the module and of the notes from outside.
  players = 0;
  // The first voice for notes that a person strikes, 64 of them.
  ear = 0;
  // The first voice in the background.
  spare = 0;
  // All voices.
  voices = 0;
  // The kernel of a voice whose instrument does not say one.
  kernel = 0;
  // True when the options choose the kernel for all voices.
  kernelForAll = false;
  // The Amiga: 0 none, 1 a 500, 2 a 1200, 3 the bare chip.
  amiga = 0;
  hasOpl = false;
  hasPaula = false;
  // 1 or 0 per channel: muted at the start.
  muted = null;
  // 1 or 0 per instrument number: plays without sound.
  silent = null;
  // What the options do to the pitch.
  pitchFactor = 0;
  // The gain of a voice at full volume, before its pan.
  loudness = 0;
  // How pan becomes two gains: 0 a line, 1 a line with a full middle, 2 the square root of FT2.
  law = 0;
  // The global volume moves the whole mix, with its plugins and its FM chip; the two oldest mix laws move the samples only.
  byMaster = false;
  // Frames that a volume needs to rise and to fall, 0 to jump.
  rampUp = 0;
  rampDown = 0;
  // The same for the global volume on the whole mix: FastTracker 2 glides slower with its voices only (ProcessGlobalVolume, Sndmix.cpp 2816 of OpenMPT).
  masterUp = 0;
  masterDown = 0;
  // Only a volume that goes to 0 glides (Paula).
  cutsOnly = false;
  // The macros of SF0 to SFF, then those of Z80 to ZFF.
  macros = null;
  // What the rows before the first one leave behind, when the song starts in the middle; empty else. Set once by the scan.
  chase = Int32Array.of();

  // The same for the slots; null without plugins, or when the song starts at its start.
  plugChase = null;
  fingerprintField = null;

  constructor(module, options, limits) {
    this.module = module;
    this.options = options;
    this.limits = limits;
    this.profile = Score.resolve(module, options);
    this.quirks = this.profile.quirks;
    this.rate = options.sampleRate;
    let format = this.profile.format;
    this.isMod = format === TrackerFormat.Mod;
    this.isS3m = format === TrackerFormat.S3m;
    this.isXm = format === TrackerFormat.Xm;
    this.isIt = format === TrackerFormat.It || format === TrackerFormat.Mptm;
    this.isMptm = format === TrackerFormat.Mptm;
    this.isPt = this.isMod && this.quirks.bits[Quirk.PtNoTick0Vibrato] !== 0;
    this.linear = this.profile.pitch === PitchLaw.ItLinear || this.profile.pitch === PitchLaw.HertzPeriods
      || this.profile.pitch === PitchLaw.Ft2Linear;
    this.hertz = this.isIt && (this.quirks.bits[Quirk.PeriodsAreHertz] !== 0 || this.profile.pitch === PitchLaw.HertzPeriods);
    this.minPeriod = this.isMod ? (this.profile.name === 'soundtracker-15'
      ? 452 : 56) : this.isXm ? 1 : this.isS3m && !(this.profile.quirks.bits[Quirk.S3mLowPeriods] !== 0) ? 64 : 1;
    this.maxPeriod = this.isMod ? 13696 : this.isXm ? 31999 : this.isS3m ? 32767 : 0x3FFFFFFF;
    this.byInstruments = this.profile.instrumentMode && module.instruments.length > 0;
    let clear = this.quirks.bits[Quirk.PtClearFirstWord] !== 0;
    this.samples = new Array(module.samples.length + 1).fill(null);
    this.samples[0] = new ScoreSample(this.isMod ? Score.silence : TrackerSampleK.Empty, false);
    let opl = false;
    for (let i = 0; i < module.samples.length; i++) {
      this.samples[i + 1] = new ScoreSample(module.samples[i], clear);
      opl = opl || this.samples[i + 1].isOpl;
    }

    this.hasOpl = opl;
    this.instruments = new Array(this.byInstruments ? module.instruments.length + 1 : 1).fill(null);
    this.instruments[0] = new ScoreInstrument(TrackerInstrumentK.Empty, false);
    let byChannel = this.quirks.bits[Quirk.MidiNotesFromChannelPlugin] !== 0;
    for (let i = 1; i < this.instruments.length; i++) this.instruments[i] = new ScoreInstrument(module.instruments[i - 1], byChannel);
    let sequence = options.sequence < module.sequences.length ? module.sequences[options.sequence] : null;
    this.orders = Score.ordersOf(sequence);
    this.restart = sequence === null ? -1 : sequence.restart;
    this.firstSpeed = sequence === null || sequence.speed < 1 ? 6 : sequence.speed;
    this.firstTempo = sequence === null || sequence.tempo < 1 ? 1_250_000 : sequence.tempo;
    this.channels = module.channels.length;
    let outside = 0;
    for (const note of options.notes) outside = Math.max(outside, note.channel);
    this.players = this.channels + outside;
    this.ear = this.players;
    this.spare = this.players + Score.mostOutside;
    this.voices = this.spare + Math.min(1024, Math.max(0, limits.maxVoices - this.players));
    this.kernel = Score.kernelOf(options.interpolation, this.profile);
    this.kernelForAll = options.interpolation !== TrackerInterpolation.Song;
    let paula = this.kernel === 5;
    for (const i of this.instruments) paula = paula || (!this.kernelForAll && i.source.resampling === ResamplingChoice.Amiga);
    this.hasPaula = paula;
    this.amiga = !paula ? 0 : options.interpolation === TrackerInterpolation.Amiga500
      ? 1 : this.isMod || options.interpolation === TrackerInterpolation.Amiga1200 ? 2 : 3;
    this.muted = Score.mutedOf(module, options);
    this.silent = new Uint8Array(256);
    for (let i = 1; i < 256; i++) this.silent[i] = ((Score.hasBit(options.silentInstruments, i - 1) ? 1 : 0) & 255);
    this.pitchFactor = options.pitchFactor.numerator / options.pitchFactor.denominator;
    this.loudness = levelsOf(this.profile, this.channels);
    this.law = this.profile.mix === MixLaw.CompatibleFt2 ? 2 : this.profile.mix === MixLaw.Rc3 ? 1 : 0;
    this.byMaster = this.profile.mix !== MixLaw.Original && this.profile.mix !== MixLaw.Rc1;
    let slow = options.ramping === TrackerRamping.Long || (options.ramping === TrackerRamping.Song
      && (this.profile.ramp === RampLaw.Ft2 || this.quirks.bits[Quirk.Ft2Ramping] !== 0));
    this.cutsOnly = options.ramping === TrackerRamping.Song && this.profile.ramp === RampLaw.None;
    this.rampUp = options.ramping === TrackerRamping.Off ? 0 : slow ? Math.trunc(this.rate / 200) : this.framesOf(363);
    this.rampDown = options.ramping === TrackerRamping.Off ? 0 : slow ? Math.trunc(this.rate / 200) : this.framesOf(952);
    this.masterUp = options.ramping === TrackerRamping.Song ? this.framesOf(363) : this.rampUp;
    this.masterDown = options.ramping === TrackerRamping.Song ? this.framesOf(952) : this.rampDown;
    this.macros = new Array(144).fill(null);
    for (let i = 0; i < 144; i++) this.macros[i] = macroCompile(Score.macroText(module.macros, i));
  }

  // The frames of a number of microseconds, at least 1.
  framesOf(microseconds) { return Math.max(1, Math.trunc((this.rate * microseconds + 500_000) / 1_000_000)); }

  static macroText(macros, number) {
    if (number < 16) return number < macros.parametered.length ? macros.parametered[number] : '';
    return number - 16 < macros.fixed.length ? macros.fixed[number - 16] : '';
  }

  // The profile that plays: the module's own, or the one of the options with the values that belong to the song.
  static resolve(module, options) {
    let own = module.profile;
    if (options.profile === 'auto' || options.profile === own.name) return own;
    let other = profilesOf(options.profile);
    if (other === null) return own;
    return ({ ...other, pitch: other.format === own.format ? own.pitch : other.pitch, rowsPerBeat: own.rowsPerBeat,
      rowsPerMeasure: own.rowsPerMeasure, swing: own.swing, tempo: own.tempo, globalVolume: own.globalVolume,
      samplePreAmp: own.samplePreAmp, synthPreAmp: own.synthPreAmp, panSeparation: own.panSeparation,
      pitchWheelDepth: own.pitchWheelDepth, stereo: own.stereo, oldEffects: own.oldEffects, compatibleGxx: own.compatibleGxx,
      instrumentMode: own.instrumentMode });
  }

  // Whether a number is that of no sample at all; number 0 of a MOD is silence that plays.
  noSample(sample) { return sample === 0 && !this.isMod; }

  static ordersOf(sequence) {
    if (sequence === null) return Int32Array.of();
    let orders = new Int32Array(sequence.orders.length);
    for (let i = 0; i < orders.length; i++) orders[i] = sequence.orders[i];
    return orders;
  }

  static kernelOf(choice, profile) { return (choice === TrackerInterpolation.None
    ? 0 : choice === TrackerInterpolation.Linear ? 1 : choice === TrackerInterpolation.Cubic
    ? 2 : choice === TrackerInterpolation.Sinc8 ? 4 : choice === TrackerInterpolation.Amiga500
    ? 5 : choice === TrackerInterpolation.Amiga1200 ? 5 : Score.kernelNumber(profile.resampling, 4)); }

  // The number of a kernel that a module names.
  static kernelNumber(choice, otherwise) { return (choice === ResamplingChoice.Nearest
    ? 0 : choice === ResamplingChoice.Linear ? 1 : choice === ResamplingChoice.Cubic
    ? 2 : choice === ResamplingChoice.Sinc8 ? 3 : choice === ResamplingChoice.Sinc8LowPass
    ? 4 : choice === ResamplingChoice.Amiga ? 5 : otherwise); }

  static mutedOf(module, options) {
    let muted = new Uint8Array(module.channels.length);
    let solo = false;
    for (let c = 0; c < muted.length; c++) solo = solo || Score.hasBit(options.soloChannels, c);
    for (let c = 0; c < muted.length; c++) {
      let off = module.channels[c].muted || Score.hasBit(options.mutedChannels, c) || (solo && !Score.hasBit(options.soloChannels, c));
      muted[c] = ((off ? 1 : 0) & 255);
    }

    return muted;
  }

  // One bit of a mask: an array of BigInt words, or of the numbers that have a bit.
  static hasBit(mask, bit) {
    const word = Math.trunc(bit / 64);
    return bit >= 0 && word < mask.length && ((BigInt(mask[word]) >> BigInt(bit % 64)) & 1n) !== 0n;
  }

  // What makes a state belong to this module and these options: the SHA-256 of both, in hex.
  get fingerprint() { return this.fingerprintField ??= this.makeFingerprint(); }

  makeFingerprint() { return hashingOfText(`${moduleFactsContentHash(this.module)}\n${optionRulesText(this.options)}\n${this.voices}\n${Score.revision}`); }

  // The first random number of a plugin slot, never 0.
  saltOf(slot) {
    let mixed = Engine.seedOf(this.options.seed) ^ (slot * 0x01010101);
    return mixed === 0 ? slot : mixed;
  }

  // The rows of a pattern number, 0 when there is no such pattern.
  rowsOf(pattern) { return pattern >= 0 && pattern < this.module.patterns.length ? this.module.patterns[pattern].rows : 0; }

  // The weight of a row in 1/2^24.
  weightOf(pattern, row) {
    let swing = this.profile.swing;
    if (pattern >= 0 && pattern < this.module.patterns.length
      && this.module.patterns[pattern].swing.length > 0) swing = this.module.patterns[pattern].swing;
    return swing.length === 0 ? 1 * 2 ** 24 : Math.max(1, swing[row % swing.length]);
  }

  // The rows of a beat in a pattern.
  beatOf(pattern) {
    let rows = pattern >= 0 && pattern < this.module.patterns.length ? this.module.patterns[pattern].rowsPerBeat : 0;
    return Math.max(1, rows > 0 ? rows : this.profile.rowsPerBeat);
  }

  // The sample that a note plays: through the map of the instrument, or the number itself without instruments. 0 is none.
  sampleOf(instrument, note) {
    if (!this.byInstruments) return instrument > 0 && instrument < this.samples.length ? instrument : 0;
    if (instrument <= 0 || instrument >= this.instruments.length || note < 1 || note > 120) return 0;
    let map = this.instruments[instrument].source.map;
    if (note > map.length) return 0;
    let sample = map[note - 1].sample;
    return sample < this.samples.length ? sample : 0;
  }

  // The note that a key plays by the map of the instrument.
  noteOf(instrument, note) {
    if (!this.byInstruments || instrument <= 0 || instrument >= this.instruments.length || note < 1 || note > 120) return note;
    let map = this.instruments[instrument].source.map;
    if (note > map.length) return note;
    let mapped = map[note - 1].note;
    return mapped === 0 ? note : mapped;
  }

  // The tuning of an instrument, or null.
  tuningOf(instrument) {
    if (!this.isMptm || instrument <= 0 || instrument >= this.instruments.length) return null;
    let number = this.instruments[instrument].source.tuning ?? 0;
    return number > 0 && number <= this.module.tunings.length ? this.module.tunings[number - 1] : null;
  }
}
