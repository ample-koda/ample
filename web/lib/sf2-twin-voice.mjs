// One voice of the server's SoundFont player, a frame at a time, integer for integer (src/Ample.Audio/Engine/Sf2Voice.cs with Sf2Program.Note,
// Sf2Modulators, Sf2Controllers, Sf2Lfo, Sf2ModEnvelope and Sf2VolEnvelope). The values are whole numbers below 2^53, so a JS number holds them exactly;
// a C# `>>` on a long is Math.floor of a division by a power of two, a C# `/` is Math.trunc. The resonant low pass is the double SVF of the build with
// Math.pow and Math.tan (see docs/clientside-preview/instruments/gm.md for how far they agree). A voice makes no garbage once it plays: its two settings
// objects, its envelopes and LFOs are changed in place. The regions come from sf2-twin-font.mjs. @ample:sf2-twin
import { centsToRatioQ16, PAN_LEFT, PAN_RIGHT } from './synth-one.mjs';
import { glideCents } from './fixed-math.mjs';
import { sampleFrames } from './sf2-twin-font.mjs';
import { sampleMath } from './sample-math.mjs';
const PLATFORM_MATH = sampleMath(false);

const clamp = (v, lo, hi) => (v < lo ? lo : v > hi ? hi : v);

// The filter of a voice in the block's maths, worked out once per value and kept (#2744). The engine's maths (EXACT) are plain functions that V8 does not
// always inline, and a number such a call returns is then a new object on the heap: a live voice that asked them at every change of its filter (a filter
// envelope changes it often) made garbage in the AudioWorklet. A table is filled whole when a voice first needs it (a value made later would allocate
// again), with the same bits as the direct call.
const Q_TABLES = new Map(), G_TABLES = new Map();
const LOWEST_CENTS = -24000, OFF_CENTS = 13500;
const qFormula = (math, cb) => math.pow(10, ((cb / 10.0) - 3.01) / 20);
/** The Q of the filter for its centibels (0..960). */
export function filterQ(math, cb) {
  if (!Number.isInteger(cb) || cb < 0 || cb > 960) return qFormula(math, cb);
  let table = Q_TABLES.get(math);
  if (!table) { table = Float64Array.from({ length: 961 }, (_, c) => qFormula(math, c)); Q_TABLES.set(math, table); }
  return table[cb];
}
// the g of the state-variable filter at a cutoff in cents, or -1 when the filter is off (at 13500 cents or at 45 % of the rate and above)
function gFormula(math, rate, cents) {
  const hz = 8.176 * math.pow(2, cents / 1200.0);
  return cents >= OFF_CENTS || hz >= rate * 0.45 ? -1 : math.tan(Math.PI * hz / rate);
}
/** Fills the filter tables of a maths and a rate now (prepareLive), so the first note of a live voice does not wait for them. */
export function prepareFilters(math, rate) { filterQ(math ?? PLATFORM_MATH, 0); filterG(math ?? PLATFORM_MATH, rate, 0); }
/** The g of the filter at a cutoff in cents for a rate (twin of the filter set-up of Sf2Voice), or -1 when the filter is off. */
export function filterG(math, rate, cents) {
  if (!Number.isInteger(cents) || cents < LOWEST_CENTS) return gFormula(math, rate, cents);
  if (cents >= OFF_CENTS) return -1;
  let rates = G_TABLES.get(math);
  if (!rates) { rates = new Map(); G_TABLES.set(math, rates); }
  let table = rates.get(rate);
  if (!table) {
    table = Float64Array.from({ length: OFF_CENTS - LOWEST_CENTS }, (_, i) => gFormula(math, rate, i + LOWEST_CENTS));
    rates.set(rate, table);
  }
  return table[cents - LOWEST_CENTS];
}
const shr15 = (x) => Math.floor(x / 32768);
const INT_MAX = 2147483647;
// "not set yet" of the applied values: a small integer of V8, so storing it never makes a heap number (no real value comes near it)
const UNSET = -(2 ** 30);

/** InstrumentMath.TimecentsToMicroseconds. */
export function timecentsToMicroseconds(timecents) {
  const tc = clamp(timecents, -12000, 8000);
  let oct = Math.trunc(tc / 1200), rem = tc % 1200;
  if (rem < 0) { rem += 1200; oct--; }
  const v = centsToRatioQ16(rem) * 1_000_000;
  return oct >= 0 ? Math.floor(v * 2 ** oct / 65536) : Math.floor((v + 2 ** (15 - oct)) / 2 ** (16 - oct));   // sample-math-ok: a whole power of two is exact
}

/** Sf2Program.Frames: timecents to frames at a rate. */
export const framesOf = (timecents, rate) => clamp(Math.trunc(timecentsToMicroseconds(timecents) * rate / 1_000_000), 0, INT_MAX);

/** Sf2VolEnvelope.GainOfCb: the Q15 gain of an attenuation in centibels. */
export const gainOfCb = (cb) => (cb >= 1440 ? 0 : Math.floor(centsToRatioQ16(-Math.trunc(cb * 199315 / 10000)) / 2));

// the concave and convex curves of SF2 8.2.4 in Q15 (Sf2Modulators.Concave and Convex)
const CONCAVE = [0, 47, 94, 142, 190, 238, 287, 336, 386, 436, 486, 537, 589, 640, 693, 745, 798, 852, 906, 961, 1016, 1072, 1128, 1185, 1242, 1300, 1358,
  1417, 1477, 1537, 1598, 1659, 1721, 1784, 1848, 1912, 1976, 2042, 2108, 2175, 2243, 2312, 2381, 2451, 2522, 2594, 2667, 2740, 2815, 2891, 2967, 3045, 3123,
  3203, 3283, 3365, 3448, 3532, 3618, 3704, 3792, 3881, 3972, 4064, 4157, 4252, 4348, 4446, 4546, 4647, 4750, 4855, 4962, 5071, 5182, 5295, 5410, 5527, 5647,
  5769, 5894, 6022, 6152, 6285, 6422, 6561, 6704, 6850, 7001, 7155, 7313, 7475, 7642, 7814, 7991, 8174, 8362, 8556, 8757, 8965, 9181, 9405, 9637, 9879, 10132,
  10395, 10671, 10961, 11265, 11585, 11924, 12284, 12666, 13075, 13515, 13990, 14505, 15071, 15695, 16394, 17186, 18100, 19181, 20504, 22210, 24614, 28724,
  32768];
const CONVEX = [0, 4044, 8154, 10558, 12264, 13587, 14668, 15582, 16374, 17073, 17697, 18263, 18778, 19253, 19693, 20102, 20484, 20844, 21183, 21503, 21807,
  22097, 22373, 22636, 22889, 23131, 23363, 23587, 23803, 24011, 24212, 24406, 24594, 24777, 24954, 25126, 25293, 25455, 25613, 25767, 25918, 26064, 26207,
  26346, 26483, 26616, 26746, 26874, 26999, 27121, 27241, 27358, 27473, 27586, 27697, 27806, 27913, 28018, 28121, 28222, 28322, 28420, 28516, 28611, 28704,
  28796, 28887, 28976, 29064, 29150, 29236, 29320, 29403, 29485, 29565, 29645, 29723, 29801, 29877, 29953, 30028, 30101, 30174, 30246, 30317, 30387, 30456,
  30525, 30593, 30660, 30726, 30792, 30856, 30920, 30984, 31047, 31109, 31170, 31231, 31291, 31351, 31410, 31468, 31526, 31583, 31640, 31696, 31752, 31807,
  31862, 31916, 31970, 32023, 32075, 32128, 32179, 32231, 32282, 32332, 32382, 32432, 32481, 32530, 32578, 32626, 32674, 32721, 32768];

// the units of one NRPN step per generator (Sf2Controllers.NrpnScale)
const NRPN_SCALE = [1, 1, 1, 1, 1, 2, 2, 2, 2, 1, 2, 2, 1, 1, 0, 1, 1, 1, 0, 0, 0, 2, 4, 2, 4, 2, 2, 2, 2, 1, 2, 1, 1, 2, 2, 2, 2, 1, 2, 1, 1, 0, 0, 0, 0, 1,
  0, 1, 1, 0, 1, 1, 1, 0, 0, 0, 1, 0, 0, 0, 0];

/** The MIDI controllers of a channel as SF2 modulators read them (Sf2Controllers). */
export class Sf2Controllers {
  constructor() { this.cc = new Int32Array(128); this.nrpnOffsets = new Int32Array(61); this.clear(); }

  clear() {
    this.cc.fill(0); this.nrpnOffsets.fill(0);
    this.cc[7] = 127; this.cc[11] = 127; this.cc[10] = 64;
    this.channelPressure = 0; this.pitchWheel = 8192; this.pitchWheelSensitivity = 2; this.bendRangeCents = 200; this.polyPressure = 0;
    this.rpnMsb = this.rpnLsb = this.nrpnMsb = this.nrpnLsb = 127; this.dataMsb = this.dataLsb = 0; this.nrpnSelected = false;
  }

  control(number, value) {
    if (number < 0 || number > 127) return;
    this.cc[number] = value;
    switch (number) {
      case 101: this.rpnMsb = value; this.nrpnSelected = false; break;
      case 100: this.rpnLsb = value; this.nrpnSelected = false; break;
      case 99: this.nrpnMsb = value; this.nrpnSelected = true; break;
      case 98: this.nrpnLsb = value; this.nrpnSelected = true; break;
      case 6: this.dataMsb = value; this.dataLsb = 0; this.dataEntry(); break;
      case 38: this.dataLsb = value; this.dataEntry(); break;
      case 121: {
        const volume = this.cc[7], pan = this.cc[10];
        this.cc.fill(0);
        this.cc[7] = volume; this.cc[10] = pan; this.cc[11] = 127;
        this.channelPressure = 0; this.pitchWheel = 8192;
        this.rpnMsb = this.rpnLsb = this.nrpnMsb = this.nrpnLsb = 127;
        break;
      }
      default: break;
    }
  }

  dataEntry() {
    if (!this.nrpnSelected) {
      if (this.rpnMsb === 0 && this.rpnLsb === 0) { this.pitchWheelSensitivity = this.dataMsb; this.bendRangeCents = this.dataMsb * 100 + Math.min(this.dataLsb, 99); }
    } else if (this.nrpnMsb === 120 && this.nrpnLsb < 61) {
      this.nrpnOffsets[this.nrpnLsb] = ((this.dataMsb << 7 | this.dataLsb) - 8192) * NRPN_SCALE[this.nrpnLsb];
    }
  }

  /** One event of the channel (Sf2Voice.Feed): { kind: 'cc' | 'bend' | 'pressure' | 'poly', data1, data2 }; key pressure only for this key. */
  feed(ev, key) {
    if (ev.kind === 'cc') this.control(ev.data1, ev.data2);
    else if (ev.kind === 'bend') this.pitchWheel = ev.data1 | ev.data2 << 7;
    else if (ev.kind === 'pressure') this.channelPressure = ev.data1;
    else if (ev.kind === 'poly' && ev.data1 === key) this.polyPressure = ev.data2;
  }
}

const isLink = (source) => (source & 0xFF) === 0x7F;
const atNoteOn = (source) => ((source & 0x80) === 0 ? [0, 2, 3].includes(source & 0x7F) : (source & 0x7F) === 2);
const curve = (type, index, negative) => (type === 1 ? CONCAVE[index] : type === 2 ? CONVEX[index] : type === 3 ? (index >= 64 ? 32768 : 0)
  : negative ? 32768 - Math.trunc((127 - index) * 32768 / 128) : Math.trunc(index * 32768 / 128));

/** Sf2Modulators.Source: a source in Q15 after its direction, polarity and curve. */
export function modSource(source, key, velocity, controllers, link = 0) {
  const index = source & 0x7F, midi = (source & 0x80) !== 0;
  if (index === 0 && !midi) return 32768;
  if (isLink(source)) return clamp(link, -32768, 32768);
  if (!midi && index === 14 && controllers && source >> 10 === 0) {
    const wheel = (source & 0x100) !== 0 ? 16383 - controllers.pitchWheel : controllers.pitchWheel;
    return (source & 0x200) !== 0 ? clamp(Math.trunc((wheel - 8192) * 32768 / 8192), -32768, 32768) : Math.trunc(wheel * 32768 / 16384);
  }
  let raw;
  if (index === 2) raw = velocity;
  else if (!midi && index === 3) raw = key;
  else if (!controllers) raw = 0;
  else if (midi) raw = controllers.cc[index];
  else if (index === 10) raw = controllers.polyPressure;
  else if (index === 13) raw = controllers.channelPressure;
  else if (index === 14) raw = controllers.pitchWheel >> 7;
  else if (index === 16) raw = controllers.pitchWheelSensitivity;
  else raw = 0;
  raw = clamp(raw, 0, 127);
  const negative = (source & 0x100) !== 0, bipolar = (source & 0x200) !== 0, type = source >> 10;
  if (!bipolar) return curve(type, negative ? 127 - raw : raw, negative);
  const signedRaw = negative ? 127 - raw : raw;
  if (type === 3) return signedRaw >= 64 ? 32768 : -32768;
  if (type === 0) return Math.trunc((signedRaw * 2 - 128) * 32768 / 128);
  const shaped = curve(type, Math.min(127, Math.abs(signedRaw - 64) * 2), false);
  return signedRaw >= 64 ? shaped : -shaped;
}

/** Sf2Modulators.Value: what a modulator adds to its destination for a note. */
export function modValue(mod, key, velocity, controllers, link = 0) {
  if (!controllers && ((!atNoteOn(mod.source) && !isLink(mod.source)) || !atNoteOn(mod.amountSource))) return 0;
  const a = Math.trunc(mod.amount * modSource(mod.source, key, velocity, controllers, link) / 32768);
  const value = Math.trunc(a * modSource(mod.amountSource, key, velocity, controllers, link) / 32768);
  return mod.transform === 2 ? Math.abs(value) : value;
}

/** A blank set of note settings (Sf2NoteSettings), filled by noteSettings. */
export const blankSettings = () => ({
  attenuationCb: 0, tuneCents: 0, filterCents: 0, modEnvToFilterCents: 0, modDelay: 0, modAttack: 0, modHold: 0, modDecay: 0, modSustain: 0, modRelease: 0,
  volAttackTc: 0, volDecayTc: 0, volSustainCb: 0, volReleaseTc: 0, panPermille: 0, filterQCb: 0, volDelayTc: 0, volHoldTc: 0, scaleTuning: 100,
  lfoModDelay: 0, lfoModFreq: 0, lfoModToPitch: 0, lfoModToFilter: 0, lfoModToVolume: 0, lfoVibDelay: 0, lfoVibFreq: 0, lfoVibToPitch: 0,
  modEnvToPitchCents: 0, reverbPermille: 0, chorusPermille: 0,
});

/** Scratch arrays of a region for noteSettings (made once per voice, so a settings pass allocates nothing). */
export const settingsScratch = (region) => ({ g: new Float64Array(61), output: new Float64Array(region.mods.length), linked: new Float64Array(region.mods.length) });

/** Sf2Program.Note: the settings of one note of a region into `s` (its generators with the modulators of key, velocity and, when given, the controllers). */
export function noteSettings(region, key, velocity, controllers, s, scratch) {
  const base = region.gens, mods = region.mods, { g, output, linked } = scratch;
  for (let i = 0; i < 61; i++) g[i] = base[i] + (controllers ? controllers.nrpnOffsets[i] : 0);
  let anyLink = false;
  for (let i = 0; i < mods.length; i++) {
    output[i] = isLink(mods[i].source) ? 0 : modValue(mods[i], key, velocity, controllers);
    if (mods[i].linkTarget >= 0) anyLink = true;
  }
  if (anyLink) {
    for (let round = 0; round < 4; round++) {
      linked.fill(0);
      for (let i = 0; i < mods.length; i++) if (mods[i].linkTarget >= 0) linked[mods[i].linkTarget] += output[i];
      for (let i = 0; i < mods.length; i++) {
        if (isLink(mods[i].source)) output[i] = modValue(mods[i], key, velocity, controllers, clamp(linked[i], -32768, 32768));
      }
    }
  }
  for (let i = 0; i < mods.length; i++) if (mods[i].linkTarget < 0 && mods[i].destination < 61) g[mods[i].destination] += output[i];
  const keyOffset = 60 - key;
  s.attenuationCb = clamp(Math.trunc(base[48] * 4 / 10) + (g[48] - base[48]), 0, 1440);
  s.tuneCents = clamp(g[51], -120, 120) * 100 + clamp(g[52], -99, 99) + (region.tune - base[51] * 100 - base[52]) + clamp(g[59], -12700, 12700);
  s.filterCents = clamp(g[8], 1500, 13500);
  s.modEnvToFilterCents = clamp(g[11], -12000, 12000);
  s.modDelay = clamp(g[25], -12000, 5000); s.modAttack = clamp(g[26], -12000, 8000);
  s.modHold = clamp(g[27], -12000, 5000) + clamp(g[31], -1200, 1200) * keyOffset; s.modDecay = clamp(g[28], -12000, 8000) + clamp(g[32], -1200, 1200) * keyOffset;
  s.modSustain = clamp(g[29], 0, 1000); s.modRelease = clamp(g[30], -12000, 8000);
  s.volAttackTc = clamp(g[34], -12000, 8000);
  s.volDecayTc = clamp(g[36], -12000, 8000) + clamp(g[40], -1200, 1200) * keyOffset;
  s.volSustainCb = clamp(g[37], 0, 1440);
  s.volReleaseTc = clamp(g[38], -12000, 8000);
  s.panPermille = clamp(g[17], -500, 500);
  s.filterQCb = clamp(g[9], 0, 960);
  s.volDelayTc = clamp(g[33], -12000, 5000);
  s.volHoldTc = clamp(g[35], -12000, 5000) + clamp(g[39], -1200, 1200) * keyOffset;
  s.scaleTuning = clamp(g[56], 0, 1200);
  s.lfoModDelay = clamp(g[21], -12000, 5000); s.lfoModFreq = clamp(g[22], -16000, 4500); s.lfoModToPitch = clamp(g[5], -12000, 12000);
  s.lfoModToFilter = clamp(g[10], -12000, 12000); s.lfoModToVolume = clamp(g[13], -960, 960);
  s.lfoVibDelay = clamp(g[23], -12000, 5000); s.lfoVibFreq = clamp(g[24], -16000, 4500); s.lfoVibToPitch = clamp(g[6], -12000, 12000);
  s.modEnvToPitchCents = clamp(g[7], -12000, 12000);
  s.reverbPermille = clamp(g[16], 0, 1000);
  s.chorusPermille = clamp(g[15], 0, 1000);
  return s;
}

const sameLfos = (a, b) => a.lfoModDelay === b.lfoModDelay && a.lfoModFreq === b.lfoModFreq && a.lfoModToPitch === b.lfoModToPitch
  && a.lfoModToFilter === b.lfoModToFilter && a.lfoModToVolume === b.lfoModToVolume && a.lfoVibDelay === b.lfoVibDelay && a.lfoVibFreq === b.lfoVibFreq
  && a.lfoVibToPitch === b.lfoVibToPitch;
const sameModEnv = (a, b) => a.modDelay === b.modDelay && a.modAttack === b.modAttack && a.modHold === b.modHold && a.modDecay === b.modDecay
  && a.modSustain === b.modSustain && a.modRelease === b.modRelease;
const sameVolTimes = (a, b) => a.volDelayTc === b.volDelayTc && a.volAttackTc === b.volAttackTc && a.volHoldTc === b.volHoldTc
  && a.volDecayTc === b.volDecayTc && a.volSustainCb === b.volSustainCb;

// a*b mod 2^32 for whole numbers a < 2^32, b < 2^32, without leaving the exact range of a double
const mulMod32 = (a, b) => ((Math.floor(a / 65536) * b % 65536) * 65536 + (a % 65536) * b) % 4294967296;

/** Sf2Lfo: a triangle that starts at 0 and rises first, Q15, after its delay; changed in place (retune). */
export class Sf2Lfo {
  set(delayTc, frequencyCents, rate) {
    this.delay = framesOf(delayTc, rate);
    const hzQ16 = 440 * centsToRatioQ16(clamp(frequencyCents, -16000, 4500) - 6900);
    this.increment = Math.max(1, Math.floor(hzQ16 * 65536 / rate));
    this.anchorFrame = 0; this.anchorPhase = 0;
    return this;
  }

  /** Sf2Lfo.Retuned: still waiting it takes the new delay and frequency, running it keeps its phase. */
  retune(delayTc, frequencyCents, rate, frame) {
    if (frame < this.delay) { this.set(delayTc, frequencyCents, rate); return; }
    const phase = this.phase(frame), delay = this.delay;
    this.set(delayTc, frequencyCents, rate);
    this.delay = delay; this.anchorFrame = frame; this.anchorPhase = phase;
  }

  phase(frame) { return (this.anchorPhase + mulMod32(frame - Math.max(this.delay, this.anchorFrame), this.increment)) % 4294967296; }

  at(frame) {
    if (frame < this.delay) return 0;
    const phase = this.phase(frame), quarter = 1073741824, v = Math.trunc(phase * 32768 / quarter);
    return phase < quarter ? v : phase < 3 * quarter ? 65536 - v : v - 131072;
  }
}

/** Sf2ModEnvelope (levels Q15), changed in place. */
export class Sf2ModEnvelope {
  set(s, rate) {
    this.delay = framesOf(s.modDelay, rate); this.attack = Math.max(1, framesOf(s.modAttack, rate)); this.hold = framesOf(s.modHold, rate);
    this.decay = Math.max(1, framesOf(s.modDecay, rate)); this.release = Math.max(1, framesOf(s.modRelease, rate));
    this.sustain = 32768 - Math.trunc(clamp(s.modSustain, 0, 1000) * 32768 / 1000);
    return this;
  }

  /** Sf2ModEnvelope.Following: begun phases keep their length, later ones and the sustain take the new settings; not after the note is let go. */
  follow(s, rate, frame, noteOff, next) {
    if (frame >= noteOff) return;
    next.set(s, rate);
    const { delay, attack, hold } = this;
    if (frame < delay) { this.attack = next.attack; this.hold = next.hold; this.decay = next.decay; }
    else if (frame < delay + attack) { this.hold = next.hold; this.decay = next.decay; }
    else if (frame < delay + attack + hold) this.decay = next.decay;
    this.release = next.release; this.sustain = next.sustain;
  }

  level(frame, noteOff) {
    if (frame < noteOff) return this.held(frame);
    return Math.max(0, this.held(noteOff) - Math.trunc((frame - noteOff) * 32768 / this.release));
  }

  held(frame) {
    if (frame < this.delay) return 0;
    let f = frame - this.delay;
    if (f < this.attack) return Math.trunc(f * 32768 / this.attack);
    f -= this.attack;
    if (f < this.hold) return 32768;
    f -= this.hold;
    return Math.max(this.sustain, 32768 - Math.trunc(f * 32768 / this.decay));
  }
}

/** Sf2VolEnvelope (gains Q15, a fall linear in decibels), changed in place. */
export class Sf2VolEnvelope {
  set(s, release, rate) {
    this.delay = framesOf(s.volDelayTc, rate); this.attack = Math.max(1, framesOf(s.volAttackTc, rate)); this.hold = framesOf(s.volHoldTc, rate);
    this.decay = Math.max(1, framesOf(s.volDecayTc, rate)); this.release = Math.max(1, release); this.sustainCb = clamp(s.volSustainCb, 0, 1440);
    return this;
  }

  /** Sf2VolEnvelope.Following (the release keeps its length). */
  follow(s, rate, frame, noteOff, next) {
    if (frame >= noteOff) return;
    next.set(s, this.release, rate);
    const { delay, attack, hold } = this;
    if (frame < delay) { this.attack = next.attack; this.hold = next.hold; this.decay = next.decay; }
    else if (frame < delay + attack) { this.hold = next.hold; this.decay = next.decay; }
    else if (frame < delay + attack + hold) this.decay = next.decay;
    this.sustainCb = next.sustainCb;
  }

  gain(frame, noteOff) {
    if (frame < noteOff) return this.held(frame);
    const from = this.held(noteOff), fallCb = Math.trunc((frame - noteOff) * 960 / this.release);
    return fallCb >= 960 ? 0 : Math.floor(from * gainOfCb(fallCb) / 32768);
  }

  held(frame) {
    if (frame < this.delay) return 0;
    let f = frame - this.delay;
    if (f < this.attack) return Math.trunc(f * 32768 / this.attack);
    f -= this.attack;
    if (f < this.hold) return 32768;
    f -= this.hold;
    return gainOfCb(Math.min(this.sustainCb, Math.trunc(f * 960 / this.decay)));
  }
}

/** AudioEffects.CutoffCoefficientCenti (Q15), an integer series of e^x in Q24. */
export function cutoffCoefficient(hz, rate) {
  const centi = Math.min(Math.trunc(INT_MAX / 2), hz * 100);
  const x = Math.trunc(105414357 * clamp(centi, 100, (Math.trunc(rate / 2) - 1) * 100) / (rate * 100));
  let sum = 2 ** 24, term = 2 ** 24;
  for (let k = 1; k < 40 && term > 0; k++) {
    term = Math.floor(Math.trunc(term * x / k) / 2 ** 24);
    sum += term;
  }
  return 32768 - Math.trunc(32768 * 2 ** 24 / sum);
}

// Sf2Voice.AntiAlias: four one-pole low passes in a row over a whole sample
function antiAlias(source, alpha, extraBits) {
  const y = new Int32Array(source.length), top = 32767 * 2 ** extraBits, bottom = -32768 * 2 ** extraBits;   // sample-math-ok: a whole power of two is exact
  let a = 0, b = 0, c = 0, d = 0;
  for (let i = 0; i < source.length; i++) {
    a += shr15(alpha * (source[i] - a)); b += shr15(alpha * (a - b)); c += shr15(alpha * (b - c)); d += shr15(alpha * (c - d));
    y[i] = clamp(d, bottom, top);
  }
  return y;
}

// Sf2Voice.GainOfAttenuation
const gainOfAttenuation = (cb) => Math.floor(centsToRatioQ16(-Math.trunc(cb * 199315 / 10000)) / 2);

/** What a voice gives at one frame (Sf2Frame), one object reused for every frame. */
export const blankFrame = () => ({ left: 0, right: 0, refLeft: 0, refRight: 0, sendLeft: 0, sendRight: 0, chorusLeft: 0, chorusRight: 0, heard: false });

/** A control lane of a channel (MidiControlLane): events { sample, kind, data1, data2 } sorted by sample; the state before each and the next stop and release. */
export function controlLane(events) {
  const n = events.length, before = new Array(n + 1), nextStop = new Int32Array(n + 1), nextRelease = new Int32Array(n + 1);
  let st = { volume: 127, expression: 127, bend: 8192, pedalDown: false };
  for (let i = 0; i < n; i++) {
    before[i] = st;
    const ev = events[i];
    if (ev.kind === 'bend') st = { ...st, bend: ev.data1 | ev.data2 << 7 };
    else if (ev.kind !== 'cc') { /* pressure: no lane state */ }
    else if (ev.data1 === 7) st = { ...st, volume: ev.data2 };
    else if (ev.data1 === 11) st = { ...st, expression: ev.data2 };
    else if (ev.data1 === 64) st = { ...st, pedalDown: ev.data2 >= 64 };
    else if (ev.data1 === 121) st = { volume: 127, expression: 127, bend: 8192, pedalDown: false };
  }
  before[n] = st;
  let stop = n, release = n;
  for (let i = n - 1; i >= 0; i--) {
    const ev = events[i];
    if (ev.kind === 'cc' && (ev.data1 === 120 || ev.data1 === 123)) stop = i;
    if (ev.kind === 'cc' && (ev.data1 === 120 || ev.data1 === 121 || (ev.data1 === 64 && ev.data2 < 64))) release = i;
    nextStop[i] = stop; nextRelease[i] = release;
  }
  nextStop[n] = n; nextRelease[n] = n;
  const lowerBound = (sample) => {
    let lo = 0, hi = n;
    while (lo < hi) { const mid = lo + ((hi - lo) >> 1); if (events[mid].sample < sample) lo = mid + 1; else hi = mid; }
    return lo;
  };
  return { events, before, nextStop, nextRelease, lowerBound };
}

const NO_EVENTS = [], NO_LANE = Object.freeze({ volume: 127, expression: 127, bend: 8192 });

/**
 * One voice of a SoundFont zone (Sf2Voice). `plan`: { font, rate, gainQ15, stereo }; `n`: { region, pitch, velocity, start, duration, lane, pan, cut,
 * fine, rel, slidePath, chokeAt }; `length`: the frames of the take (a live note: as long as it is held).
 */
export class Sf2Voice {
  constructor(plan, n, length) {
    const region = n.region, font = plan.font;
    this.region = region; this.font = font; this.poolIndex = -1;   // the region's place in a live stream's pool
    this.gainQ15 = plan.gainQ15; this.outputRate = plan.rate; this.stereo = plan.stereo;
    this.math = plan.math ?? PLATFORM_MATH;   // the block's maths (#2515)
    this.channel = new Sf2Controllers();
    this.note = blankSettings(); this.previous = blankSettings(); this.scratch = settingsScratch(region);
    this.modEnvelope = new Sf2ModEnvelope(); this.nextModEnvelope = new Sf2ModEnvelope();
    this.volEnvelope = new Sf2VolEnvelope(); this.nextVolEnvelope = new Sf2VolEnvelope();
    this.modLfo = new Sf2Lfo(); this.vibLfo = new Sf2Lfo();
    const header = font.samples[region.sample];
    this.headerRate = header.rate;
    this.source = sampleFrames(font, region.sample);
    this.extraBits = font.extraBits;
    this.sampleStart = region.start - header.start; this.sampleEnd = region.end - header.start;
    this.loopStart = region.loopStart - header.start; this.loopEnd = region.loopEnd - header.start;
    this.assign(n, length);
  }

  /**
   * The voice plays another note of the same region: everything is set again as by the constructor, into the objects it already has (a live note
   * takes a voice from the pool of its stream, so striking keys makes no garbage once each region has its voices).
   */
  assign(n, length) {
    const region = this.region, font = this.font;
    this.basePitch = n.pitch; this.baseVelocity = n.velocity; this.start = n.start; this.heldFor = n.duration;
    this.lane = n.lane ?? null; this.notePan = n.pan ?? 0; this.noteCut = n.cut ?? 100; this.noteFine = n.fine ?? 0; this.noteRel = n.rel ?? -1;
    this.slidePath = n.slidePath ?? null; this.chokeAt = n.chokeAt ?? INT_MAX; this.length = length;
    let p = this.basePitch, v = this.baseVelocity;
    if (region.gens[46] >= 0 && region.gens[46] <= 127) p = region.gens[46];
    if (region.gens[47] >= 1 && region.gens[47] <= 127) v = region.gens[47];
    const source = this.source;
    const settings = noteSettings(region, p, v, null, this.note, this.scratch);
    const ratioQ16 = centsToRatioQ16((p - region.root) * settings.scaleTuning + settings.tuneCents);
    const step = Math.max(1, Math.trunc(ratioQ16 * this.headerRate / this.outputRate));
    this.read = source;
    if (step > 69468) {
      // a note that reads its sample faster than the output reads a low-passed copy (cached per sample and cutoff, as the build's bank does)
      const rate = this.headerRate, cutoffHz = Math.max(20, Math.trunc(rate * 65536 * 9 / (20 * step)));
      const alpha = cutoffCoefficient(Math.min(Math.trunc(rate / 2) - 1, Math.trunc(cutoffHz * 230 / 100)), rate);
      let bySample = font.smoothed.get(region.sample);
      if (!bySample) { bySample = new Map(); font.smoothed.set(region.sample, bySample); }
      let low = bySample.get(alpha);
      if (!low) { low = antiAlias(source, alpha, this.extraBits); bySample.set(alpha, low); }
      this.read = low;
    }
    this.reset();
  }

  get done() { return this.isDone; }

  /** Sf2Voice.Reset: back to before the first frame. */
  reset() {
    const region = this.region, gens = region.gens, rate = this.outputRate;
    this.frame = 0; this.isDone = false;
    this.pitch = this.basePitch; this.velocity = this.baseVelocity; this.duration = this.heldFor;
    if (gens[46] >= 0 && gens[46] <= 127) this.pitch = gens[46];
    if (gens[47] >= 1 && gens[47] <= 127) this.velocity = gens[47];
    const note = noteSettings(region, this.pitch, this.velocity, null, this.note, this.scratch);
    const ratioQ16 = centsToRatioQ16((this.pitch - region.root) * note.scaleTuning + note.tuneCents);
    this.stepQ16 = Math.max(1, Math.trunc(ratioQ16 * this.headerRate / rate));
    this.release = this.noteRel >= 0 ? Math.max(1, Math.trunc(this.noteRel * rate / 1000))
      : Math.max(Math.trunc(rate / 100), framesOf(note.volReleaseTc, rate));
    this.antiClickAttack = Math.max(1, Math.trunc(rate * 4 / 1000));
    this.modEnvelope.set(note, rate);
    this.loopUntilRelease = gens[54] === 3;
    this.modLfo.set(note.lfoModDelay, note.lfoModFreq, rate);
    this.vibLfo.set(note.lfoVibDelay, note.lfoVibFreq, rate);
    this.lfoCents = 0; this.appliedLfoCents = UNSET; this.lfoVolumeQ15 = 32768;
    this.volEnvelope.set(note, this.release, rate);
    const lane = this.lane, start = this.start;
    let noteOff = start + this.duration;
    this.eventIndex = lane ? lane.lowerBound(start) : 0;
    if (lane) {
      const evs = lane.events, stopIndex = lane.nextStop[this.eventIndex];
      if (stopIndex < evs.length && evs[stopIndex].sample < noteOff) noteOff = Math.max(start + 1, evs[stopIndex].sample);
      const offIndex = lane.lowerBound(noteOff);
      if (lane.before[offIndex].pedalDown) {
        const releaseIndex = lane.nextRelease[offIndex];
        if (releaseIndex < evs.length) noteOff = Math.max(start + 1, evs[releaseIndex].sample);
      }
      // sostenuto (controller 66): pressed while this note sounds, it holds the note until it is let go
      for (let i = this.eventIndex; i < evs.length && evs[i].sample < noteOff; i++) {
        const press = evs[i];
        if (press.kind !== 'cc' || press.data1 !== 66 || press.data2 < 64) continue;
        let up = this.length;
        for (let j = i + 1; j < evs.length; j++) {
          const u = evs[j];
          if (u.kind === 'cc' && ((u.data1 === 66 && u.data2 < 64) || u.data1 === 120 || u.data1 === 121 || u.data1 === 123)) { up = u.sample; break; }
        }
        noteOff = Math.max(noteOff, up);
        break;
      }
    }
    this.duration = Math.max(1, noteOff - start);
    this.chokeFade = Math.max(1, Math.trunc(rate / 200));
    this.frames = Math.min(Math.min(this.length - Math.max(0, start), this.duration + this.release),
      this.chokeAt === INT_MAX ? INT_MAX : this.chokeAt + this.chokeFade);
    this.phaseQ16 = this.sampleStart * 65536;
    this.velocityQ15 = gainOfAttenuation(note.attenuationCb);
    this.referenceQ15 = this.velocityQ15;
    const initial = lane ? lane.before[this.eventIndex] : NO_LANE;
    this.volume = initial.volume; this.expression = initial.expression;
    const fine = this.noteFine;
    this.bend = fine !== 0 && Math.trunc((initial.bend - 8192) * 200 / 8192) === fine ? initial.bend
      : fine !== 0 ? clamp(8192 + Math.trunc(fine * 8192 / 200), 0, 16383) : initial.bend;
    this.appliedBend = UNSET; this.appliedGlide = UNSET;
    const controls = lane ? lane.events : NO_EVENTS;
    this.controls = controls;
    this.modulation = 0;
    this.brightness = this.noteCut !== 100 ? clamp(64 + Math.trunc((this.noteCut - 100) * 64 / 100), 0, 64) : 64;
    this.appliedVibrato = UNSET; this.vibrato = 0;
    for (let c = 0; c < this.eventIndex && c < controls.length; c++) {
      if (controls[c].kind !== 'cc') continue;
      if (controls[c].data1 === 1) this.modulation = controls[c].data2;
      else if (controls[c].data1 === 74) this.brightness = controls[c].data2;
    }
    const channel = this.channel;
    channel.clear();
    if (this.notePan !== 0) channel.cc[10] = clamp(64 + Math.trunc(this.notePan * 63 / 100), 1, 127);
    for (let c = 0; c < this.eventIndex && c < controls.length; c++) channel.feed(controls[c], this.pitch);
    let softValue = channel.cc[67];
    for (let c = this.eventIndex; c < controls.length && controls[c].sample <= start; c++) {
      if (controls[c].kind === 'cc' && controls[c].data1 === 67) softValue = controls[c].data2;
    }
    this.softCb = softValue >= 64 ? 40 : 0;
    this.softCents = this.softCb > 0 ? 1200 : 0;
    channel.cc[7] = this.volume; channel.cc[11] = this.expression; channel.pitchWheel = this.bend;
    this.liveChanged = false;
    // a zone of a soundfont reads its channel through its modulators; the envelopes and LFOs above keep the settings without controllers, as the build does
    noteSettings(region, this.pitch, this.velocity, channel, this.note, this.scratch);
    this.velocityQ15 = gainOfAttenuation(this.note.attenuationCb + this.softCb);
    this.lfoPitch = this.note.lfoModToPitch !== 0 || this.note.lfoVibToPitch !== 0 || this.note.modEnvToPitchCents !== 0;
    this.lowpass = 0;
    // the filter's doubles live in a Float64Array (a1, a2, a3, ic1, ic2, k, gain): a store into it never boxes a number, so the voice makes no garbage
    this.svf ??= new Float64Array(7);
    this.svf.fill(0);
    this.filterOn = false; this.filterCentsNow = UNSET;
    this.setQ();
    this.panController = this.notePan !== 0 ? clamp(64 + Math.trunc(this.notePan * 63 / 100), 1, 127) : 64;
    for (let c = 0; c < this.eventIndex && c < controls.length; c++) {
      if (controls[c].kind === 'cc' && controls[c].data1 === 10) this.panController = controls[c].data2;
    }
  }

  setQ() {
    const q = filterQ(this.math, this.note.filterQCb);
    this.svf[5] = 1 / q;
    this.svf[6] = q > 1 ? 1 / Math.sqrt(q) : 1;
  }

  /** Sf2Voice.Next: the next frame into `f` (only when f.heard); false when the voice has ended. */
  next(f) {
    if (this.isDone || this.frame >= this.frames) { this.isDone = true; return false; }
    const frame = this.frame, target = this.start + frame;
    if (target < 0 || target >= this.length) { this.frame++; f.heard = false; return true; }
    const controls = this.controls;
    while (this.eventIndex < controls.length && controls[this.eventIndex].sample <= target) {
      const ev = controls[this.eventIndex++];
      if (ev.kind === 'bend') this.bend = ev.data1 | ev.data2 << 7;
      else if (ev.kind !== 'cc') { /* pressure: through the channel */ }
      else if (ev.data1 === 7) this.volume = ev.data2;
      else if (ev.data1 === 11) this.expression = ev.data2;
      else if (ev.data1 === 1) this.modulation = ev.data2;
      else if (ev.data1 === 74) this.brightness = ev.data2;
      else if (ev.data1 === 10) this.panController = ev.data2;
      else if (ev.data1 === 121) { this.volume = 127; this.expression = 127; this.bend = 8192; this.modulation = 0; this.brightness = 64; }
      this.channel.feed(ev, this.pitch);
      this.liveChanged = true;
    }
    const looping = this.region.loop && !(this.loopUntilRelease && frame >= this.duration);
    let sourceIndex = Math.floor(this.phaseQ16 / 65536);
    if (looping && sourceIndex >= this.loopEnd) { sourceIndex = this.loopStart; this.phaseQ16 = sourceIndex * 65536; }
    if (sourceIndex < this.sampleStart || sourceIndex >= this.sampleEnd) { this.isDone = true; return false; }
    let next = sourceIndex + 1;
    if (looping && next >= this.loopEnd) next = this.loopStart;
    else if (next >= this.sampleEnd) next = this.sampleEnd - 1;
    const fraction = this.phaseQ16 % 65536, read = this.read;
    let interpolated = Math.floor((read[sourceIndex] * (65536 - fraction) + read[next] * fraction) / 65536);
    let env = this.volEnvelope.gain(frame, this.duration);
    if (frame < this.antiClickAttack) env = Math.trunc(env * frame / this.antiClickAttack);
    if (frame >= this.chokeAt) env = Math.trunc(env * Math.max(0, this.chokeAt + this.chokeFade - frame) / this.chokeFade);
    const tailFade = Math.max(1, Math.trunc(this.headerRate / 500));
    if (!looping && this.sampleEnd - sourceIndex < tailFade) env = Math.trunc(env * (this.sampleEnd - sourceIndex) / tailFade);
    if (this.brightness < 64) {
      const alpha = 2048 + Math.trunc(this.brightness * this.brightness * (32768 - 2048) / (63 * 63));
      this.lowpass += shr15((interpolated - this.lowpass) * alpha);
      interpolated = this.lowpass;
    }
    if ((frame & 15) === 0) this.modulate(frame);
    if (this.filterOn) {
      const svf = this.svf, ic1 = svf[3], ic2 = svf[4];
      const v3 = interpolated - ic2, v1 = (svf[0] * ic1) + (svf[1] * v3), v2 = ic2 + (svf[1] * ic1) + (svf[2] * v3);
      svf[3] = (2 * v1) - ic1;
      svf[4] = (2 * v2) - ic2;
      interpolated = roundEven(v2 * svf[6]);
    } else {
      this.svf[3] = 0;
      this.svf[4] = interpolated;
    }
    const eb = 2 ** this.extraBits, lfoVol = this.lfoVolumeQ15;   // sample-math-ok: a whole power of two is exact
    let sample = Math.floor(shr15(interpolated * this.velocityQ15) / eb);
    sample = shr15(sample * 32768);
    sample = shr15(sample * this.gainQ15);
    sample = shr15(sample * env);
    if (lfoVol !== 32768) sample = shr15(sample * lfoVol);
    const voiced = sample;
    let reference = sample;
    if (this.referenceQ15 !== this.velocityQ15) {
      reference = Math.floor(shr15(interpolated * this.referenceQ15) / eb);
      reference = shr15(reference * 32768);
      reference = shr15(reference * this.gainQ15);
      reference = shr15(reference * env);
      if (lfoVol !== 32768) reference = shr15(reference * lfoVol);
    }
    const reverb = this.note.reverbPermille, chorus = this.note.chorusPermille;
    f.heard = true;
    if (!this.stereo) {
      f.left = voiced; f.refLeft = reference;
      f.sendLeft = reverb > 0 ? Math.trunc(voiced * reverb / 1000) : 0;
      f.chorusLeft = chorus > 0 ? Math.trunc(voiced * chorus / 1000) : 0;
      f.right = 0; f.refRight = 0; f.sendRight = 0; f.chorusRight = 0;
    } else {
      const position = clamp(Math.trunc(this.note.panPermille * 32 / 500), -32, 32), lg = PAN_LEFT[position + 32], rg = PAN_RIGHT[position + 32];
      const left = shr15(voiced * lg), right = shr15(voiced * rg);
      f.left = left; f.right = right;
      f.refLeft = shr15(reference * lg); f.refRight = shr15(reference * rg);
      f.sendLeft = reverb > 0 ? Math.trunc(left * reverb / 1000) : 0;
      f.sendRight = reverb > 0 ? Math.trunc(right * reverb / 1000) : 0;
      f.chorusLeft = chorus > 0 ? Math.trunc(left * chorus / 1000) : 0;
      f.chorusRight = chorus > 0 ? Math.trunc(right * chorus / 1000) : 0;
    }
    this.vibrato = 0;   // a soundfont zone has the modulation wheel in its vibrato LFO (its modulator), not as the hand-made vibrato
    const glide = this.slidePath ? glideCents(this.pitch, target, this.slidePath) : 0;
    if (this.bend !== this.appliedBend || this.vibrato !== this.appliedVibrato || glide !== this.appliedGlide || this.lfoCents !== this.appliedLfoCents) {
      const bendCents = this.vibrato + glide + this.lfoCents;
      this.appliedVibrato = this.vibrato;
      this.appliedLfoCents = this.lfoCents;
      const n = this.note, ratio = centsToRatioQ16((this.pitch - this.region.root) * n.scaleTuning + n.tuneCents + bendCents);
      this.stepQ16 = Math.max(1, Math.trunc(ratio * this.headerRate / this.outputRate));
      this.appliedBend = this.bend;
      this.appliedGlide = glide;
    }
    this.phaseQ16 += this.stepQ16;
    this.frame++;
    return true;
  }

  // every 16 frames: the settings again after a controller changed, the LFOs and the modulation envelope on pitch, volume and the filter
  modulate(frame) {
    const rate = this.outputRate;
    if (this.liveChanged) {
      this.liveChanged = false;
      const previous = this.note;
      this.note = this.previous; this.previous = previous;
      const note = noteSettings(this.region, this.pitch, this.velocity, this.channel, this.note, this.scratch);
      this.velocityQ15 = gainOfAttenuation(note.attenuationCb + this.softCb);
      if (!sameLfos(note, previous)) {
        this.modLfo.retune(note.lfoModDelay, note.lfoModFreq, rate, frame);
        this.vibLfo.retune(note.lfoVibDelay, note.lfoVibFreq, rate, frame);
      }
      if (!sameModEnv(note, previous)) this.modEnvelope.follow(note, rate, frame, this.duration, this.nextModEnvelope);
      if (!sameVolTimes(note, previous)) this.volEnvelope.follow(note, rate, frame, this.duration, this.nextVolEnvelope);
      this.lfoPitch = note.lfoModToPitch !== 0 || note.lfoVibToPitch !== 0 || note.modEnvToPitchCents !== 0;
      if (!this.lfoPitch) this.lfoCents = 0;
      if (note.lfoModToVolume === 0) this.lfoVolumeQ15 = 32768;
      this.setQ();
      this.filterCentsNow = UNSET;
      this.appliedBend = UNSET;
    }
    const note = this.note, modLfoNow = this.modLfo.at(frame);
    if (this.lfoPitch) {
      this.lfoCents = Math.trunc((note.lfoModToPitch * modLfoNow + note.lfoVibToPitch * this.vibLfo.at(frame)
        + note.modEnvToPitchCents * this.modEnvelope.level(frame, this.duration)) / 32768);
    }
    if (note.lfoModToVolume !== 0) this.lfoVolumeQ15 = gainOfCb(Math.trunc(-note.lfoModToVolume * modLfoNow / 32768));
    const cents = note.filterCents - this.softCents + Math.trunc(note.modEnvToFilterCents * this.modEnvelope.level(frame, this.duration) / 32768)
      + Math.trunc(note.lfoModToFilter * modLfoNow / 32768);
    if (cents !== this.filterCentsNow) { this.filterCentsNow = cents; this.setFilter(cents); }
  }

  setFilter(cents) {
    const g = filterG(this.math, this.outputRate, cents);
    if (g < 0) { this.filterOn = false; return; }
    const svf = this.svf, a1 = 1 / (1 + (g * (g + svf[5]))), a2 = g * a1;
    svf[0] = a1; svf[1] = a2; svf[2] = g * a2;
    this.filterOn = true;
  }
}

/** Math.Round of .NET (half to even). */
export function roundEven(x) {
  const lower = Math.floor(x), fraction = x - lower;
  return fraction < 0.5 ? lower : fraction > 0.5 ? lower + 1 : lower % 2 === 0 ? lower : lower + 1;
}
