// A tracker block of the open song as the browser plays it: the music it names, its settings as text, and its place in the song. The live chain and the preview of a build
// share it, so a module is read once. @ample:tracker-source
import { getToken } from './api.js';
import { songClock, S } from './store.js';
import { barBeats } from '../lib/meter.mjs';
import { beatsOfBlock, songChanges, tempoOfBlock } from './song-time.js';
import { findEmbedded } from '../lib/tracker-host/embedded-text.mjs';
import { hasFill } from '../lib/tracker-host/fill.mjs';
import { loadedOf } from '../lib/tracker-host/reader.mjs';
import { TrackerReading } from '../lib/tracker-host/reading.mjs';
import { songRange } from '../lib/tracker-host/song-time.mjs';
import { SongClock } from '../lib/song-clock.mjs';
import { masterSeedOfSong, songHelpers } from './roll-views.js';

const word = (v) => String(v ?? '').trim().replace(/^"(.*)"$/s, '$1');

/**
 * A file of the project, or null when it is not there. A FLAC file comes as WAV: the server decodes it as it does for a build, and gives the file itself when it cannot
 * (then the reader says so).
 */
export async function projectBytes(path, signal = null) {
  const ask = async (more) => {
    const response = await fetch(`/api/project/audio?path=${encodeURIComponent(path)}${more}`, { headers: { 'X-Ample-Token': getToken() }, signal });
    return response.ok ? new Uint8Array(await response.arrayBuffer()) : null;
  };
  return /\.flac$/i.test(path) ? await ask('&as=wav') ?? ask('') : ask('');
}

const reading = new TrackerReading(projectBytes);
/** What was read, by everything that decides it; the newest few are kept. */
const kept = new Map();
const MOST = 6;

/** The files of the project changed: everything is read again when it is asked for. */
export function forgetTrackers() { reading.forget(); kept.clear(); }
document.addEventListener('ample:files-changed', forgetTrackers);

/** What a fill line may use of the open song: its helpers, tempo, seed and meter. */
export const fillSong = () => ({
  helpers: songHelpers(), tempo: Number(S.doc?.project?.tempo) || 120, beatsPerBar: barBeats(), master: masterSeedOfSong(),
  clock: songClock() ? () => songClock() : null,
});

/** The text of the source of a block, or '' when it plays a file. */
export function sourceOfBlock(title) {
  const line = S.doc?.blocks.find((b) => b.name === title)?.line;
  return line === undefined ? '' : findEmbedded(S.doc.text, line, 'source')?.text ?? '';
}

/** Reads the music of a block: { module, names, missing }. It throws an Error with a sentence when that cannot be done. */
export async function readTrackerBlock(node, params = node.params, signal = null) {
  const source = sourceOfBlock(node.title), file = word(params.file), samples = word(params.samples);
  const fills = hasFill(source) || /\.ampletracker$/i.test(file) ? S.doc?.text ?? '' : '';
  const key = JSON.stringify([S.path, file, samples, source, node.title, fills]);
  if (!kept.has(key)) {
    const made = reading.block({ file, source, samples, name: node.title, song: fills ? fillSong : null }, signal).then((load) => {
      if (!load.module) throw new Error(load.message);
      return loadedOf(load);
    });
    made.catch(() => kept.delete(key));
    kept.set(key, made);
    for (const old of kept.keys()) { if (kept.size <= MOST) break; kept.delete(old); }
  }
  const loaded = await kept.get(key);
  kept.delete(key);   // used now, so it is the newest
  kept.set(key, Promise.resolve(loaded));
  return loaded;
}

/** The clock of the song at a rate where a tracker starts, as the settings of a tracker take it; song: the SongClock from there when the song has later tempos or meters. */
export function trackerClock(rate, node = null) {
  if (songChanges()) {
    const song = SongClock.of(S.doc.project, rate).from(node ? trackerOrigin(node) : 1);
    if (!song.isConstant) return { rate, samplesPerBar: song.barFrames(1), beatsPerBar: song.beatsInBar(1), tempoMilli: Math.round(song.tempoAt(0) * 1000), song };
  }
  const tempoMilli = Math.round(tempoOfBlock(node) * 1000), beatsPerBar = beatsOfBlock(node);
  return { rate, samplesPerBar: Math.floor(beatsPerBar * 60 * rate * 1000 / tempoMilli), beatsPerBar, tempoMilli };
}

/** The first bar of a block in the song. */
export const trackerOrigin = (node) => (node.parts?.length ? Math.min(...node.parts.map((p) => p.at)) : 1);

/** The bars of a window of the song as renderTracker takes them, for the state of a block. */
export const trackerRange = (node, { clock }, firstBar, bars, outputs) => songRange(clock, trackerOrigin(node), firstBar, bars, outputs);

/**
 * What prepareTracker takes: { block, loaded, clock, bars, notes }. params: the values now (with the preview of a knob); bars: the bars of a block without a placement;
 * notes: the notes of its notes input ([{ bar, beat, beats, pitch, velocity }]) or null.
 */
export async function trackerState(node, params, { rate, bars, notes = null, signal = null }) {
  const loaded = await readTrackerBlock(node, params, signal), found = S.doc?.blocks.find((b) => b.name === node.title);
  const sections = (found?.sections ?? []).map((s) => ({ kind: s.kind, label: s.label, params: Object.fromEntries((s.parameters ?? []).map((p) => [p.name, p.value])) }));
  const block = { params: Object.fromEntries(Object.entries(params).map(([k, v]) => [k, word(v)])), written: params, sections, notes: notes !== null, parts: node.parts ?? [] };
  return { block, loaded, clock: trackerClock(rate, node), bars, notes: notes === null ? null : { ppq: 1_000_000, notes } };
}

/** Why the notes of a block cannot be placed here: the browser reads the notes of a clip in its own bars. */
export const notesAreElsewhere = (node, clip) => trackerOrigin(node) !== 1 || (clip?.parts?.length > 0 && Math.min(...clip.parts.map((p) => p.at)) !== 1);
