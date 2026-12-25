// The settings of a sequencer channel: what each type has, what a typed value becomes, and what can be dropped on it. Pure rules, no DOM.
// The twin of src/Ample.Serendipity/SequencerChannels.cs; both are held to spec-tests/twins/sequencer-channels.json.
import { parseGmProgram } from './gm-programs.mjs';

const TUNING = ['tuning', 'Tuning of the set', 'ample-legacy-v0.2.2', { options: ['ample-legacy-v0.2.2', 'exact'] }];
const BY_TYPE = {
  drum: [['sample', 'Sample (a WAV of the project)', '']],
  loop: [['file', 'File (a WAV of the project)', ''], ['bars', 'Bars of the loop', '1', { min: 1, max: 64, whole: true }]],
  guitar: [
    ['set', 'Set (a folder of guitar notes)', ''],
    ['voicing', 'Voicing', 'open', { options: ['open', 'triad', 'power'] }],
    ['stagger', 'Stagger in ms', '22', { min: 0, max: 80 }],
    TUNING],
  gm: [
    ['file', 'SoundFont (.sf2; empty: the General MIDI pack)', ''],
    ['program', 'Program (0 to 127 or a name)', '0', { min: 0, max: 127, whole: true }],
    ['bank', 'Bank', '0', { min: 0, max: 127, whole: true }]],
};
const tone = (wave, shift) => [
  ['wave', 'Tone', wave, { options: ['square', 'triangle', 'saw'] }],
  ['set', 'Set (a folder of notes; empty: the tone)', ''],
  ['shift', 'Shift in semitones', shift, { min: -48, max: 48, whole: true }],
  TUNING];
Object.assign(BY_TYPE, { notes: tone('square', '0'), bass: tone('saw', '-12'), piano: tone('triangle', '0') });

/** The settings a channel of this type has: `{ key, label, fallback, min?, max?, whole?, options? }`. */
export function settingsOf(type) {
  const own = Object.hasOwn(BY_TYPE, type) ? BY_TYPE[type] : [];
  // a loop is one sound: it has no steps to swing
  const swing = type === 'loop' ? [] : [['swing', 'Swing in percent (empty: that of the block)', '', { min: 0, max: 60 }]];
  return [...own, ...swing, ['vol', 'Level in dB', '0', { min: -60, max: 12 }], ['pan', 'Pan (-32 left, 32 right)', '0', { min: -32, max: 32 }]]
    .map(([key, label, fallback, more]) => ({ key, label, fallback, ...more }));
}

const NUMBER = /^[+-]?(\d+\.?\d*|\.\d+)$/, WHOLE = /^[+-]?\d+$/;   // the build reads a whole setting without a point: 2.0 is none

// what a typed text is written as: { value } (null: not written, the default) or { error }
function written(setting, raw) {
  const text = String(raw).replace(/["\r\n]/g, '').trim();
  const { key, label, fallback, min, max, whole, options } = setting;
  const kept = (value) => ({ value: value === fallback ? null : value });
  if (text === '' || text === fallback) return { value: null };
  if (key === 'program') {
    const program = parseGmProgram(text);
    return program === null ? { error: `${text} is not a General MIDI program: type 0 to 127 or an instrument name.` } : kept(String(program));
  }
  if (min !== undefined) {
    const n = NUMBER.test(text) ? Number(text) : NaN;
    if (!(n >= min && n <= max) || (whole && !WHOLE.test(text))) return { error: `${key} takes a ${whole ? 'whole number' : 'number'} from ${min} to ${max}, not "${text}".` };
    return { value: fallback !== '' && n === Number(fallback) ? null : text.replace('+', '') };
  }
  if (options && !options.includes(text)) return { error: `${label}: choose ${options.join(', ')}.` };
  return { value: text };
}

/**
 * What typed settings change on a channel `{ name, type, settings }`: `{ changes: { key: value } }`, a null value takes the setting away
 * (the default is never written). A number is kept as it was typed; one that is out of range, and a text that is no value, gives `{ error }` and changes nothing.
 */
export function channelChanges(channel, typed) {
  const changes = {};
  for (const setting of settingsOf(channel.type)) {
    if (typed[setting.key] === undefined || typed[setting.key] === null) continue;
    const { value, error } = written(setting, typed[setting.key]);
    if (error) return { error };
    if ((channel.settings[setting.key] ?? null) !== value) changes[setting.key] = value;
  }
  return { changes };
}

/** Which setting a dropped file or folder fills: `{ key }`, or `{ problem }` when it does not fit the channel. */
export function dropKey(channel, path, isFolder) {
  if (channel.type === 'llama') return { problem: `${channel.name} sings: a sound cannot be dropped on it.` };
  const key = channel.type === 'drum' ? 'sample' : channel.type === 'loop' || channel.type === 'gm' ? 'file' : 'set';
  if (key === 'set') return isFolder ? { key } : { problem: `${channel.name} plays a set of samples (a folder): drop a folder on it.` };
  if (isFolder) return { problem: `${channel.name} plays one file: drop a sound file on it.` };
  if (channel.type === 'gm') return /\.sf2$/i.test(path) ? { key } : { problem: 'A General MIDI channel plays a SoundFont (.sf2).' };
  return /\.(wav|mp3|flac|ogg|aif|aiff)$/i.test(path) ? { key } : { problem: 'That is not a sound file.' };
}

/**
 * Why a channel makes no sound because it has none yet (a drum without a sample, a loop without a file): `{ mark, tip }`, or null when it has a sound.
 * The build and Play leave such a channel silent, so the channel says it.
 */
export function noSound(channel) {
  const what = { drum: 'sample', loop: 'file' }[channel.type];
  if (!what || String(channel.settings[what] ?? '').trim()) return null;
  return { mark: `no ${what}`, tip: `${channel.name} has no ${what} yet, so it is silent.` };
}

/** The pitch a channel is tried at: a bass sounds low, other instruments around middle C, and a notes channel with its shift. */
export function auditionPitch(channel) {
  const { program = '0', shift = '0' } = channel.settings;
  const n = /^\d+$/.test(program) ? Number(program) : 0;
  const low = channel.type === 'bass' || (channel.type === 'gm' && n >= 32 && n <= 39) || /bass/i.test(channel.name);
  const by = ['notes', 'piano'].includes(channel.type) && /^[+-]?\d+$/.test(shift) ? Number(shift) : 0;
  return Math.max(0, Math.min(127, (low ? 36 : 60) + by));
}
