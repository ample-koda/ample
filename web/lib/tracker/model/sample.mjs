// The twin of src/Ample.Tracker/Model/TrackerSample.cs: the same names, the same order of work, the same bits.

// What a sample holds.
export const SampleEncoding = Object.freeze({
  // 8 bits: the values are -128 to 127.
  Pcm8: 0,
  // 16 bits.
  Pcm16: 1,
  // Twelve bytes for the FM chip and no sound.
  Opl: 2,
});

// How a file packed a sample.
export const SampleStorage = Object.freeze({
  // As it is.
  Raw: 0,
  // Differences.
  Delta: 1,
  // Impulse Tracker 2.14 packing.
  It214: 2,
  // Impulse Tracker 2.15 packing.
  It215: 3,
  // ModPlug's 4-bit packing.
  Adpcm4: 4,
  // Ogg Vorbis.
  Vorbis: 5,
});

// How the file stored a sample; only an export looks at it.
export function sampleSource(storage, unsigned = false, bigEndian = false) {
  return { storage, unsigned, bigEndian };
}

// How a loop turns.
export const LoopKind = Object.freeze({
  // From the end to the start.
  Forward: 0,
  // Forth and back.
  PingPong: 1,
});

// A loop in frames; End is the first frame that is not in it. OneShotFirst: the whole sample plays once first (ProTracker).
export function trackerLoop(start, end, kind = LoopKind.Forward, oneShotFirst = false) {
  return { start, end, kind, oneShotFirst };
}

// The waves of the vibrato that a sample has by itself.
export const VibratoWave = Object.freeze({
  // Sine.
  Sine: 0,
  // Falling saw.
  RampDown: 1,
  // Square.
  Square: 2,
  // Random.
  Random: 3,
  // Rising saw (FT2).
  RampUp: 4,
});

// The vibrato that a sample has by itself: speed, depth, and how fast it comes in.
export function autoVibrato(speed = 0, depth = 0, sweep = 0, wave = VibratoWave.Sine) {
  return { speed, depth, sweep, wave };
}

// One sample.
export function trackerSample(init = {}) {
  return {
    // The name.
    name: '',
    // The file name in the module.
    fileName: '',
    // What it holds.
    encoding: 0,
    // 1 or 2.
    channels: 1,
    // The length.
    frames: 0,
    // The frames, interleaved; an 8-bit value stays -128 to 127.
    data: new Int16Array(0),
    // The rate at which C-5 plays it, in Hz.
    c5Rate: 8363,
    // XM: semitones up.
    relativeNote: 0,
    // MOD: -8 to 7; XM: -128 to 127 (1/128 semitone).
    finetune: 0,
    // The volume a note starts with, 0 to 64.
    volume: 64,
    // A volume on top of that, 0 to 64.
    globalVolume: 64,
    // The pan a note starts with, 0 to 256, or null.
    pan: null,
    // The loop.
    loop: null,
    // The loop while the key is held.
    sustain: null,
    // Its own vibrato.
    vibrato: autoVibrato(),
    // Up to nine places in frames; empty is every 2048 frames.
    cues: [],
    // The FM sound, for Opl.
    opl: null,
    // The path of a sample outside the module, as the file has it; never opened by the core.
    externalPath: null,
    // The sound is not here: outside the module, or packed in a way that could not be read.
    missing: false,
    // How the file stored it.
    source: sampleSource(SampleStorage.Raw),
    // The path in the tracker text; empty for a module that never was one.
    textPath: '',
    // The hash of the frames, lower-case hex; empty without sound.
    sha256: '',
    ...init,
  };
}

export const TrackerSampleK = {
  Empty: trackerSample(),
};
