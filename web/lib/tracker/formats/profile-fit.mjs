// The twin of src/Ample.Tracker/Formats/ProfileFit.cs: the same names, the same order of work, the same bits.
import { extensionWriterHasMacros } from './extension-writer.mjs';
import { openMptExtensionsLevel } from './open-mpt-extensions.mjs';
import { rulesInUseOf } from './rules-in-use.mjs';
import { TrackerEffect } from '../model/cell.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { PitchLaw } from '../model/profile.mjs';
import { profilesFromBits, profilesOf, profilesStoredBits, profilesWith } from '../model/profiles.mjs';
import { Quirk, quirkNames } from '../model/quirk.mjs';

// Works out what a file of a flavour says about the rules and the settings of a song. What it has no place for is what the program of that
// name has.

// The name that a MOD with a number of channels gets: it has no place for one, a reader goes by its mark.
export function profileFitModName(name, channels, patterns) {
  if (name === 'startrekker' && patterns <= 64 && (channels === 4 || channels === 8)) return name;
  if (channels !== 4 || name === 'mod-pc') return 'mod-pc';
  return 'protracker-2.3';
}

// The profile as it is read back from a file that is no MOD.
export function profileFitOf(p, rules) {
  let made = profilesOf(p.name) ?? profilesOf(rules.profile);
  switch (rules.format) {
    case TrackerFormat.S3m:
      let gain = Math.min(127, Math.max(16, p.samplePreAmp));
      return ({ ...made, globalVolume: Math.min(64, Math.max(0, Math.trunc(p.globalVolume / 4))) * 4,
        samplePreAmp: gain === 18 && !p.stereo ? 32 : gain, stereo: p.stereo, amigaLimits: p.amigaLimits,
        fastVolumeSlides: p.fastVolumeSlides });
    case TrackerFormat.Xm:
      made = ({ ...made, pitch: p.pitch === PitchLaw.Ft2Amiga ? PitchLaw.Ft2Amiga : PitchLaw.Ft2Linear,
        extendedFilterRange: p.extendedFilterRange });
      return rules.extended ? profileFitExtended(made, p) : made;
    default:
      made = ({ ...made, pitch: p.pitch === PitchLaw.ItPeriods ? PitchLaw.ItPeriods : PitchLaw.ItLinear, stereo: p.stereo,
        instrumentMode: p.instrumentMode, oldEffects: p.oldEffects, compatibleGxx: p.compatibleGxx,
        extendedFilterRange: p.extendedFilterRange, globalVolume: Math.min(128, Math.max(0, Math.trunc(p.globalVolume / 2))) * 2,
        samplePreAmp: Math.min(128, Math.max(0, p.samplePreAmp)), panSeparation: Math.min(128, Math.max(0, p.panSeparation)),
        pitchWheelDepth: Math.min(255, Math.max(0, p.pitchWheelDepth)), rowsPerBeat: Math.min(255, Math.max(0, p.rowsPerBeat)),
        rowsPerMeasure: Math.min(255, Math.max(0, p.rowsPerMeasure)) });
      return rules.extended ? profileFitExtended(made, p) : made;
  }
}

// What the list of OpenMPT behind the file adds. The pitch in Hz is one of the behaviours there.
export function profileFitExtended(made, p) {
  let hertz = p.pitch === PitchLaw.HertzPeriods ? profilesWith(p, Quirk.PeriodsAreHertz, true) : p;
  return ({ ...made, quirks: profilesFromBits(profilesStoredBits(hertz.quirks)), tempo: p.tempo, rowsPerBeat: Math.min(ModelLimits.Rows,
    Math.max(0, p.rowsPerBeat)), rowsPerMeasure: Math.min(ModelLimits.Rows, Math.max(0, p.rowsPerMeasure)), swing: profileFitSwingFor(p), mix: p.mix,
    globalVolume: Math.min(256, Math.max(0, p.globalVolume)), samplePreAmp: Math.min(2000, Math.max(0, p.samplePreAmp)),
    synthPreAmp: Math.min(2000, Math.max(0, p.synthPreAmp)), resampling: p.resampling });
}

// The weights as a file has them: one for each row of a beat, because a reader cuts or fills the list to that length.
export function profileFitSwingFor(p) {
  let swing = new Uint32Array(p.swing);
  let rows = Math.min(ModelLimits.Rows, Math.max(1, p.rowsPerBeat));
  if (swing.length === 0 || swing.length === rows) return p.swing;
  let fitted = new Uint32Array(rows);
  for (let i = 0; i < rows; i++) fitted[i] = swing[i % swing.length];
  return [...openMptExtensionsLevel(fitted)];
}

// Tells what the file does not keep of the rules and the settings. The tempo mode and the swing are told with the tempo.
export function profileFitTell(p, next, dialect, m, losses) {
  profileFitRules(p, next, dialect, m, losses);
  let hertz = p.pitch === PitchLaw.HertzPeriods && next.pitch === PitchLaw.ItLinear && next.quirks.bits[Quirk.PeriodsAreHertz] !== 0;
  profileFitOne(p.pitch === next.pitch || hertz, 'way to count pitch', dialect, true, losses);
  profileFitOne(p.mix === next.mix, 'mix law', dialect, true, losses);
  profileFitOne(p.globalVolume === next.globalVolume, 'exact global volume', dialect, true, losses);
  profileFitOne(p.samplePreAmp === next.samplePreAmp, 'exact gain of the samples', dialect, true, losses);
  // a MOD has none of the two: that they are silent is told already
  profileFitOne(p.synthPreAmp === next.synthPreAmp || next.format === TrackerFormat.Mod || (m.plugins.length === 0 && !profileFitHasFm(m)),
    'gain of the plugins and the FM chip', dialect, true, losses);
  profileFitOne(p.panSeparation === next.panSeparation, 'width of the pan', dialect, true, losses);
  profileFitOne(p.stereo === next.stereo, 'choice between stereo and mono', dialect, true, losses);
  profileFitOne(p.amigaLimits === next.amigaLimits || !profileFitHasSlides(m), 'limits of the Amiga for the pitch', dialect, true,
    losses);
  profileFitOne(p.fastVolumeSlides === next.fastVolumeSlides, 'fast volume slides', dialect, true, losses);
  profileFitOne(p.oldEffects === next.oldEffects, 'old effects', dialect, true, losses);
  profileFitOne(p.compatibleGxx === next.compatibleGxx, 'separate memory of the glide', dialect, true, losses);
  profileFitOne(p.vBlank === next.vBlank, 'timing by the screen', dialect, true, losses);
  profileFitOne(p.instrumentMode === next.instrumentMode, 'choice between instruments and samples', dialect, true, losses);
  profileFitOne(p.playZeroVolume === next.playZeroVolume, 'rule for silent notes', dialect, true, losses);
  profileFitOne(p.resampling === next.resampling, 'resampling', dialect, true, losses);
  profileFitOne(p.ramp === next.ramp, 'ramp of the volume', dialect, true, losses);
  profileFitOne(p.extendedFilterRange === next.extendedFilterRange, 'wide range of the filters', dialect, profileFitHasFilters(m),
    losses);
  profileFitOne(p.pitchWheelDepth === next.pitchWheelDepth, 'depth of the pitch wheel', dialect, false, losses);
  profileFitOne(p.rowsPerBeat === next.rowsPerBeat && p.rowsPerMeasure === next.rowsPerMeasure, 'rows of a beat and a measure', dialect,
    false, losses);
}

export function profileFitHasFm(m) {
  for (const s of m.samples) {
    if (s.opl !== null) return true;
  }

  return false;
}

export function profileFitOne(same, what, dialect, sound, losses) {
  if (!same) losses.song(`The ${what} of the song: ${dialect} does not have it.`, sound);
}

export function profileFitHasFilters(m) {
  for (const i of m.instruments) {
    if (i.cutoff !== null || i.resonance !== null || i.pitchEnvelope.isFilter) return true;
  }

  return extensionWriterHasMacros(m) || profileFitHasMacroEffects(m);
}

// The limits hold for notes that slide: the notes themselves are inside them, or were left out.
export function profileFitHasSlides(m) {
  for (const p of m.patterns) {
    for (const c of p.cells) {
      if (c.effect === TrackerEffect.PortamentoUp || c.effect === TrackerEffect.PortamentoDown) return true;
      if (c.effect === TrackerEffect.ModExtended && ((c.param >> 4) === 1 || (c.param >> 4) === 2)) return true;
    }
  }

  return false;
}

export function profileFitHasMacroEffects(m) {
  for (const p of m.patterns) {
    for (const c of p.cells) {
      if (c.effect === TrackerEffect.Macro || c.effect === TrackerEffect.MacroSmooth) return true;
    }
  }

  return false;
}

// One line for the behaviours that the song leans on, and one for the others.
export function profileFitRules(p, next, dialect, m, losses) {
  let used = rulesInUseOf(m), other = [];
  let words = '';
  let count = 0;
  for (let q = 0; q < Quirk.Count; q++) {
    if ((p.quirks.bits[q] !== 0) === (next.quirks.bits[q] !== 0)
      || (q === Quirk.PeriodsAreHertz && p.pitch === PitchLaw.HertzPeriods && next.quirks.bits[q] !== 0)) continue;
    if (used.indexOf(q) < 0) {
      other.push(q);
      continue;
    }

    count++;
    if (count <= 8) words += (count === 1 ? '' : ', ') + quirkNames()[q];
  }

  let more = count > 8 ? ` and ${count - 8} more` : '', rename = p.name === next.name
    ? '' : ` The song is played by the rules of ${next.name} and no longer by those of ${p.name}.`;
  if (count > 0) {
    losses.song(`Rules of the old program that the song uses and ${dialect} does not say: ${words}${more}.${rename}`, true);
  } else if (other.length > 0 || rename.length > 0) {
    losses.song(`Rules of the old program that the song does not use: ${dialect} does not say them.${rename}`, false);
  }
}
