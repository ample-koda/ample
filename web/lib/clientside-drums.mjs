import { barBeats } from './meter.mjs';
import { floatAll } from './float-all.mjs';
import { setName } from './drum-kits.mjs';
import { isTableKit } from './drum-kit-names.mjs';
import { RUSTY } from './drum-sample-set.mjs';
import { LEGACY_KITS } from './drum-grid.mjs';
import { drumFeelMoved, drumFeelMoves } from './ample-steps.mjs';
export function drumWorkingSetBytes(frames) { return frames * 6; }

// the sound of the drums block before kits (ample-legacy-v0.1.32, also written builtin or kit/tape); the kits made of voices (ample-circuit, 808, 909, chip) play too,
// a block without kit is ample-circuit; pack:big-rusty and sample folders play from the sample folder routes, an .sfz of the project from the project file route,
// .ampledrum files and an .sfz of a pack are built by the server
export { LEGACY_KITS } from './drum-grid.mjs';

const unquote = (value) => String(value || '').trim().replace(/^"+|"+$/g, '').trim();
/**
 * The kit the browser plays for these parameters: a built-in kit (with its name and version), 'legacy', the sample folder of the block (the Big Rusty kit as its pack folder), or null when the server
 * builds it (an .ampledrum file or an .sfz of a pack). A drums block has no set parameter, so the kit is the folder.
 */
export function kitOf(params) {
  for (const name of ['kit']) {
    const value = unquote(params[name]);
    if (name === 'kit' && value === RUSTY) return setName(value);
    if (/^synth:/.test(value)) return /\.ampledrum$/i.test(value) ? setName(value) : value;   // the voices of a drum-voice block are made from the song text
    if (!value || !value.includes('/')) continue;   // kit/tape is a folder first; the loader falls back to the old sound when the project has none
    return /\.sfz$/i.test(value) && /^pack:/.test(value) ? null : value;
  }
  const kit = unquote(params.kit);
  if (kit === '') return 'ample-circuit';
  if (LEGACY_KITS.includes(kit)) return 'legacy';
  return isTableKit(kit) ? kit : null;
}

/** Whether a kit of kitOf is a sample folder. */
export const isFolderKit = (kit) => kit !== 'legacy' && !isTableKit(kit) && !/^synth:/.test(kit);

// what the browser does not play: a parameter it does not know
const KIT_UNSUPPORTED = ['file'];

/** Whether the live drums (the hits of drum-core.mjs) can play this: the legacy sound only. */
export const liveDrumSongSupported = (params) => kitOf(params) === 'legacy' && builtinDrumSongSupported(params);

export function builtinDrumSongSupported(params) {
  const kit = kitOf(params);
  if (kit === null) return false;
  const written = (name) => { const value = unquote(params[name]); return value !== '' && !(['humanize', 'swing', 'nudge'].includes(name) && Number(value) === 0); };
  if (kit !== 'legacy') return !KIT_UNSUPPORTED.some(written);
  // the sound of 0.1.32 refuses choke-fade (it cuts without a fade): the server gives the reason
  if (unquote(params.patterns) || written('choke-fade')) return false;
  // feel all (ample 3, #2601): humanize moves beat-A and beat-B; drum-core.mjs plays them on the step only, so the server builds a humanized beat
  if (drumFeelMoves(params) && drumFeelMoved(params, 'humanize')) return false;
  // the browser plays beat-A and beat-B at the usual steps of a bar; a grid in the pattern parameter, or another steps parameter, is read by the server only
  const pattern = unquote(params.pattern);
  if (pattern && pattern !== 'beat-A' && pattern !== 'beat-B') return false;
  const steps = unquote(params.steps);
  if (steps && Number(steps) !== Math.max(1, Math.round(4 * barBeats()))) return false;
  const sequence = unquote(params.song).split(/[\s,]+/).filter(Boolean);
  return sequence.every((entry) => {
    const [name, count, ...extra] = entry.split('*');
    return extra.length === 0 && ['pattern', 'beat-A', 'beat-B', 'rest'].includes(name) && (count === undefined || /^\d+$/.test(count) && Number(count) >= 1 && Number(count) <= 999);
  });
}

export async function renderBuiltinDrumChannels(params, seed, sampleRate, firstBar, bars, activeBars, signal, folders = [], context = {}) {
  const frames = bars * Math.floor((barBeats() * 60 * sampleRate * 1000) / Math.round((Number(params.tempo) || 120) * 1000));
  if (!Number.isSafeInteger(frames) || frames < 1 || drumWorkingSetBytes(frames) > 128 * 1024 * 1024) throw new Error('Built-in drum preview exceeds its 128 MiB working-set limit.');
  if (!builtinDrumSongSupported(params)) throw new Error('The built-in drum preview supports beat-A/beat-B and their song sequence only.');
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-drums-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The built-in drum preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      const done = (data) => Object.assign(data.channels.map((channel) => new Float32Array(channel)), { warnings: data.warnings ?? [] });
      worker.onmessage = ({ data }) => (data.error ? reject(new Error(data.error)) : resolve(done(data)));
      worker.onerror = (event) => reject(new Error(event.message || 'The built-in drum preview failed.'));
      worker.postMessage({ params, seed: String(seed), sampleRate, firstBar, bars, activeBars, beatsPerBar: barBeats(), folders, context, floatAll: floatAll() });
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}
