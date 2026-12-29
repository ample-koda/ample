// Where the file of an import-audio block begins: the twin of src/Ample.Language/FileStart.cs. From ample 4 on an offset waits before the sound for every file; ample 3 counted it the other way for
// a WAV of 24 bits or more at the rate of the song, played once, which `file-start ample-legacy-v0.3.2` keeps. No DOM. @ample:file-start
export const FILE_START_LEGACY = 'ample-legacy-v0.3.2';

const word = (value) => String(value ?? '').trim().replace(/^"|"$/g, '').trim();

/** FileStart.IsLegacy, for the parameters as played (after the steps). */
export const readsOldStart = (params) => word(params?.['file-start']) === FILE_START_LEGACY;

/** FileStart.KeepLegacy, the step from ample 3. The build writes the word only where the placements or the offset make a difference; without one it says nothing. */
export const keepFileStartLegacy = (type, params) => (type === 'import-audio' && params['file-start'] === undefined && params.loop !== 'on' && word(params.placements) !== 'restart'
  ? { ...params, 'file-start': FILE_START_LEGACY } : params);
