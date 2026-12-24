// The encoders that choose a sound, on the page Plugin: the family and the sound of General MIDI while the keys play the own sound, and the built-in kit of a drums block. No other encoder
// chooses an instrument (launchkey-pages.mjs). They go in steps, one for each notch. The twin of LaunchkeySounds (src/Ample.Serendipity/MidiLive/LaunchkeySounds.cs); both are held to
// spec-tests/twins/launchkey-pages.json. Pure. @ample:launchkey
import { GM_PROGRAMS } from './gm-programs.mjs';
import { isOwnOnly } from './pad-sounds.mjs';

export const FAMILY = 'own\nfamily', SOUND = 'own\nsound';
/** What says which encoder does what. */
export const SOUND_HINT = 'Page Plugin: the parameters of the chosen block. No block: 1 family, 2 sound. Drums: 1 kit.';
const FAMILIES = [
  'Piano', 'Chromatic Percussion', 'Organ', 'Guitar', 'Bass', 'Strings', 'Ensemble', 'Brass', 'Reed', 'Pipe',
  'Synth Lead', 'Synth Pad', 'Synth Effects', 'Ethnic', 'Percussive', 'Sound Effects',
];
const KITS = ['ample-circuit', '808', '909', 'chip'], IN_FAMILY = 8;
const place = (norm, count) => Math.floor(Math.max(0, Math.min(1, norm)) * (count - 1) + 0.5);

/** The two encoders of the own sound; each shows the family and the sound. */
export function ownKnobs(program) {
  const at = Math.max(0, Math.min(127, program)), family = Math.floor(at / IN_FAMILY), sound = at % IN_FAMILY;
  return [
    { key: FAMILY, title: GM_PROGRAMS[at], name: 'Family', norm: family / (FAMILIES.length - 1), text: FAMILIES[family], steps: FAMILIES.length },
    { key: SOUND, title: FAMILIES[family], name: 'Sound', norm: sound / (IN_FAMILY - 1), text: GM_PROGRAMS[at], steps: IN_FAMILY },
  ];
}
/** The program after a turn, or null for another encoder. */
export function turnedProgram(key, norm, program) {
  if (key === FAMILY) return place(norm, FAMILIES.length) * IN_FAMILY + (program % IN_FAMILY);
  return key === SOUND ? Math.floor(program / IN_FAMILY) * IN_FAMILY + place(norm, IN_FAMILY) : null;
}
/** The General MIDI sound before or after one; past the last one comes the first. */
export const nextProgram = (now, step) => (((now + step) % GM_PROGRAMS.length) + GM_PROGRAMS.length) % GM_PROGRAMS.length;
/** The instrument before or after the one of now (a name, or null: it starts at an end); past the last one comes the first. names: one at least. */
export function nextOf(names, now, step) {
  const at = names.indexOf(now);
  return names[at < 0 ? (step > 0 ? 0 : names.length - 1) : (at + step + names.length) % names.length];
}
/** The instrument to go back to from the own sound: the one that was played last, else the first; null without one. */
export const backTo = (names, last) => (names.includes(last) ? last : names[0] ?? null);
/** The encoder for the kit of a drums block, or null for another block: a parameter as launchkey-parameters.mjs makes them. */
export function kitParameter(node) {
  if (node?.tpl !== 'drums' || isOwnOnly(node)) return null;   // sound files beside the General MIDI kit: there is no kit to choose
  const now = String(node.params?.kit ?? '').replace(/"/g, '').trim() || KITS[0], at = Math.max(0, KITS.indexOf(now.split(' ')[0]));   // "808 classic" is the 808
  return {
    key: `kit\n${node.id}\nkit`, title: node.id, name: 'Kit', norm: at / (KITS.length - 1), text: now, steps: KITS.length,
    at(norm) { const kit = KITS[place(norm, KITS.length)]; return { text: kit, write: { block: node.id, name: 'kit', value: kit } }; },
  };
}
