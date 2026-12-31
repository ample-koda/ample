// The words that keep an older reading of a block, for the rules the browser plays too: the twins of NoteSteps and OpenLength (src/Ample.Language, SoundWord.cs). The step from ample 3 writes
// a word only where the build says it can be heard; here the block's own line decides, else the version it is read as. No DOM. @ample:sound-words
export const SOUND_LEGACY = 'ample-legacy-v0.3.2';

const word = (value) => String(value ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim();

/** SoundWord.IsNew: whether a block of a song of `version` has the reading of ample 4. */
export const hasNewReading = (parameter, params, version) => { const said = word(params?.[parameter]); return said ? said !== SOUND_LEGACY : version >= 4; };

/**
 * The word a control shows for a choice that is not written and has no default in the template: the one the block plays by its version (`version` is that of blockVersion), the old reading up to
 * ample 3 and the new one from ample 4. Nothing is written for it. A choice without an old reading (the model of a filter) keeps its empty value: no word of it says what plays.
 */
export function wordPlayed(definition, value, version) {
  if (value !== '' || definition?.default !== '') return value;
  const old = definition.options?.find((option) => option.startsWith('ample-legacy-'));
  return old ? (version >= 4 ? definition.options.find((option) => option !== old) : old) : value;
}

/** SoundWord.IsLegacy, for the parameters as played (after the steps). */
export const saysOldReading = (parameter, params) => word(params?.[parameter]) === SOUND_LEGACY;

/** NoteSteps.Word: every pass of a `repeat` has ties of its own, and bars are those of the song. */
export const exactNoteSteps = (params, version) => hasNewReading('note-steps', params, version);

/** TiedNotes.Word: whether a tied piece goes on only with a piece of its own pitch (ample 4), not with every piece that has its number. */
export const tiesByPitch = (params, version) => hasNewReading('tied-notes', params, version);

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

/** FileRead.Word: whether an import-audio or ambience keeps both channels of a file at every rate and in every format (the parameters as played, after the steps). @ample:file-read */
export const readsFileExactly = (params) => !saysOldReading('file-read', params);

/** PulseOffset.Word: whether a pulse of a synth is heard without its offset (ample 4), so its notes begin and end without a thump. */
export const pulseIsCentred = (params, version) => hasNewReading('pulse-offset', params, version);

/** TruePeakFilter.Word: how many samples long the filter is that finds the peaks between the samples in a limiter (the parameters as played, after the steps). */
export const truePeakTaps = (params) => (saysOldReading('true-peak-filter', params) ? 16 : 32);

/** VoicePeaks.Word: whether a drum voice louder than full scale keeps its peaks up to the output of its block (ample 4). */
export const keepsVoicePeaks = (params, version) => hasNewReading('voice-peaks', params, version);

/**
 * FreePhase.Word: the bar a free LFO, oscillator or operator of a synth or a sampler counts from. 1 is the first bar of the song (ample 4); `origin`, the bar the block starts at, is the count
 * of ample 3 (free-phase ample-legacy-v0.3.2, or a song that says ample 3 without the word).
 */
export const freePhaseBar = (params, version, origin = 1) => (hasNewReading('free-phase', params, version) ? 1 : Math.max(1, origin));
