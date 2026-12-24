// The twin of RoomCurves.cs: the curves of a delay (time, feedback), a reverb (size, decay) and a distortion (mix) on a float take. Ample 3 (v0.3.0) left
// them out there: a parameter with a curve played the block's default value (a distortion's mix: 100 %); from ample 4 the float path follows them.
// `curves ample-legacy-v0.3.0` keeps the old reading in a block, `curves follow` asks for the curves; the 16-bit path followed them in every version.

/** RoomCurves.Legacy. */
export const ROOM_LEGACY = 'ample-legacy-v0.3.0';

/** RoomCurves.Parameters: the parameters of a type that can follow a curve on this path. */
export const roomParameters = (type) => (type === 'delay' ? ['time', 'feedback'] : type === 'reverb' ? ['size', 'decay'] : type === 'distortion' ? ['mix'] : []);

/** RoomCurves.TakesLine: a delay or reverb without sections, any distortion. */
export const takesRoomLine = (type, sections) => type === 'distortion' || ((type === 'delay' || type === 'reverb') && !sections);

const word = (text) => String(text ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim().toLowerCase();

/** Whether a value is a curve (auto, lfo, env; on a mix also fadein, fadeout), as RoomCurves.IsCurve. */
export const isRoomCurve = (text, name = '') => /^(auto|lfo|env)\(/.test(word(text)) || (name === 'mix' && /^(fadein|fadeout)\(/.test(word(text)));

/** RoomCurves.HasCurve: a curve on one of the room parameters of the block. */
export const hasRoomCurve = (type, params) => roomParameters(type).some((name) => isRoomCurve(params?.[name], name));

/** Whether the block keeps the reading of ample 3 (its params went through the steps of its version, so an ample 3 block already carries the word). */
export const keepsRoomLegacy = (params) => word(params?.curves) === ROOM_LEGACY;

/**
 * The params the float path reads: with the old reading, a room parameter with a curve is left out, so the block's default plays (the build read the curve's
 * text as a number and fell back to the default); otherwise the params as they are. The 16-bit path always follows the curves.
 */
export function roomParams(type, params, float) {
  if (!float || !keepsRoomLegacy(params) || !hasRoomCurve(type, params)) return params;
  const out = { ...params };
  for (const name of roomParameters(type)) if (isRoomCurve(out[name], name)) delete out[name];
  return out;
}
