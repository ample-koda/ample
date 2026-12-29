// The twin of src/Ample.Tracker/Contract/TrackerPlayOptions.cs,
// src/Ample.Tracker/Playing/TrackerPlayOptions.Identity.cs: the same names, the same order of work, the same bits.
import { RationalK } from '../model/rational.mjs';

// What happens after the last row.
export const TrackerTail = Object.freeze({
  // Silence at the last row's end.
  Cut: 0,
  // Until every voice is silent, at most TailSeconds; with active plugins always TailSeconds.
  Ring: 1,
});

// How sample values between two frames are made.
export const TrackerInterpolation = Object.freeze({
  // As the module's own program, or as the module says.
  Song: 0,
  // The nearest frame.
  None: 1,
  // A line between two frames.
  Linear: 2,
  // Four frames.
  Cubic: 3,
  // Eight frames, the cleanest.
  Sinc8: 4,
  // The Paula chip with the filter of an Amiga 500.
  Amiga500: 5,
  // The Paula chip with the filter of an Amiga 1200.
  Amiga1200: 6,
});

// How long a tick is when it does not take a whole number of frames.
export const TrackerTicks = Object.freeze({
  // What is left over goes to the next tick, so a song has one length at every rate.
  Exact: 0,
  // As OpenMPT: the classic and the alternative tempo throw it away at every tick, so the song is a little faster; the modern tempo saves it up.
  OpenMpt: 1,
});

// How fast volumes glide, which keeps a voice from clicking.
export const TrackerRamping = Object.freeze({
  // As the profile.
  Song: 0,
  // Volumes jump.
  Off: 1,
  // As the profile, also where it would jump.
  Short: 2,
  // 5 ms.
  Long: 3,
});

// A note from outside the patterns, at an exact frame. Channel 1 to 64 is a virtual channel after the module's own. Off releases the
// channel; a repeating sample without an instrument, which nothing else ends, is then cut. cents bends the note, -12000 to 12000. An empty cell
// that is no off gives only a new bend to the note that sounds on the channel, from the next tick on.
export function trackerOutsideNote(frame, channel, cell, off, cents = 0) {
  return { frame, channel, cell, off, cents };
}

// What AMPLE can steer while a module plays.
export const TrackerControl = Object.freeze({
  // A factor from 0 to 8, per frame.
  Gain: 0,
  // -1 to 1, added, per frame.
  Pan: 1,
  // Cents, added, read at the start of a tick.
  Pitch: 2,
  // -127 to 127, added, read at the start of a tick.
  Cutoff: 3,
});

export function trackerPlayOptions(init = {}) {
  return {
    // Frames per second, 8000 to 192000.
    sampleRate: 44100,
    // The subsong, from 0.
    sequence: 0,
    // The order where play begins.
    startOrder: 0,
    // The row where play begins.
    startRow: 0,
    // Play stops before this order and EndRow; -1 is the song's own end.
    endOrder: -1,
    // The row of EndOrder.
    endRow: 0,
    // Passes after the first; -1 is without end, up to MaxFrames.
    repeats: 0,
    // The most frames.
    maxFrames: 1 * 2 ** 28,
    // What follows the last row.
    tail: TrackerTail.Ring,
    // The longest tail, in seconds.
    tailSeconds: 10,
    // The profile, or auto for the module's own.
    profile: 'auto',
    // How samples are read.
    interpolation: 0,
    // Width in percent, 0 to 200.
    stereoSeparation: 100,
    // How volumes glide.
    ramping: 0,
    // What becomes of the part of a frame that a tick has too much.
    ticks: 0,
    // The seed of random swing and random waves.
    seed: 0,
    // 1/4 to 4: changes time and not pitch.
    tempoFactor: RationalK.One,
    // Where the ticks of the steady clock (TempoFactor) really fall when the tempo of the song around it changes: [{ steady, frame }]; empty: nowhere else.
    tempoMap: [],
    // Whether the pitch goes along with tempoMap, as on a tape.
    tempoMapMovesPitch: false,
    // 1/4 to 4: changes pitch and not time.
    pitchFactor: RationalK.One,
    // Per channel 0 (none) or lane 1 to 8; empty is no lanes.
    laneOfChannel: [],
    // Per instrument; wins over the lane of the channel.
    laneOfInstrument: [],
    // Notes from outside, sorted by frame, then channel.
    notes: [],
    // False: the clock runs at the first speed and tempo and only Notes play.
    playPatterns: true,
    // A bit per instrument (bit 0 of the first word is number 1) that plays without sound.
    silentInstruments: [],
    // A bit per channel (bit 0 is channel 1).
    mutedChannels: [],
    // A bit per channel; when any is set only those sound.
    soloChannels: [],
    ...init,
  };
}
