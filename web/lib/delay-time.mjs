// The echo time of a delay with sections: the twin of src/Ample.Language/DelayTime.cs. Ample 3 worked a long time out in a whole number of 32 bits, where a time above 486.95 ms did not fit at
// 44.1 kHz and came out below zero; `long-time ample-legacy-v0.3.2` keeps that. No DOM. @ample:delay-time
import { roundEven } from './fixed-math.mjs';

export const DELAY_TIME_LEGACY = 'ample-legacy-v0.3.2';
const LONGEST_THAT_FITTED = Math.floor(0x7fffffff / 44100);

const word = (value) => String(value ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim();

/** DelayTime.Word.IsLegacy, for the parameters as played (after the steps). */
export const readsOldDelayTime = (params) => word(params?.['long-time']) === DELAY_TIME_LEGACY;

/** DelayTime.Samples for a time in hundredths of a millisecond (1 to 2000 ms). */
export const delayTimeSamples = (hundredths, rate, legacy) => roundEven((legacy ? (hundredths * rate) | 0 : hundredths * rate) / 100000);

/** DelayTime.Word.KeepLegacy, the step from ample 3. */
export function keepDelayTimeLegacy(type, params, sections, hundredths) {
  const time = word(params.time), sync = word(params.sync);
  return type === 'delay' && sections && params['long-time'] === undefined && time && !time.includes('(') && (!sync || sync === 'off') && hundredths(time) > LONGEST_THAT_FITTED
    ? { ...params, 'long-time': DELAY_TIME_LEGACY } : params;
}
