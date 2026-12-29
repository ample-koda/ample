// The words that keep an older reading of a block, for the rules the browser plays too: the twins of NoteSteps and OpenLength (src/Ample.Language, SoundWord.cs). The step from ample 3 writes
// a word only where the build says it can be heard; here the block's own line decides, else the version it is read as. No DOM. @ample:sound-words
export const SOUND_LEGACY = 'ample-legacy-v0.3.2';

const word = (value) => String(value ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim();

/** SoundWord.IsNew: whether a block of a song of `version` has the reading of ample 4. */
export const hasNewReading = (parameter, params, version) => { const said = word(params?.[parameter]); return said ? said !== SOUND_LEGACY : version >= 4; };

/** SoundWord.IsLegacy, for the parameters as played (after the steps). */
export const saysOldReading = (parameter, params) => word(params?.[parameter]) === SOUND_LEGACY;

/** NoteSteps.Word: every pass of a `repeat` has ties of its own, and bars are those of the song. */
export const exactNoteSteps = (params, version) => hasNewReading('note-steps', params, version);

/** KeyInput.Word: whether a gate or a limiter without sections listens to its key (the parameters as played, after the steps). */
export const listensToKey = (params) => !saysOldReading('key-input', params);

/**
 * SfzKeys.ReadingOf: what the note_offset and octave_offset in a <control> of an SFZ file do with its keys. 'control' (ample 4): they move them, each until a later <control> writes another
 * value. 'linuxsampler': they move them, and a new <control> begins without offsets. 'written': nothing (ample 3).
 */
export const sfzKeyReading = (params, version) => {
  if (!hasNewReading('sfz-keys', params, version)) return 'written';
  return word(params?.['sfz-keys']) === 'linuxsampler' ? 'linuxsampler' : 'control';
};

/** PulseOffset.Word: whether a pulse of a synth is heard without its offset (ample 4), so its notes begin and end without a thump. */
export const pulseIsCentred = (params, version) => hasNewReading('pulse-offset', params, version);

/**
 * FreePhase.Word: the bar a free LFO, oscillator or operator of a synth or a sampler counts from. 1 is the first bar of the song (ample 4); `origin`, the bar the block starts at, is the count
 * of ample 3 (free-phase ample-legacy-v0.3.2, or a song that says ample 3 without the word).
 */
export const freePhaseBar = (params, version, origin = 1) => (hasNewReading('free-phase', params, version) ? 1 : Math.max(1, origin));
