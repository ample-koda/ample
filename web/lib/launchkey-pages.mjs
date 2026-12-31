// Which parameters of a block the encoders of a device turn, and in which order (M25, LK8). The same table is in LaunchkeyPages.cs; both are held to spec-tests/twins/launchkey-pages.json.

import { firstOfSections } from './launchkey-sections.mjs';

/** What the first encoders are, by the type of the block: the first eight are one page. The rest comes after them in the order of blockParameters. */
export const PAGE_ORDER = {
  synth: 'cutoff resonance attack decay sustain release detune gain',
  gm: 'gain',
  piano: 'gain humanize',
  bass: 'gain humanize',
  guitar: 'gain stagger humanize',
  sampler: 'release gain',
  drums: 'swing humanize nudge',
  'drum-voice': 'swing humanize nudge',
  opl: 'gain',
  miauw: 'meow resonance bend vibrato attack decay glide gain',
  'delay-llama': 'vibrato vibrato_rate glide breath attack release echo gain',
  macro: 'harmonics timbre morph decay colour velocity tune gain',
  modal: 'geometry brightness damping position strike blow space gain',
  physical: 'sustain release pickup stiffness softness body detune gain',
  'mda-dx10': 'mod-init mod-decay attack decay release vibrato lfo-rate gain',
  'mda-epiano': 'hardness treble modulation lfo-rate decay release overdrive gain',
  'mda-piano': 'hardness muffle decay release width detune stretch gain',
  tracker: 'speed pitch separation tail gain',
  speech: 'rate pitch_hz pitch_range brightness pause_scale gain',
  ringmod: 'frequency ratio mix wobble_rate wobble_depth',
  autotune: 'amount speed humanize',
  filter: 'cutoff resonance drive lfo_depth gain',
  delay: 'time feedback mix',
  reverb: 'size decay mix',
  chorus: 'depth period mix',
  flanger: 'depth period feedback mix',
  distortion: 'drive tone level mix',
  compressor: 'threshold ratio attack release makeup knee',
  eq: 'low mid high low_hz high_hz',
  tremolo: 'rate depth phase width',
  gate: 'threshold attack hold release',
  vocoder: 'mix shift attack release width sibilance bands gain',
};
/** Words of a name that choose another instrument, a routing, a file, a length or a version. */
const CHOOSES = new Set('bank program channel channels file kit preset instrument version engine model bars steps inputs count repeat repeats host plugins ir solver'.split(' '));
/** Whole names (also type.name) that do the same, or that make a block silent. */
const CHOOSES_AS_A_WHOLE = new Set('enabled math voice swap linked link missing placements play end fingerprint auto_detect macro.output'.split(' '));

/** Whether an encoder never turns it by itself: a small turn would give another instrument, another place for the notes or no sound. MIDI Learn can still map it. */
export const neverOnAnEncoder = (type, name) => CHOOSES_AS_A_WHOLE.has(name) || CHOOSES_AS_A_WHOLE.has(`${type}.${name}`) || name.split(/[-_]/).some((word) => CHOOSES.has(word));

const nameOf = (parameter) => parameter.key.slice(parameter.key.lastIndexOf('\n') + 1);
/** The parameters of a block as the encoders turn them, eight to a page. */
export function encoderPage(type, parameters) {
  const names = parameters.map(nameOf), sectioned = names.some((name) => name.includes('.'));
  const table = Object.hasOwn(PAGE_ORDER, type) ? PAGE_ORDER[type].split(' ') : [];
  const order = sectioned ? firstOfSections(type, names) : table, place = (p) => { const at = order.indexOf(nameOf(p)); return at < 0 ? order.length : at; };
  return parameters.filter((p) => !neverOnAnEncoder(type, nameOf(p))).toSorted((a, b) => place(a) - place(b));
}
