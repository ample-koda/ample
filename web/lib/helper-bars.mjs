// How many beats a length in bars has where the note language works it out (a helper, a constant, a sum): the twin of HelperBars.cs. @ample:helper-bars
import { isExpression } from './note-pipeline.mjs';

/** The word that keeps the four beats a bar of ample 3 and older in a midi-clip. */
export const HELPER_BARS_LEGACY = 'ample-legacy-v0.3.2';
const word = (value) => String(value ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim().toLowerCase();
/** HelperBars.InMeter: the clip's own line decides, else the version it is read as. */
export function helperBarsInMeter(params, version) {
  const written = word(params?.['helper-bars']);
  if (written === HELPER_BARS_LEGACY) return false;
  return written === 'meter' || version >= 4;
}
/** HelperBars.KeepLegacy without the song: a clip whose notes are a pipeline gets the word (in 4/4 it reads the same). */
export const keepHelperBarsLegacy = (type, params) =>
  (type === 'midi-clip' && word(params['helper-bars']) === '' && isExpression(String(params.notes ?? '')) ? { ...params, 'helper-bars': HELPER_BARS_LEGACY } : params);
