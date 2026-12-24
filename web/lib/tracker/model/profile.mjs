// The twin of src/Ample.Tracker/Model/TrackerProfile.cs: the same names, the same order of work, the same bits.
import { TrackerFormat } from './enums.mjs';
import { Quirk } from './quirk.mjs';

// What a period is and how it moves.
export const PitchLaw = Object.freeze({
  // ProTracker: the period table.
  AmigaPeriods: 0,
  // FT2 with Amiga periods.
  Ft2Amiga: 1,
  // FT2 with 64 steps per semitone.
  Ft2Linear: 2,
  // ST3: four times the Amiga period.
  St3Periods: 3,
  // IT and OpenMPT: the pitch in Hz, moved by ratios.
  ItLinear: 4,
  // IT with Amiga periods.
  ItPeriods: 5,
  // Older OpenMPT: the pitch in Hz, moved by Hz.
  HertzPeriods: 6,
});

// How speed and tempo make a tick.
export const TempoMode = Object.freeze({
  // 2.5 seconds divided by the tempo.
  Classic: 0,
  // One second divided by the tempo.
  Alternative: 1,
  // The tempo is beats per minute, with the rows per beat.
  Modern: 2,
});

// How loud and how wide voices add up.
export const MixLaw = Object.freeze({
  // ModPlug: the level falls with the number of channels.
  Original: 0,
  // OpenMPT 1.17 RC1.
  Rc1: 1,
  // OpenMPT 1.17 RC2.
  Rc2: 2,
  // OpenMPT 1.17 RC3.
  Rc3: 3,
  // IT and ST3: a fixed level, linear pan.
  Compatible: 4,
  // The same with the square root pan of FT2.
  CompatibleFt2: 5,
});

// How the samples of an instrument are read; the numbers are those of OpenMPT's files.
export const ResamplingChoice = Object.freeze({
  // As the song.
  Default: 0,
  // Without interpolation.
  Nearest: 1,
  // Linear.
  Linear: 2,
  // Cubic.
  Cubic: 3,
  // Sinc without a filter.
  Sinc8: 4,
  // Sinc with a filter for downward steps.
  Sinc8LowPass: 5,
  // The Paula chip.
  Amiga: 6,
});

// How volumes glide.
export const RampLaw = Object.freeze({
  // 363 us up, 952 us down.
  Standard: 0,
  // 5 ms.
  Ft2: 1,
  // Only a cut glides (Paula).
  None: 2,
});

// The behaviours of old programs that are switched on: one byte, 0 or 1, per number of Quirk.
export function trackerQuirks(bits) {
  return { bits };
}

export const TrackerQuirksK = {
  None: trackerQuirks([...new Uint8Array(Quirk.Count)]),
};

// How a module plays: the behaviours of its program and the values of the whole song.
export function trackerProfile(init = {}) {
  return {
    // The profile's name.
    name: 'openmpt',
    // The format whose rules and letters hold.
    format: TrackerFormat.Mptm,
    // The behaviours that are on.
    quirks: TrackerQuirksK.None,
    // What pitch is.
    pitch: PitchLaw.ItLinear,
    // How ticks are made.
    tempo: 0,
    // Rows of a beat.
    rowsPerBeat: 4,
    // Rows of a measure.
    rowsPerMeasure: 16,
    // The weight of each row of a beat (2^24 is one); empty is even.
    swing: [],
    // How voices add up.
    mix: MixLaw.Compatible,
    // 0 to 256.
    globalVolume: 256,
    // The gain of samples.
    samplePreAmp: 48,
    // The gain of plugins.
    synthPreAmp: 48,
    // The width that the file gives, 0 to 128.
    panSeparation: 128,
    // The bend range that an IT header gives.
    pitchWheelDepth: 0,
    // False plays in the middle.
    stereo: true,
    // Pitch stays in the three octaves of an Amiga.
    amigaLimits: false,
    // Volume slides move on the first tick too (ST 3.00).
    fastVolumeSlides: false,
    // IT's old effects.
    oldEffects: false,
    // IT's compatible Gxx.
    compatibleGxx: false,
    // The filter goes up to 20 kHz.
    extendedFilterRange: false,
    // Tempo effects are speeds.
    vBlank: false,
    // Cells name instruments, not samples.
    instrumentMode: false,
    // The header flag that ST3 and IT use to skip silent voices; kept.
    playZeroVolume: false,
    // How samples are read when the song says.
    resampling: 0,
    // How volumes glide.
    ramp: 0,
    ...init,
  };
}
