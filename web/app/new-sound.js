// Adding a sound to the song, in one step: the block, its file and its bars, and the cable to the mixer, so that it is heard at once (issues 5, 17, 32, 56). The board, the recorder and
// the timelines all come here. The cable is left out with Alt, and by the setting "Connect new sounds to the mixer". The rules are route.auto and block.add (docs/song-edits.md). @ample:route
import { api } from './api.js';
import { ask, el, toast } from './ui.js';
import { S, editSerial, flat, notify, readOnly, select, songEdits, undo } from './store.js';
import { songPlaces } from './song-time.js';
import { behaviour, setBehaviour } from './workflow.js';
import { isSound, soundTargets } from '../lib/route-targets.mjs';
import { readSound } from './sound-source.js';

/**
 * Whether every new sound is connected to the mixer by itself. The other values: `files` (the AMPLE workflow) connects a sound file or a module that is dropped on the board, as it always did,
 * and leaves a new instrument to the person; `off` connects nothing.
 */
export const connectsNew = () => behaviour('sound.connect') === 'on';
export const setConnectsNew = (on) => setBehaviour('sound.connect', on ? 'on' : 'off');

/** A button for a message that takes back what it tells about; when the song changed since, the history is the place to do that. */
export function undoAction() {
  const at = editSerial();
  return { label: 'Undo', run: () => { if (editSerial() === at) undo(); else toast('The song changed since then. Use Undo or the edit history.'); } };
}

/**
 * The edits that connect a new block, for the list that adds it: none for a block that makes no sound, with the setting off, or with Alt. A song with more than one mixer asks which.
 * @param {string} block its name
 * @param {string} type its type
 * @param {{ alone?: boolean, file?: boolean }} options alone: leave it unconnected on purpose (Alt); file: it is a sound file or a module that was dropped
 * @returns {Promise<{type: string}[] | null>} the edits, or null when the person cancelled
 */
export async function routeOps(block, type, { alone = false, file = false } = {}) {
  if (alone || !(connectsNew() || (file && behaviour('sound.connect') === 'files')) || S.moduleStack.length || !isSound(S.tpl[type])) return [];
  const targets = soundTargets(flat()), mixers = targets.filter((n) => n.tpl === 'mixer');
  let mixer;
  if (mixers.length > 1) {
    const choice = await ask('Which mixer?', `This song has more than one mixer. Where does ${block} play?`,
      [{ label: 'Cancel', value: null }, { label: 'Not connected', value: '' }, ...mixers.map((n, i) => ({ label: n.title ?? n.id, value: n.id, primary: i === 0 }))]);
    if (choice === null || choice === undefined || choice === false) return null;
    if (choice === '') return [];
    mixer = choice;
  }
  return [{ type: 'route.auto', block, optional: true, ...(mixer ? { mixer } : {}) }];
}

/**
 * Adds a block and connects it, as one step of Undo.
 * @param {{ type: string, name: string, version?: string, values?: { name: string, value: string }[], at?: number, bars?: number, x?: number, y?: number, alone?: boolean, said?: string }} block
 *   said: how the message starts, "Added ping" when it is left out; actions: more buttons behind Undo, each { label, run }
 * @returns {Promise<string | null>} its name, or null when it was not added
 */
export async function addSound({ type, name, said = `Added ${name}`, alone = false, file = false, actions = [], ...rest }) {
  if (readOnly()) { toast('This song is read-only.'); return null; }
  const route = await routeOps(name, type, { alone, file });
  if (route === null) return null;
  const made = await songEdits([{ type: 'block.add', blockType: type, name, ...rest }, ...route]);
  if (!made) return null;
  select(name);
  notify();
  const where = route.length ? made.summary : null;
  toast(where ? `${said}. ${where}` : `${said}.`, [undoAction(), ...actions]);
  return name;
}

/** Blocks play WAV files: an MP3, Ogg or FLAC file is decoded to a WAV next to it first (an existing one is reused). */
export async function asWav(path) {
  if (!/\.(mp3|ogg|flac)$/i.test(path)) return path;
  const r = await api.post('/api/project/convert-audio', { path });
  if (r.created) toast(`${path} was converted to ${r.path} (blocks play WAV files).`);
  return r.path;
}

/** How long an audio file of the project lasts, in seconds. */
export async function fileSeconds(path) {
  const answer = await readSound(`/api/project/audio?path=${encodeURIComponent(path)}`);
  if (!answer.ok) throw new Error(`${path} cannot be read.`);
  const buffer = await new OfflineAudioContext(1, 1, 44100).decodeAudioData(await answer.arrayBuffer());
  return buffer.duration;
}

/** The bars that a stretch of seconds takes from a bar of the song on, rounded up so that none of it is cut off. */
export function barsFor(seconds, at = 1, places = songPlaces()) {
  return Math.max(1, Math.ceil(places.barsAt(places.secondsAt(at) + seconds) - at - 1e-6));
}

/**
 * Puts a sound file of the project in the song: an import-audio block on a bar, as long as the sound, connected to the mixer.
 * @param {string} path the file (a WAV)
 * @param {{ name: string, at?: number, seconds?: number, x?: number, y?: number, alone?: boolean, said?: string }} options
 */
export async function placeSoundFile(path, { name, at = 1, seconds = null, ...rest }) {
  if (path.startsWith('pack:')) { toast('A sound of a pack plays on a channel: drop it on the channel rack (F6 in the Nectar keys).'); return null; }
  let bars = 1, short = '';
  try { bars = barsFor(seconds ?? await fileSeconds(path), at); } catch (error) { short = ` Its length is not known (${error.message || error}), so it got one bar.`; }
  bars = Math.min(bars, 257 - at);
  const said = rest.said ?? `Added ${name} from ${path}: bar${bars > 1 ? `s ${at} to ${at + bars - 1}` : ` ${at}`}${short}`;
  return addSound({ file: true, ...rest, type: 'import-audio', name, values: [{ name: 'file', value: path }], at, bars, said });
}

/** The row of the setting, for a settings panel or a menu of the board. */
export function connectSettingRow() {
  const box = el('input', { type: 'checkbox', id: 'set-connect-new', checked: connectsNew() });
  box.onchange = () => setConnectsNew(box.checked);
  return el('label', { title: 'A new instrument or sound file gets a free input of the mixer. Hold Alt while you drop it to leave it out once.' }, [box, ' Connect new sounds to the mixer']);
}
