// The own sounds and colours of the pads (M25). A sound is a voice of its own in the `map` of a drums block, named after the note that plays it (note-100:samples/beat-pads/door); the edits are
// pad.sound and pad.sound.remove of the server. What is here is read by the page: the twin of PadSoundEdits (src/Ample.Language/SongEdits/PadSoundEdits.cs), PadSoundFile and PadLooks
// (src/Ample.Serendipity/MidiLive); held to spec-tests/twins/pad-sounds.json. Pure. @ample:pads
import { noteOf } from './drum-sample-set.mjs';
import { drumLook } from './drum-looks.mjs';

const FIRST = 82, LAST = 127, MOST_NAME = 40;   // the drums of General MIDI end at 81
export const MOST_SECONDS = 60, MOST_BYTES = 200 * 1024 * 1024, EXTENSIONS = ['.wav', '.mp3', '.flac', '.m4a', '.aif', '.aiff', '.ogg'];
const VOICES = new Set(['kick', 'snare', 'hat', 'hat-open', 'clap', 'rim', 'tom-low', 'tom', 'tom-hi', 'crash', 'ride']);
const DEVICES = /^(con|prn|aux|nul|com\d|lpt\d)$/;

/** The colours a person can give a pad: [id, name, colour on a screen, palette number of a Launchkey while it is hit, and at rest]. */
export const PAD_COLOURS = [
  ['red', 'Red', '#e8505b', 5, 7], ['orange', 'Orange', '#f0923b', 9, 11], ['yellow', 'Yellow', '#e8d44d', 13, 15], ['lime', 'Lime', '#a8d84a', 17, 19],
  ['green', 'Green', '#4fc76a', 21, 23], ['turquoise', 'Turquoise', '#3fd0b4', 33, 35], ['cyan', 'Cyan', '#37c8e0', 37, 39], ['blue', 'Blue', '#5570f0', 45, 47],
  ['purple', 'Purple', '#a069e0', 49, 51], ['magenta', 'Magenta', '#e060e0', 53, 55], ['pink', 'Pink', '#f070b0', 57, 59], ['white', 'White', '#e6e6e6', 3, 1],
];
const COLOUR = new Map(PAD_COLOURS.map(([id, , colour, lit, dim]) => [id, { colour, lit, dim }]));
/** The colours of pads from outside: { note: id } with only what is valid. */
export function cleanColours(saved) {
  const entries = Object.entries(saved && typeof saved === 'object' ? saved : {});
  return Object.fromEntries(entries.filter(([note, id]) => /^\d{1,3}$/.test(note) && Number(note) <= 127 && COLOUR.has(id)).slice(0, 128));
}

/** The own sounds of a drums block: [{ pitch, folder, sample }] by their notes; [] for another block. */
export function padSounds(node) {
  if (node?.tpl !== 'drums') return [];
  const found = [];
  for (const entry of String(node.params?.map ?? '').trim().replace(/^"|"$/g, '').split(';').map((part) => part.trim())) {
    const read = /^note-(\d{2,3})\s*:([^:]*)\/([^/]*)$/.exec(entry), pitch = Number(read?.[1]);
    if (read && !read[1].startsWith('0') && pitch >= FIRST && pitch <= LAST) found.push({ pitch, folder: read[2].trim(), sample: read[3].trim() });
  }
  return found.sort((a, b) => a.pitch - b.pitch);
}
const soundOn = (node, pitch) => padSounds(node).find((one) => one.pitch === pitch) ?? null;
/** A note for a new own sound: the first free one from 100 on, then those before it; null when all are used. given: the notes that pads have already, also those of a sound in another song. */
export function freePitch(node, given = []) {
  const used = new Set([...padSounds(node).map((one) => one.pitch), ...given]);
  for (let i = 0; i <= LAST - FIRST; i++) { const pitch = 100 + i <= LAST ? 100 + i : FIRST + i - (LAST - 99); if (!used.has(pitch)) return pitch; }
  return null;
}
/** Whether the pattern of a block plays the sound of a note; a lane of rests plays nothing. */
export function isPlayed(node, pitch) {
  const voice = `note-${pitch}`, params = node?.params ?? {};
  const strikes = (text) => [...String(text ?? '').matchAll(/([A-Za-z][A-Za-z0-9_-]*):([^\s";|@]*)/g)].some(([, name, cells]) => name.toLowerCase() === voice && /[^.]/.test(cells));
  return params[voice] !== undefined || strikes(params.pattern) || strikes(params.patterns);
}
/**
 * Whether a drums block holds own sounds and nothing else: its kit is the folder of those files. The song had no drums when the first one came; every other pad keeps the General MIDI kit,
 * and the block plays nothing by itself.
 */
export const isOwnOnly = (node) => { const kit = String(node?.params?.kit ?? '').replace(/"/g, '').trim(); return kit !== '' && padSounds(node).some((one) => one.folder === kit); };
export const MISSING = 'missing';
/** What a sound file on a note is called, `missing` for a note of a drums block that has none, or null for a drum of the kit; one with the name of a voice of the kit says that it is another one. */
export function soundName(node, pitch) {
  if (node?.tpl !== 'drums' || pitch < FIRST) return null;
  const own = soundOn(node, pitch);
  return own ? (VOICES.has(own.sample) ? `own ${own.sample}` : own.sample) : MISSING;
}
/** The name an older version kept the pads of a kit under, for every song: `project|song|block` was `project|block`; null when there was none. */
export function olderKey(key) {
  const last = key.lastIndexOf('|'), before = last > 0 ? key.lastIndexOf('|', last - 1) : -1;
  return before < 0 ? null : key.slice(0, before) + key.slice(last);
}

/** A name that a song and every file system can hold: small letters, digits and dashes. */
export function plainName(text, without) {
  const letters = String(text).normalize('NFD').toLowerCase().replace(/\p{Mn}/gu, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
  const name = (letters.length > MOST_NAME ? letters.slice(0, MOST_NAME).replace(/-+$/, '') : letters) || without;
  return noteOf(name) !== null || DEVICES.test(name) ? `pad-${name}` : name;   // c3 is a pitched sample in a folder, and CON a device of Windows
}
/** The folder of the sounds of a kit. */
export const folderOf = (block) => `samples/${plainName(block, 'pads')}-pads`;

const cellOf = (sample) => `${sample.replace(/^pad-/, '').replace(/[^A-Za-z0-9]/g, '').toUpperCase()}--`.slice(0, 2);
/** How a pad looks that plays a drum: { cell, name, colour, lit, dim }, with its own sound and the colour that was chosen (an id, or null); gone: whether the file of its sound is not there. */
export function padLook(node, drum, colour = null, gone = false) {
  const own = gone ? null : soundOn(node, drum), missing = !own && node?.tpl === 'drums' && drum >= FIRST;
  return { ...drumLook(drum), ...(own ? { cell: cellOf(own.sample), name: own.sample } : missing ? { cell: '--', name: MISSING } : {}), ...(COLOUR.get(colour) ?? {}) };
}

/** What a WAV file is: { seconds, channels }, or null for one that a kit cannot play as it is (another container, an extensible header, a packed format). */
export function wavInfo(bytes) {
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength), word = (at) => String.fromCharCode(...bytes.subarray(at, at + 4));
  if (bytes.length < 12 || word(0) !== 'RIFF' || word(8) !== 'WAVE') return null;
  let format = null;
  for (let at = 12; at + 8 <= bytes.length;) {
    const size = view.getUint32(at + 4, true), kind = word(at);
    if (kind === 'fmt ' && size >= 16 && at + 24 <= bytes.length) {
      const two = (from) => view.getUint16(at + from, true);
      format = { kind: two(8), channels: two(10), perSecond: view.getUint32(at + 16, true), bits: two(22) };
    }
    if (kind === 'data') {
      const plays = format && ((format.kind === 1 && [8, 16, 24, 32].includes(format.bits)) || (format.kind === 3 && format.bits === 32));   // what the engine reads
      if (!plays || !format.perSecond) return null;
      return { seconds: Math.min(size, bytes.length - at - 8) / format.perSecond, channels: format.channels };
    }
    at += 8 + size + (size % 2);
  }
  return null;
}
