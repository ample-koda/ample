// The twin of src/Ample.Tracker/Playing/Levels.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/MixLevels.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { TrackerFormat } from '../model/enums.mjs';
import { MixLaw } from '../model/profile.mjs';
import { Tables } from './tables.mjs';

// How loud one voice is by the mix law of the module: the gain at full volume on one side, as an exact fraction of full scale. The fixture
// GAIN-1 measures these numbers once against the reference; they are a change of unit and not a tolerance.

// The gain for a profile and a number of channels.
export function levelsOf(profile, channels) {
  let sample = profile.name === 'scream-tracker-3-gus' ? profile.samplePreAmp : levelsLoud(profile, profile.samplePreAmp);
  return (profile.mix === MixLaw.Rc3 ? sample / 64 : profile.mix === MixLaw.Compatible
    ? sample / 128 : profile.mix === MixLaw.CompatibleFt2 ? sample / 128 : sample / (2.0 * Tables.PreAmp[Math.trunc(Math.min(31,
    Math.max(1, channels)) / 2)]));
}

// A Scream Tracker song in mono is played softer; the reader calls what OpenMPT saved stereo.
export function levelsLoud(profile, preAmp) { return profile.format === TrackerFormat.S3m
  && !profile.stereo ? Math.floor((preAmp * 8 + 5) / 11.0) : preAmp; }

// The gain of a slot that plays notes, next to its own gain.
export function levelsOfPlugins(profile) {
  let loud = levelsLoud(profile, profile.synthPreAmp);
  return (profile.mix === MixLaw.Original ? loud / 100 : profile.mix === MixLaw.Rc1
    ? loud / 3200 : profile.mix === MixLaw.Rc2 ? loud / 200 : profile.mix === MixLaw.Rc3
    ? loud / 128 : profile.mix === MixLaw.Compatible ? loud / 192 : loud / 144);
}

// What the slots get of the full scale: the oldest laws hand them a softer sound, and make it as much louder behind them.
export function levelsInPlugins(profile) { return (profile.mix === MixLaw.Original ? 0.5 : profile.mix === MixLaw.Rc1 ? 0.0625 : 1); }

// The gain of the FM chip, which follows the gain of the plugins; 48 is as it is.
export function levelsOfOpl(profile) { return 6169.0 / 4096 * levelsLoud(profile, profile.synthPreAmp) / 48; }
