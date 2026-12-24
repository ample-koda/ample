// The sounds of the OPL chip as the opl block and the FM instruments of a tracker write them: the presets, the words of the connections and the names of the options. The
// twin of OplPresets.cs and of the tables in OplPatchReader.cs; it needs nothing but the patch, so the editors load it without the voices. @ample:opl
import { oplPatchesGet, oplPatchesParse, oplPatchesToHex } from '../tracker/foundations/opl-patch.mjs';

/** What an operator plays when nothing is written: the defaults of the options of `op`. */
export const OPL_NEUTRAL = '01 01 0C 0C F4 F4 46 46 00 00 00 00';

/** The sounds that come with the block (OplPresets.All); both are compared with spec-tests/opl/presets.json. */
export const OPL_PRESETS = [
  ['electric-piano', '01 01 1C 00 F3 F2 46 26 00 00 04 00'],
  ['glass-bells', '07 02 18 00 F4 F3 F5 F4 00 00 00 00'],
  ['hollow-organ', '21 22 08 08 F0 F0 07 07 00 02 01 00'],
  ['brass-stab', '21 21 16 00 84 94 25 17 00 00 0C 00'],
  ['plucked-string', '02 01 1A 00 F5 F4 A6 96 01 00 0A 00'],
  ['round-bass', '01 01 20 00 F5 F3 36 47 00 00 06 00'],
  ['growl-bass', '21 21 10 00 F3 F2 35 28 01 00 0E 00'],
  ['soft-pad', '61 21 22 04 42 41 14 14 00 00 02 00'],
  ['reed', '22 21 1D 00 93 A2 14 27 02 00 08 00'],
  ['marimba', '04 01 22 00 F8 F5 F8 F7 00 00 00 00'],
  ['square-lead', '21 61 3F 06 F0 F1 0F 17 00 06 00 00'],
  ['wide-organ', '21 22 10 0C F0 F0 07 07 00 00 01 00 24 21 14 0A F0 F0 07 07 00 02 01 00'],
];

/** The connections in the order of the template, with the additive bits of the two pairs: [word, four operators, first, second]. */
export const OPL_CONNECTIONS = [
  ['fm', false, 0, 0], ['add', false, 1, 0], ['4op-fm-fm', true, 0, 0], ['4op-am-fm', true, 1, 0], ['4op-fm-am', true, 0, 1], ['4op-am-am', true, 1, 1],
];

/** The options of an operator that are numbers, and the field of the chip each one is. */
export const OPL_NUMBERS = [
  ['ratio', 'multiplier'], ['level', 'level'], ['attack', 'attack'], ['decay', 'decay'], ['sustain', 'sustain'], ['release', 'release'], ['wave', 'wave'],
  ['key-scale-level', 'key-scale'],
];
export const OPL_FLAGS = ['tremolo', 'vibrato', 'sustained', 'scale-rate'];

/** The eight waves of the chip, in the order of its register. */
export const OPL_WAVES = ['sine', 'half sine', 'full sine', 'quarter sine', 'double sine', 'double full sine', 'square', 'exponential saw'];

/** One period of a wave for a picture: x from 0 to 1, the answer from -1 to 1. */
export function oplWave(wave, x) {
  const p = Math.min(Math.max(x, 0), 1), first = p < 0.5;
  const sine = Math.sin(2 * Math.PI * p);    // sample-math-ok: a picture, no sound
  const twice = Math.sin(4 * Math.PI * p);   // sample-math-ok: a picture, no sound
  const fall = 2 ** (-32 * Math.min(p, 1 - p));   // sample-math-ok: a picture, no sound
  switch (wave) {
    case 1: return first ? sine : 0;
    case 2: return Math.abs(sine);
    case 3: return p % 0.5 < 0.25 ? Math.abs(sine) : 0;
    case 4: return first ? twice : 0;
    case 5: return first ? Math.abs(twice) : 0;
    case 6: return first ? 1 : -1;
    case 7: return first ? fall : -fall;
    default: return sine;
  }
}

const isFour = (patch) => patch.bytes.length >= 24;

/** A patch { bytes } from hex digits with spaces or commas between them, or null. */
export function oplFromHex(text) {
  if (!/^[0-9A-Fa-f ,\t]*$/.test(text)) return null;
  const named = oplPatchesParse(Uint8Array.from(text, (c) => c.charCodeAt(0)));
  return named ? { bytes: Uint8Array.from(named.patch.bytes) } : null;
}

/** The hex text of a patch. */
export const oplToHex = (patch) => oplPatchesToHex(patch);

/** The bytes of a preset, or null when there is no such one. */
export function oplPreset(name) {
  if (!name || name === 'none') return oplFromHex(OPL_NEUTRAL);
  const found = OPL_PRESETS.find(([known]) => known === name);
  return found ? oplFromHex(found[1]) : null;
}

/** The word of the connection of a patch. */
export function oplConnectionOf(patch) {
  const first = oplPatchesGet(patch, 'additive'), second = oplPatchesGet(patch, 'additive2'), four = isFour(patch);
  return OPL_CONNECTIONS.find(([, wide, a, b]) => wide === four && a === first && (!wide || b === second))[0];
}

/** The same patch with two or four operators; a pair that is new gets the defaults of the options. */
export function oplSized(patch, four) {
  if (isFour(patch) === four) return patch;
  return { bytes: four ? Uint8Array.from([...patch.bytes, ...oplFromHex(OPL_NEUTRAL).bytes]) : patch.bytes.slice(0, 12) };
}

/** The part of the chip that is operator 1 to 4, as the fields are named. */
export const oplPart = (n) => (n % 2 === 1 ? 'modulator' : 'carrier') + (n > 2 ? '2-' : '-');
