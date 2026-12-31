// The browser render of a synth 2.0 block (ID06 c): the sections of the block are read with the same reader as the build (readSynthPatch) and the notes are played by
// the twin of the engine (renderSynth), so the preview has the build's sound for what the twin covers. A block that needs a file (a wavetable or a sample) or the
// key input is not rendered here: the caller keeps the built take for it.
import { checkPreviewCost, synth2Cost } from './preview-cost.mjs';
import { blockSectionsAsRead as blockSections } from './synth-editing.mjs';
import { readSynthPatch } from './voice-synth-patch.mjs';
import { mathOf } from './sample-math.mjs';
import { songVersionOf } from './statements.mjs';
import { freePhaseBar, pulseIsCentred } from './sound-words.mjs';
import { voiceVersion } from './drum-grid.mjs';
import { blockParameters } from './clientside-sampler-two.mjs';
import { renderSynth, mixSynthChains } from './voice-synth.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { CURVE_LANES, parseCurve } from './note-curves.mjs';
import { synthFileNames, loadedSynthFiles } from './voice-files.mjs';
import { readCcLanes } from './cc-lanes.mjs';
import { beatFrames, TIE_JOIN_FRAMES } from './note-frames.mjs';
import { DEFAULT_ENVELOPE, NECTAR_TAIL_LENGTH_MS } from './voice-core.mjs';
import { preRollBar, cutRange, cutRangeAsync } from './pre-roll.mjs';

export const synth2WorkingSetBytes = (frames) => frames * 2 * 8 * 3;

/**
 * Renders the notes of a synth 2.0 block to { left, right } Float32Arrays.
 * lines/header: the song text as lines and the 0-based line of the block header; specs: the "sections" of the synth template;
 * notes: { bar, beat, beats, pitch, velocity } as the preview resolves them; gainDb: the block's gain; tieFrames: the frames tied pieces may be apart (tieFramesOf).
 */
/**
 * The frame a note starts at in a take (twin of SynthRenderer.VoicesOf): the bar and beat on the take's grid, rounded down (nearest: to the nearest frame of its time
 * on the song clock when exactSamplesPerBar is known, no rounding per bar), and offset frames later.
 */
export function noteStart(note, { firstBar, samplesPerBar, beatsPerBar, nearest = false, offset = 0, exactSamplesPerBar = 0 }) {
  if (nearest && exactSamplesPerBar > 0) {
    return Math.round(((note.bar - 1) + note.beat / beatsPerBar) * exactSamplesPerBar) - (firstBar - 1) * samplesPerBar + offset;
  }
  const within = note.beat * samplesPerBar / beatsPerBar;
  return (note.bar - firstBar) * samplesPerBar + (nearest ? Math.round(within) : beatFrames(note.beat, samplesPerBar, beatsPerBar)) + offset;
}

/** The most bars a range render of a synth 2.0 starts before the range; past it the built take is used (#2018 review: one voice renders a bar in about 1.6 s on the owner's PC). */
export const SYNTH2_PRE_ROLL_BARS = 2;
const RANDOM_WAVES = new Set(['white', 'pink', 'brown']);

/**
 * Whether a patch draws a random number per note: noise, a random phase, the random source of the matrix. The engine seeds them with the chain's start in the
 * take (from bar 1), so a render that starts later draws other numbers, also for the notes in the range; such a patch is rendered from bar 1 (#2018 review).
 */
export function synth2DrawsRandom(patch) {
  const random = (o) => RANDOM_WAVES.has(o.wave) || o.phaseMode === 'random';
  return patch.oscillators.some((o) => random(o) || (o.rightRandom ?? 0) > 0 || ((o.unison?.voices ?? 1) > 1 && o.unison?.phase === 'random'))
    || (patch.fm?.operators ?? []).some(random) || (patch.mods ?? []).some((m) => m.source === 'random' || m.via === 'random');
}

/**
 * The bar a range render of a synth 2.0 starts from. The notes before the render start still go into the voice allocation (renderRange `ghosts`), so voices,
 * steals, glides and retriggers are those of the take; a note that does not sound into the range is not rendered. A patch that draws random numbers starts at
 * bar 1; a legato voice or amp is followed back through the notes it ties together; otherwise only the notes that sound into the range count.
 */
export function synth2PreRollBar(patch, notes, { rate, firstBar, samplesPerBar, beatsPerBar = 4, exactSamplesPerBar, tieFrames = TIE_JOIN_FRAMES }) {
  if (synth2DrawsRandom(patch)) return 1;   // the seed of a chain is its start in the render: also a note inside the range draws other numbers
  const amp = patch.amp ?? {}, chain = patch.voice?.mode === 'legato' || amp.retrigger === 'legato';
  const releaseMs = Math.max(0, amp.release ?? DEFAULT_ENVELOPE.release) * 4 + NECTAR_TAIL_LENGTH_MS;   // the longest tail renderSynth gives a note (amp release times 4)
  // a note starts where renderRange puts it: the start offset and the rounding on the song clock move it (#2018 review)
  const startOf = (n) => noteStart(n, { firstBar: 1, samplesPerBar, beatsPerBar, nearest: patch.startNearest, offset: patch.startOffset ?? 0, exactSamplesPerBar });
  const tailFrames = Math.ceil(releaseMs * rate / 1000) + 1;
  if (!notes.some((n) => n.tie === true)) return preRollBar(notes, { firstBar, samplesPerBar, beatsPerBar, tailFrames, startOf, chain });
  // tied pieces are one voice, as renderRange joins them: the voice starts at its first piece
  const voices = [];
  for (const n of notes) {
    const start = startOf(n), held = Math.max(1, beatFrames(n.beats, samplesPerBar, beatsPerBar));
    const channel = n.channel ?? 0;
    const sounding = n.tie === true ? voices.findLastIndex((v) => v.channel === channel && v.pitch === n.pitch && Math.abs(v.start + v.held - start) <= tieFrames) : -1;
    if (sounding >= 0) voices[sounding].held += held;
    else voices.push({ bar: n.bar, pitch: n.pitch, channel, start, held });
  }
  return preRollBar(voices, { firstBar, samplesPerBar, beatsPerBar, tailFrames, startOf: (v) => v.start, heldOf: (v) => v.held, chain });
}

// the bar a range render starts from (refused past maxPreRollBars) and the working-set budget (synth2WorkingSetBytes) of the render and the cut range (#2018 review)
function synth2Start(args) {
  const { lines, header, block, specs, notes, rate, firstBar, samplesPerBar, beatsPerBar = 4, bpm = 120, gainDb = -6 } = args;
  const { exactSamplesPerBar = beatsPerBar * 60 * rate / bpm, maxPreRollBars = Infinity, tieFrames = TIE_JOIN_FRAMES } = args;
  const { patch } = readSynthPatch(block, blockSections(lines, header), specs, rate, gainDb, false);
  const from = synth2PreRollBar(patch, notes, { rate, firstBar, samplesPerBar, beatsPerBar, exactSamplesPerBar, tieFrames });
  if (firstBar - from > maxPreRollBars) throw new Error(`Synth preview: notes from ${firstBar - from} bars before the range sound into it (limit ${maxPreRollBars}).`);
  return { from, budget: { bytes: synth2WorkingSetBytes, limit: 256 * 1024 * 1024, name: 'Synth preview' } };
}

/** A range render that starts early enough for the notes before the range that still sound in it (pre-roll.mjs, #1813). */
export function renderSynth2Channels(args) {
  const { firstBar, bars, samplesPerBar } = args, { from, budget } = synth2Start(args);
  return cutRange(from, { firstBar, bars, samplesPerBar, budget }, (first, count) => renderRange({ ...args, firstBar: first, bars: count, ghosts: true }));
}

/**
 * The same render as renderSynth2Channels, made of parts: renderPart(partArgs) renders the voice chains of one part (renderSynth2Chains, in a worker) and the
 * chains are added in the order of one render, so the samples are those of renderSynth2Channels.
 */
export async function renderSynth2InParts(args, count, renderPart) {
  const { firstBar, bars, samplesPerBar } = args, { from, budget } = synth2Start(args);
  return cutRangeAsync(from, { firstBar, bars, samplesPerBar, budget }, async (first, bars) => {
    const parts = await Promise.all(Array.from({ length: count }, (_, index) => renderPart({ ...args, firstBar: first, bars, ghosts: true, part: { index, count } })));
    const out = mixSynthChains(parts, bars * samplesPerBar);
    return { left: Float32Array.from(out.left), right: Float32Array.from(out.right) };
  });
}

/** One part of renderSynth2InParts: { chains } of renderSynth for the arguments it gives (part, firstBar, bars and ghosts set). */
export const renderSynth2Chains = (partArgs) => renderRange(partArgs);

function renderRange({ lines, header, block, specs, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar = 4, bpm = 120, gainDb = -6, seed = 0,
  files: given = null, controls = [], ctlPoints = null, exactSamplesPerBar = beatsPerBar * 60 * rate / bpm, ghosts = false, part = null, tieFrames = TIE_JOIN_FRAMES, origin = 1 }) {
  const frames = bars * samplesPerBar;
  if (!Number.isSafeInteger(frames) || frames < 1 || synth2WorkingSetBytes(frames) > 256 * 1024 * 1024) throw new Error('Synth preview exceeds its working-set limit.');
  const sections = blockSections(lines, header);
  // the block's maths (#2515): the voice, its filters and its wavetables
  const version = voiceVersion('synth', sections, songVersionOf(lines));   // of the block: a newer voice option reads as ample 4 (AmpleVersions.OfBlock)
  const maths = mathOf(blockParameters(lines, header), version), centred = pulseIsCentred(blockParameters(lines, header), version);
  const { patch, files } = readSynthPatch(block, sections, specs, rate, gainDb, false, maths, centred);
  // the wavetables and samples the patch names come from the caller (previewSynth2 loads them); without them the caller keeps the built take
  const loaded = synthFileNames(files).length ? loadedSynthFiles(files, given, block, maths) : { tables: null, samples: null, operatorSamples: null, tuning: null };
  // a curve on the cutoff or the resonance of a filter is read over the song (twin of CurveReader.PerSample)
  const filterCurves = patch.filters.map((f) => [
    f.cutoffCurve ? curvePerSample(f.cutoffCurve, samplesPerBar, rate, firstBar, frames, 20, 20000) : null,
    f.resonanceCurve ? curvePerSample(f.resonanceCurve, samplesPerBar, rate, firstBar, frames, 0, 100) : null,
  ]);
  const placed = [];
  for (const n of notes) {
    // ghosts: a note before the render keeps its place (a negative start) in the voice allocation; renderSynth renders no voice that ends before frame 0
    if ((!ghosts && n.bar < firstBar) || n.bar >= firstBar + bars) continue;
    const at = noteStart(n, { firstBar, samplesPerBar, beatsPerBar, nearest: patch.startNearest, offset: patch.startOffset ?? 0, exactSamplesPerBar });
    const start = ghosts ? at : Math.max(0, at);
    const note = { start, held: Math.max(1, beatFrames(n.beats, samplesPerBar, beatsPerBar)), pitch: n.pitch, velocity: n.velocity, channel: n.channel ?? 0 };
    // the expression marks of the note (twin of Synth2.cs): x, y and pressure in 0..1, timbre in -1..1, gain in dB; unwritten ones are left out
    if (n.x) note.x = n.x / 100;
    if (n.y) note.y = n.y / 100;
    if (n.pressure) note.pressure = n.pressure / 100;
    if (n.timbre !== undefined && n.timbre !== 50) note.timbre = (n.timbre - 50) / 50;
    if (n.gain) note.gainDb = n.gain / 10;
    const curves = {};
    for (const lane of CURVE_LANES) {
      const points = n.curves?.[lane.lane] ? parseCurve(n.curves[lane.lane], lane.min, lane.max) : null;
      if (points) curves[lane.lane] = points;
    }
    if (Object.keys(curves).length) note.curves = curves;
    if (n.tie === true) {
      // a piece of a tied note goes on with the voice of its pitch and channel that sounds up to its start, within tieFrames (TIE_JOIN_FRAMES; 0 with
      // ties ample-legacy-v0.1.32, tieFramesOf); it is not struck again (twin of SynthRenderer.VoicesOf)
      const sounding = placed.findLastIndex((v) => v.channel === note.channel && v.pitch === note.pitch && Math.abs(v.start + v.held - note.start) <= tieFrames);
      if (sounding >= 0) { placed[sounding].held += note.held; continue; }
    }
    placed.push(note);
  }
  // the engine hands the voice engine (int)BeatsPerBar (Synth2.cs): a bar of 7/8 is 3 quarter notes for an LFO synced to bars (#2018 review 3)
  // a free LFO or oscillator counts from the song's bar 1 (FreePhase), or with the older word from the bar the block starts at
  const freeFrom = freePhaseBar(blockParameters(lines, header), version, origin);
  const out = renderSynth(patch, placed, frames, rate, seed, { bpm, beatsPerBar: Math.trunc(beatsPerBar), songStart: (firstBar - freeFrom) * samplesPerBar, filterCurves,
    cc: readCcLanes(controls, firstBar, samplesPerBar, rate, frames, ctlPoints), ...loaded, part });
  if (part) return out;
  return { left: Float32Array.from(out.left), right: Float32Array.from(out.right) };
}

/** The most seconds after a note that a key of the piano roll renders. */
export const ROLL_TAIL_SECONDS = 5;
/**
 * The piano roll's key of a synth 2.0: one note at bar 1, beat 0, through the twin the song's preview uses, with its release, cut where it is silent.
 * note = { pitch, velocity }, beats = its length; the other arguments are those of previewSynth2. A key is one voice chain, so one worker renders it.
 */
export async function rollSynth2({ note, beats, ...args }) {
  const { rate, samplesPerBar, beatsPerBar = 4 } = args, length = beats * samplesPerBar / beatsPerBar;
  const notes = [{ bar: 1, beat: 0, beats, pitch: note.pitch, velocity: note.velocity ?? 100 }];
  const out = await previewSynth2({ workers: 1, ...args, notes, firstBar: 1, bars: Math.ceil((length + ROLL_TAIL_SECONDS * rate) / samplesPerBar) });
  let end = Math.min(out.left.length, Math.ceil(length));
  for (let i = out.left.length - 1; i >= end; i--) if (Math.abs(out.left[i]) > 1e-5 || Math.abs(out.right[i]) > 1e-5) { end = i + 1; break; }
  return [out.left.slice(0, Math.max(1, end)), out.right.slice(0, Math.max(1, end))];
}

/** The paths of the wavetable, sample and tuning files a synth block names. */
export function synth2FileNames({ lines, header, block, specs, rate = 44100 }) {
  return synthFileNames(readSynthPatch(block, blockSections(lines, header), specs, rate, -6, false).files);
}

/** How many workers a synth 2.0 preview renders in: one core is left to the page, at most SYNTH2_MAX_WORKERS. */
export const SYNTH2_MAX_WORKERS = 4;
export const synth2Workers = (cores = globalThis.navigator?.hardwareConcurrency) => Math.max(1, Math.min(SYNTH2_MAX_WORKERS, (Number(cores) || 2) - 1));

// one render in clientside-synth2-worker.js; signal ends it
async function inWorker(message, signal, read) {
  const worker = new Worker(new URL('./clientside-synth2-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local synth preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      worker.onmessage = ({ data }) => data.error ? reject(new Error(data.error)) : resolve(read(data));
      worker.onerror = (event) => reject(new Error(event.message || 'The local synth preview failed.'));
      worker.postMessage(message);
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}

/**
 * Loads the files a synth 2.0 block names with load(name) => Promise<Uint8Array> and renders it (the arguments of renderSynth2Channels, plus load). With a
 * Worker the voice chains are rendered in synth2Workers() workers (clientside-synth2-worker.js) and signal ends them; without one (node) it runs here.
 */
export async function previewSynth2({ load, signal = null, costLimit = Infinity, workers = synth2Workers(), ...args }) {
  // the estimate (preview-cost.mjs) is made from the notes and the patch before any file is loaded or rendered
  if (Number.isFinite(costLimit)) checkPreviewCost(synth2Cost({ ...args, workers: typeof Worker === 'undefined' ? 1 : workers }), costLimit);
  const files = {};
  await Promise.all(synth2FileNames(args).map(async (name) => { files[name] = await load(name); }));
  signal?.throwIfAborted();
  if (typeof Worker === 'undefined') return renderSynth2Channels({ ...args, files });
  if (workers <= 1) return inWorker({ ...args, files }, signal, (data) => ({ left: new Float32Array(data.left), right: new Float32Array(data.right) }));
  const chains = (data) => ({ chains: data.chains.map((c) => ({ index: c.index, from: c.from, left: new Float64Array(c.left), right: new Float64Array(c.right) })) });
  return renderSynth2InParts({ ...args, files }, workers, (partArgs) => inWorker(partArgs, signal, chains));
}
