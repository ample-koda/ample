// A sound file for a pad (M25): it goes into the project through the upload of the server (which refuses links, private folders and what is too large) and into the map of the drums block
// (pad.sound), as in the native Studio. The folder and the name are made here, never taken from the file. What a pad sound is: web/lib/pad-sounds.mjs. @ample:pads
import { S, flat, readOnly, songEdits } from './store.js';
import { api } from './api.js';
import { encodeRecording } from '../lib/recorder-model.mjs';
import { sha256 } from '../lib/sha256.mjs';
import { EXTENSIONS, MOST_BYTES, MOST_SECONDS, folderOf, freePitch, padSounds, plainName, wavInfo } from '../lib/pad-sounds.mjs';

const RATE = 44100;
const hex = (hash) => (typeof hash === 'string' ? hash : Array.from(hash, (byte) => byte.toString(16).padStart(2, '0')).join('')).toLowerCase();

/** The file as a WAV: one that a kit plays keeps its bytes, another kind is decoded to 24 bits. { bytes, seconds } or an error to show. */
async function asWav(file) {
  if (!EXTENSIONS.some((extension) => file.name.toLowerCase().endsWith(extension))) throw new Error(`${file.name} is not a sound file.`);
  if (file.size > MOST_BYTES) throw new Error(`${file.name} is larger than 200 MB.`);
  let bytes = new Uint8Array(await file.arrayBuffer()), info = wavInfo(bytes);
  if (!info) {
    let sound;
    try { sound = await new OfflineAudioContext(1, 1, RATE).decodeAudioData(bytes.buffer); } catch { throw new Error(`${file.name} could not be read.`); }
    info = { seconds: sound.duration, channels: sound.numberOfChannels };
    const side = (c) => (c < info.channels ? sound.getChannelData(c) : null);
    if (info.channels <= 2 && info.seconds <= MOST_SECONDS) bytes = encodeRecording(side(0), side(1), RATE, '24');
  }
  if (info.channels > 2) throw new Error(`${file.name} has more than two channels.`);
  if (info.seconds > MOST_SECONDS) throw new Error(`${file.name} is longer than ${MOST_SECONDS} seconds.`);
  if (!(info.seconds > 0)) throw new Error(`${file.name} has no sound.`);
  return { bytes, seconds: info.seconds };
}

/** Copies it into the project: the same file twice is one file, and another file of that name gets a number. Gives the name without its extension. */
async function bring(bytes, folder, name) {
  const mine = hex(sha256(bytes));
  for (let n = 1; n < 100; n++) {
    const sample = n === 1 ? name : `${name}-${n}`;
    const made = await api.uploadProject(new File([bytes], `${sample}.wav`, { type: 'audio/wav' }), folder, 'refuse', () => {}, { ifMatch: 'none' });
    if (!made?.conflict || made.sha256?.toLowerCase() === mine) return sample;
  }
  throw new Error('There is no free file name for it.');
}

/**
 * Gives a free note of the kit a sound file (given: the notes that pads have). replaces: the note of the sound that goes for it, or null; a new sound is always a voice of its own. Without a
 * drums block the song gets one that holds own sounds only. Gives { name, pitch, block, seconds }; an error says why not.
 */
export async function usePadSound(file, node, replaces, given) {
  if (readOnly()) throw new Error('The song is read-only.');
  const note = freePitch(node, given), song = S.path, before = new Set(flat().nodes.map((one) => one.id));
  if (note === null) throw new Error('The kit has a sound of its own on every note there is.');
  const { bytes, seconds } = await asWav(file), folder = folderOf(node?.id ?? 'pads'), dot = file.name.lastIndexOf('.');
  const sample = await bring(bytes, folder, plainName(file.name.slice(0, dot), 'sound'));
  if (S.path !== song || (node && !flat().nodes.some((one) => one.id === node.id && one.tpl === 'drums'))) throw new Error('Another song is shown now. The file is in the project.');
  const old = node && replaces !== null ? [{ type: 'pad.sound.remove', block: node.id, note: replaces }] : [];
  const made = await songEdits([{ type: 'pad.sound', ...(node ? { block: node.id } : {}), note, folder, sample }, ...old]);
  if (!made) throw new Error('The song did not take the sound. The file is in the project.');
  const block = node?.id ?? flat().nodes.find((one) => !before.has(one.id) && padSounds(one).some((own) => own.pitch === note))?.id;
  return { name: sample, pitch: note, block, seconds };
}

/** Takes the sound of a note away; its file stays. False when the song refused it (the reason was told). */
export const removePadSound = async (node, note) => Boolean(await songEdits([{ type: 'pad.sound.remove', block: node.id, note }]));
