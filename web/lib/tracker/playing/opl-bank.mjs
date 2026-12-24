// The twin of src/Ample.Tracker/Playing/OplBank.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/OPL.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { Opl3Chip, OplVoice } from '../foundations/opl3-chip.mjs';

// The FM chip of a module: 18 channels that the voices of the engine borrow.
export class OplBank {
  // The channels of the chip.
  static channels = Opl3Chip.channels;
  static count = OplBank.channels;
  static patchBytes = 11;
  // What the bank remembers per channel: its voice (or -1), its key and block, its last voice, its patch.
  static fields = 3 + OplBank.patchBytes;
  // True when the chip was used since the start.
  active = false;
  chip = null;
  beating = false;
  rate = 0;
  voiceOfField = new Int32Array(OplBank.count);
  keys = new Int32Array(OplBank.count);
  lastVoice = new Int32Array(OplBank.count);
  patches = new Uint8Array(OplBank.count * OplBank.patchBytes);
  // the channel of each voice; from 64 on it was cut and is only a hint
  channelOf = null;

  // The number of words of a state, without those of the voices.
  static get bankWords() { return Opl3Chip.words + OplBank.count * OplBank.fields; }

  constructor(rate, beating, voices) {
    this.rate = rate;
    this.beating = beating;
    this.chip = new Opl3Chip(rate);
    this.channelOf = new Int32Array(voices);
    this.reset();
  }

  reset() {
    this.chip.reset();
    this.chip.write(0x105, 1);
    this.chip.write(0x08, 0);
    this.chip.write(0xBD, 0);
    this.voiceOfField.fill(-1);
    this.channelOf.fill(-1);
    this.lastVoice.fill(0);
    this.keys.fill(0);
    this.patches.fill(0);
    this.active = false;
  }

  static operatorAt(channel) { return (channel >= 9 ? 256 : 0) + Math.trunc(channel % 9 / 3) * 8 + channel % 3; }

  static channelAt(channel) { return (channel >= 9 ? 256 : 0) + channel % 9; }

  find(voice) { return this.channelOf[voice] >= 0 && this.channelOf[voice] < 64 ? this.channelOf[voice] : -1; }

  give(voice, channel) {
    this.voiceOfField[channel] = voice;
    this.lastVoice[channel] = voice;
    this.channelOf[voice] = channel;
    return channel;
  }

  // A channel for a voice: its own, a free one, one whose key is up; -1 when all are busy.
  borrow(voice) {
    let own = this.channelOf[voice];
    if (own >= 64 && this.voiceOfField[own - 64] === -1) return this.give(voice, own - 64);
    if (own >= 0 && own < 64) return own;
    let released = -1;
    for (let c = 0; c < OplBank.count; c++) {
      if (this.voiceOfField[c] === -1) return this.give(voice, c);
      if ((this.keys[c] & 0x20) === 0) released = c;
    }

    if (released < 0) return -1;
    this.channelOf[this.voiceOfField[released]] = -1;
    return this.give(voice, released);
  }

  // Sets the sound of a voice.
  patch(voice, patch) {
    let c = this.borrow(voice);
    if (c < 0) return;
    for (let i = 0; i < OplBank.patchBytes; i++) this.patches[c * OplBank.patchBytes + i] = patch.bytes[i];
    for (let op = 0; op < 2; op++) {
      let at = OplBank.operatorAt(c) + op * 3;
      this.chip.write(0x20 + at, patch.bytes[op]);
      this.chip.write(0x40 + at, patch.bytes[2 + op]);
      this.chip.write(0x60 + at, patch.bytes[4 + op]);
      this.chip.write(0x80 + at, patch.bytes[6 + op]);
      this.chip.write(0xE0 + at, patch.bytes[8 + op]);
    }

    this.chip.write(0xC0 + OplBank.channelAt(c), patch.bytes[10]);
  }

  frequency(voice, hertz, off) {
    let c = this.find(voice);
    if (c < 0) return;
    let number = OplVoice.numberFor(hertz);
    if (this.beating) number = Math.min((number & 1023) + (voice & 3), 1023) | (number & 0x1C00);
    this.keys[c] = (off ? 0 : 0x20) | (number >> 8);
    this.chip.write(0xA0 + OplBank.channelAt(c), ((number & 255) & 255));
    this.chip.write(0xB0 + OplBank.channelAt(c), (this.keys[c] & 255));
    this.active = true;
  }

  // The volume of a voice, 0 to 63.
  volume(voice, volume) {
    let c = this.find(voice);
    if (c < 0) return;
    let at = 0x40 + OplBank.operatorAt(c), own = c * OplBank.patchBytes;
    if ((this.patches[own + 10] & 1) !== 0) this.chip.write(at, OplVoice.levelFor(volume, this.patches[own + 2]));
    this.chip.write(at + 3, OplVoice.levelFor(volume, this.patches[own + 3]));
  }

  // The level of the modulator, 0 to 63: what a filter macro does to a sound of the chip.
  modulation(voice, volume) {
    let c = this.find(voice);
    if (c >= 0) {
      this.chip.write(0x40 + OplBank.operatorAt(c), OplVoice.levelFor(volume, this.patches[c * OplBank.patchBytes + 2]));
    }
  }

  pan(voice, pan) {
    let c = this.find(voice);
    if (c >= 0) {
      this.chip.write(0xC0 + OplBank.channelAt(c), (((this.patches[c * OplBank.patchBytes + 10] & 0xCF) | OplVoice.sidesOf(pan)) & 255));
    }
  }

  // The key goes up.
  off(voice) {
    let c = this.find(voice);
    if (c < 0) return;
    this.keys[c] &= ~0x20;
    this.chip.write(0xB0 + OplBank.channelAt(c), (this.keys[c] & 255));
  }

  // The key goes up, the volume to its lowest, and the channel is free.
  cut(voice) {
    let c = this.find(voice);
    if (c < 0) return;
    this.off(voice);
    this.volume(voice, 0);
    this.voiceOfField[c] = -1;
    this.channelOf[voice] = c + 64;
  }

  // A note goes on in another voice.
  move(from, to) {
    let c = this.find(from);
    if (c < 0) return;
    let old = this.find(to);
    if (old >= 0) this.voiceOfField[old] = -1;
    this.channelOf[from] = -1;
    this.give(to, c);
  }

  get isSilent() { return !this.active || this.chip.isSilent; }

  render(stereo, parts, frames) { this.chip.render(stereo, parts, frames); }

  // The voice that a channel of the chip played last.
  voiceOf(channel) { return this.lastVoice[channel]; }

  // How long the notes that were released may still sound, in frames.
  tailFrames(score) {
    if (!this.active) return 0;
    let longest = 0;
    for (const sample of score.samples) {
      if (sample.isOpl) {
        longest = Math.max(longest, Math.min(OplVoice.releaseFrames(sample.source.opl), 1 * 2 ** 24));
      }
    }

    return Math.trunc(longest * this.rate / Opl3Chip.nativeRate) + 1;
  }

  get stateWords() { return OplBank.bankWords + this.channelOf.length + 1; }

  save(words, from) {
    let own = new Array(Opl3Chip.words).fill(null);
    this.chip.save(own);
    let at = from;
    for (const word of own) words[at++] = word;
    for (let c = 0; c < OplBank.count; c++) {
      words[at++] = this.voiceOfField[c];
      words[at++] = this.keys[c];
      words[at++] = this.lastVoice[c];
      for (let i = 0; i < OplBank.patchBytes; i++) words[at++] = this.patches[c * OplBank.patchBytes + i];
    }

    for (const channel of this.channelOf) words[at++] = channel;
    words[at] = this.active ? 1 : 0;
  }

  // Puts a state back; false when it is none, and then nothing has changed.
  load(words, from) {
    let own = new Array(Opl3Chip.words).fill(null);
    for (let i = 0; i < own.length; i++) own[i] = words[from + i];
    let at = from + own.length;
    for (let c = 0; c < OplBank.count; c++) {
      let good = words[at] >= -1 && words[at] < this.channelOf.length
        && words[at + 1] >= 0 && words[at + 1] < 64 && words[at + 2] >= 0 && words[at + 2] < this.channelOf.length;
      for (let i = 0; i < OplBank.patchBytes; i++) good = good && words[at + 3 + i] >= 0 && words[at + 3 + i] < 256;
      if (!good) return false;
      at += OplBank.fields;
    }

    for (let i = 0; i < this.channelOf.length; i++) {
      let channel = words[at + i];
      if (channel < -1 || (channel >= OplBank.count && (channel < 64 || channel >= 64 + OplBank.count))) return false;
    }

    if (!this.chip.restore(own)) return false;
    at = from + own.length;
    for (let c = 0; c < OplBank.count; c++) {
      this.voiceOfField[c] = words[at];
      this.keys[c] = words[at + 1];
      this.lastVoice[c] = words[at + 2];
      for (let i = 0; i < OplBank.patchBytes; i++) this.patches[c * OplBank.patchBytes + i] = (words[at + 3 + i] & 255);
      at += OplBank.fields;
    }

    for (let i = 0; i < this.channelOf.length; i++) this.channelOf[i] = words[at + i];
    this.active = words[at + this.channelOf.length] !== 0;
    return true;
  }
}
