// The sample folders a drums block plays from (a kit folder of the project or of an installed pack, and the folders of map and fallback), loaded through the read-only
// sample folder routes and decoded at the rate of the take. @ample:drum-folders
import { loadFolderData } from '../lib/drum-sample-set.mjs';
import { sfzDrumKit, loadAsked } from '../lib/sfz-twin.mjs';
import { folderNames, missingKit, setName } from '../lib/drum-kits.mjs';
import { neededFiles, sectionFolders as sectionFolderNames, synthRequests } from '../lib/drum-sources.mjs';
import { kitOf, isFolderKit, LEGACY_KITS } from '../lib/clientside-drums.mjs';
import { makeFolderCache } from '../lib/folder-cache.mjs';
import { sfzKeyReading } from '../lib/sound-words.mjs';
import { getToken } from './api.js';

const LIMIT = 6, BUDGET = 192 * 1024 * 1024;   // folders kept, and the bytes their decoded samples may hold together
const cache = makeFolderCache(BUDGET, LIMIT);   // folder, rate and the stamps of its files -> the data; one load per key at a time
const query = (folder, name) => new URLSearchParams(name === undefined ? { folder } : { folder, name });

async function ask(url, signal, kind) {
  const response = await fetch(url, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!response.ok) throw Object.assign(new Error(`The sample folder could not be read (${response.status}).`), { missing: response.status >= 400 && response.status < 500 });
  return kind === 'json' ? response.json() : new Uint8Array(await response.arrayBuffer());
}

/** The data of one sample folder at a rate: { folder, files, gainQ15, tune, envelope }. */
export async function folderData(folder, rate, signal) {
  const listing = await ask(`/api/sampleset/list?${query(folder)}`, signal, 'json');
  const key = [folder, rate, listing.settings ?? '', ...listing.names, ...(listing.stamps ?? [])].join('|');
  return cache.get(key, async () => (await loadFolderData(folder, listing, (name) => ask(`/api/sampleset/file?${query(folder, name)}`, signal, 'bytes'), rate)).data);
}

/** The kit of an .sfz file of the project at a rate: { folder, regions, chokeFadeMs }; the file names its includes and samples, loaded as the reader asks for them.
 * sfzKeys: what the offsets of a <control> do with the keys (sfzKeyReading of the block). */
export async function sfzKitData(path, rate, signal, sfzKeys) {
  const files = {};
  const load = async (name) => {
    const response = await fetch(`/api/project/audio?${new URLSearchParams({ path: name })}`, { headers: { 'X-Ample-Token': getToken() }, signal });
    if (!response.ok) throw Object.assign(new Error(`The file ${name} could not be read (${response.status}).`),
      { status: response.status, missing: response.status >= 400 && response.status < 500 && name === path });
    if (Number(response.headers.get('content-length')) > 32 * 1024 * 1024) throw new Error(`The file ${name} is too large for the preview.`);
    return new Uint8Array(await response.arrayBuffer());
  };
  files[path] = await load(path);
  await loadAsked(files, load, () => sfzDrumKit({ files, rate, dry: true }, path));
  const stamp = Object.entries(files).map(([name, bytes]) => `${name}:${bytes?.length ?? '-'}`).join('|');
  return cache.get(`sfz|${path}|${rate}|${sfzKeys ?? 'written'}|${stamp}`, async () => sfzDrumKit({ files, rate, sfzKeys }, path));
}

/** The voices of a .ampledrum file of the project: { folder, voicesText }. */
export async function voiceFileData(path, signal) {
  const answer = await ask(`/api/sampleset/voices?${new URLSearchParams({ path })}`, signal, 'json');
  return { folder: path, voicesText: String(answer.text ?? '') };
}

/** The data of every sample folder a block names ([] for a block with built-in kits only). */
export async function drumFolders(params, rate, signal) {
  const kit = kitOf(params), main = kit && isFolderKit(kit) ? kit : null;
  return Promise.all(folderNames(params, main).map((folder) => folderData(folder, rate, signal)));
}

/**
 * What a drums block plays from, as the engine decides it: { params, folders, silent }. A kit folder that cannot be listed (not there, no WAV files, no project, a pack that is
 * not installed) is silence with a warning text in silent, never a built-in sound; kit/tape without such a folder is the old built-in sound (params get kit builtin).
 */
export async function resolveDrums(params, rate, signal, song = {}) {
  const kit = kitOf(params), main = kit && isFolderKit(kit) ? kit : null;
  const loaded = [], missing = [], voices = song.voices ?? [];
  // the folders the voice sections name: the source as written, and without its last .sample
  const sectionFolders = sectionFolderNames(voices).map(setName);
  for (const folder of [...folderNames(params, main), ...sectionFolders.filter((f) => !folderNames(params, main).includes(f))]) {
    const optional = sectionFolders.includes(folder) && folder !== main;
    if ((/\.sfz$/i.test(folder) && (folder !== main || /^pack:/.test(folder))) || /^synth:/.test(folder)) throw new Error(`The sample file ${folder} is built by the server.`);
    const read = () => {
      if (/\.ampledrum$/i.test(folder)) return voiceFileData(folder, signal);
      return /\.sfz$/i.test(folder) ? sfzKitData(folder, rate, signal, sfzKeyReading(params, song.version)) : folderData(folder, rate, signal);
    };
    try { loaded.push(await read()); } catch (error) {
      if (!error.missing) throw error;
      if (folder === main && LEGACY_KITS.includes(folder)) return { params: { ...params, kit: 'builtin' }, folders: [], silent: null, missing: [] };
      if (folder === main) return { params, folders: [], silent: `AMP1129: the kit '${folder}' is not found; the block plays silence.`, missing: [] };
      if (!optional) missing.push(folder);   // a folder of map or fallback: its lanes play silence (a section source says so itself)
    }
  }
  const note = missing.map((folder) => `AMP1129: the folder '${folder}' is not found; the lanes that need it play silence.`).join(' ');
  // the files and synth sounds the voices of the song come from
  const files = new Map(), text = song.text ?? '';
  for (const data of loaded) if (data.voicesText !== undefined) files.set(data.folder, data.voicesText);
  for (const path of neededFiles(text, params, voices)) {
    if (files.has(path)) continue;
    try { files.set(path, (await voiceFileData(path, signal)).voicesText); } catch (error) { if (!error.missing) throw error; files.set(path, null); }
  }
  if (missingKit(kit, { text, files })) return { params, folders: [], silent: `AMP1129: the kit '${kit}' is not found; the block plays silence.`, missing: [] };
  const synth = new Map();
  for (const request of synthRequests(text, voices, rate)) {
    const sound = await song.synthSound?.(request);
    if (!sound) throw new Error(`The synth block ${request.block} is made by the server.`);
    synth.set(`${request.block}|${request.pitch}|${request.frames}`, sound);
  }
  return { params, folders: loaded, silent: null, missing, note, context: { text, voices, files, synth, block: song.block, version: song.version } };
}
