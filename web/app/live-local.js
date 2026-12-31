// Blocks of the Fuse chain that the browser makes itself instead of looping a built take: the built-in drums, the sampler (its notes pass the five MIDI transforms, which are plain
// functions of the note list) and the buffer operations cut, fade, shift, reverse and chop. They run on the same libraries as the "Build and play preview" (the exact seeded drums,
// the sampler worker), so what you hear is that preview's sound; when a knob moves the block is made again and swapped in at the same place of the loop (live-chain.js).
// Advisory: nothing is written or built here. @ample:live-local
import { getToken } from './api.js';
import { samplerForClock } from './sampler-clock.js';
import { previewSongBars } from '../lib/master-tail.mjs';
import { flat, S } from './store.js';
import { placedBlocks } from './placed-blocks.js';
import { CLOCK_EFFECTS, applyEffectOnClock } from '../lib/clock-effects.mjs';
import { originOf, songChanges, songPlaces } from './song-time.js';
import { renderOnClock, renderSourceOnClock } from '../lib/clock-instruments.mjs';
import { importOnClock, ambienceOnClock } from '../lib/file-source-on-clock.mjs';
import { liveSpan } from '../lib/render-clock.mjs';
import { cutToWindow } from '../lib/clock-window.mjs';
import { SongClock } from '../lib/song-clock.mjs';
import { crossfadeAudio, cutAudio, fadeAudio, joinAudio, reverseAudio, shiftAudio, splitAudio } from '../lib/clientside-sample-ops.mjs';
import { clickAudio } from '../lib/clientside-click.mjs';
import { vocodeAudio } from '../lib/clientside-vocoder.mjs';
import { silenceAudio, trimAudio } from '../lib/clientside-trim.mjs';
import { normalizeAudio, normalizeGain } from '../lib/clientside-normalize.mjs';
import { autotuneAudio } from '../lib/clientside-autotune.mjs';
import { pitchWorkingSetBytes, processPitchChannels } from '../lib/clientside-pitch.mjs';
import { processStretchChannels, stretchWorkingSetBytes } from '../lib/clientside-stretch.mjs';
import { granularWorkingSetBytes, processGranularChannels } from '../lib/clientside-granular.mjs';
import { denoiseWorkingSetBytes, processDenoiseChannels } from './studio/preview/denoise.js';
import { importAudio, projectFileOnClock, previewAmbience, previewGuitar, previewPitchedSampleSet, strumBars } from './clientside-preview.js';
import { renderSynthChannels } from '../lib/clientside-synth.mjs';
import { renderPianoChannels } from '../lib/clientside-piano.mjs';
import { joinTiedNotes, tieFramesOf } from '../lib/note-frames.mjs';
import { previewSynth2, SYNTH2_PRE_ROLL_BARS } from '../lib/clientside-synth2.mjs';
import { blockOrigin, KNOWS_ITS_END, ownWindow, placeOwn, takeLength } from '../lib/range-take.mjs';
import { PREVIEW_COST_LIMIT_S } from '../lib/preview-cost.mjs';
import { renderBassChannels } from '../lib/clientside-bass.mjs';
import { clipPlaces, notePlaces, placementOf } from '../lib/clip-places.mjs';
import { gapBars, playedNotes } from '../lib/played-notes.mjs';
import { renderSequenceChannels, sequencePreviewPlan } from '../lib/clientside-sequencer.mjs';
import { sequencerBarBeats } from '../lib/sequencer-meter.mjs';
import { chopAudio } from '../lib/clientside-chop.mjs';
import { rewindAudio } from '../lib/clientside-rewind.mjs';
import { processScratchChannels } from '../lib/clientside-scratch.mjs';
import { builtinDrumSongSupported, kitOf, liveDrumSongSupported, drumWorkingSetBytes, renderBuiltinDrumChannels } from '../lib/clientside-drums.mjs';
import { renderSamplerChannels, samplerWorkingSetBytes } from '../lib/clientside-sampler.mjs';
import { transposeMidiEvents } from '../lib/clientside-midi-transpose.mjs';
import { chordMidiEvents } from '../lib/clientside-midi-chord.mjs';
import { quantizeMidiEvents } from '../lib/clientside-midi-quantize.mjs';
import { humanizeMidiEvents } from '../lib/clientside-midi-humanize.mjs';
import { strumMidiEvents } from '../lib/clientside-midi-strum.mjs';
import { arpeggiateMidiEvents } from '../lib/clientside-midi-arpeggiator.mjs';
import { marblesMidiEvents } from '../lib/clientside-midi-marbles.mjs';
import { parseEffectiveGranularSeed } from '../lib/clientside-granular.mjs';
import { barBeats } from '../lib/meter.mjs';
import { midiBarBeats, playsNotesIn } from '../lib/midi-meter.mjs';
import { fitLiveBars, liveBarsNote, windowNotes, windowStart } from '../lib/live-bars.mjs';
import { fireNotes, followSeries } from '../lib/control-follow.mjs';
import { curveLevel } from '../lib/control-live.mjs';
import { decodedInput, fetchTakeAudio } from './studio/preview/audio.js';
import { drumHits, hitAudio, noiseStream, renderHit } from '../lib/drum-core.mjs';
import { kitHits } from '../lib/drum-kits.mjs';
import { resolveDrums } from './drum-folders.js';
import { blockVersion, playParams, songVersion } from '../lib/drum-grid.mjs';
import { mathIsExact, playedParams, restrikesTies, stepParams } from '../lib/ample-steps.mjs';
import { sampleMath } from '../lib/sample-math.mjs';
import { bendCurveOfNotes, bendWithCurve } from '../lib/pitch-bend.mjs';
import { drumContext, drumSong, onlyVoiceSections } from './drum-song.js';
import { renderTrackerBlock } from '../lib/clientside-tracker.mjs';
import { sentClock } from '../lib/tracker-host/song-time.mjs';
import { notesAreElsewhere, trackerRange, trackerState } from './tracker-source.js';

const RATE = 44100;
const infos = new Map();
/** A short note about a local block after it was made (normalize: the gain it applies), or ''. */
export const localInfo = (id) => infos.get(id) || '';
const cache = { seeds: new Map(), clips: new Map(), samples: new Map(), sequences: new Map() };

export const toAudio = (buffer) => ({ sampleRate: buffer.sampleRate, channels: Array.from({ length: buffer.numberOfChannels }, (_, c) => buffer.getChannelData(c).slice()) });
export function toBuffer(context, audio) {
  const length = audio.channels[0]?.length || 1, buffer = context.createBuffer(audio.channels.length || 1, length, audio.sampleRate);
  audio.channels.forEach((channel, c) => buffer.copyToChannel(channel, c));
  return buffer;
}

const tempo = () => Number(S.doc?.project?.tempo) || 120;
const samplesPerBar = (rate) => Math.floor(barBeats() * 60 * rate * 1000 / Math.round(tempo() * 1000));
/** The bars of the song (the longest block), the same count the "Build and play preview" uses. */
export const songBars = () => previewSongBars(flat().nodes);

/** The bars the Fuse chain plays: the song, or a window of the bars that fit the working set (long songs loop that window; the badge says so). */
export const liveBars = () => fitLiveBars(songBars(), songChanges() ? longestBar() : samplesPerBar(RATE));
// the frames of the longest bar of a song with later tempos or meters
function longestBar() {
  const places = songPlaces();
  let most = 0;
  for (let bar = 1, last = songBars(); bar <= last; bar++) most = Math.max(most, places.lengthOf(bar, 1));
  return Math.max(1, Math.ceil(most * RATE));
}
let wanted = 1;
/** The first bar of the window (1 when the song fits entirely): the loop range start the user chose, kept inside the song. Every live render below starts at this bar. */
export const liveFirstBar = () => windowStart(songBars(), liveBars(), wanted);
/** Moves the window to start at bar `bar` (kept inside the song). Returns whether the window moved; the caller makes the blocks again (live-chain.js). */
export function setLiveWindow(bar) { const before = liveFirstBar(); wanted = Math.trunc(Number(bar)) || 1; return liveFirstBar() !== before; }
const capNote = (item) => { const note = liveBarsNote(songBars(), liveBars(), liveFirstBar()); if (note) infos.set(item.id, note); else if (/^previewing bars/.test(infos.get(item.id) || '')) infos.delete(item.id); };

async function effectiveSeed(block) {
  const key = `${S.path}#${block}`;
  if (!cache.seeds.has(key)) {
    const response = await fetch(`/api/control/seed?${new URLSearchParams({ path: S.path, block })}`, { headers: { 'X-Ample-Token': getToken() } });
    const seed = response.ok ? parseEffectiveGranularSeed(await response.text()) : null;
    if (seed === null) throw new Error(`AMPLE did not return an exact seed for ${block}.`);
    cache.seeds.set(key, seed);
  }
  return cache.seeds.get(key);
}

async function clipNotes(clip) {
  // the notes of a clip only change when its text does: the song text is the key
  const node = flat().nodes.find((n) => n.id === clip), written = JSON.stringify([node?.params, notePlaces(node?.parts, node?.params)]);
  const key = `${S.path}#${clip}#${written}${songChanges() ? JSON.stringify(S.doc.project.timeline) : ''}`;
  if (!cache.clips.has(key)) {
    const response = await fetch('/api/midi/clip-notes', { method: 'POST', headers: { 'X-Ample-Token': getToken(), 'Content-Type': 'application/json' }, body: JSON.stringify({ path: S.path, block: clip }) });
    if (!response.ok) throw new Error(`The notes of ${clip} could not be read.`);
    const notes = String((await response.json()).text || '').trim().split(/\s+/).filter(Boolean).map((entry) => {
      // a bend of a note is heard (bendLive); any other mark, and a note over a bar line, leaves the clip to the built take
      const [, plain, bend] = /^(.*?)(?:;bend=(-?\d+))?$/.exec(entry), [bar, beat, beats, pitch, velocity] = plain.split(':').map(Number);
      return { bar, beat, beats, pitch, velocity, pan: 0, ...(bend ? { bend: Number(bend) } : {}) };
    });
    if (!notes.every((note) => Object.values(note).every(Number.isFinite))) throw new Error(`The notes of ${clip} are not plain notes the browser can play.`);
    cache.clips.set(key, notes);
  }
  return cache.clips.get(key);
}

/** The notes a fire block makes from its control: a follow of a built sound (its take) or a curve, per millisecond. */
async function fireOf(chain, paramsOf) {
  const bars = liveBars(), first = liveFirstBar(), per = samplesPerBar(RATE), source = chain.fire.source;
  let values;
  if (chain.fire.tpl === 'curve') {
    const params = paramsOf(source), count = Math.floor(bars * per * 1000 / RATE) + 1;
    values = Float32Array.from({ length: count }, (_, k) => curveLevel(params, first + (k / 1000) * RATE / per) ?? 0);
  } else {
    const link = flat().links.find((l) => l.to === source && l.type === 'audio' && l.inName === 'in' && !l.disabled), take = link && S.build?.takes?.[link.from];
    if (!take) throw new Error(`Build ${link?.from || source} first.`);
    const buffer = await decodedInput(`chain:${take}`, () => fetchTakeAudio(take)), data = followSeries(toAudio(buffer), paramsOf(source), { tempo: tempo(), firstBar: 1 });
    if (!data) throw new Error('The browser cannot follow a sound with auto settings; build it.');
    const skip = Math.floor((first - 1) * per * 1000 / RATE);   // the series covers the whole sound; the window starts at its bar
    values = skip ? data.values.slice(skip) : data.values;
  }
  return fireNotes(values, paramsOf(chain.clip), { samplesPerBar: per, rate: RATE, firstBar: first, bars });
}

// the graph node of a block id (its tpl, sections and the version of the file it was written in)
const nodeOf = (id) => flat().nodes.find((n) => n.id === id);

// a synth 2.0 (plan instrument-depth ID15): the twin of the 2.0 engine over the live bars, with the files of the project; a song the twin cannot play
// (the follow source, a file that cannot be loaded, too long or too costly for the browser) throws, and the chain plays the built take (synth2-take-fallback.mjs)
/**
 * A gm block through the browser twin of the build's SoundFont player (sf2-twin-*.mjs) on a subset of its font with only its preset. The take is made
 * from bar 1 (as the build) to one bar past the range, so the end fade of the take never falls inside the range, and the range is cut from it.
 */
async function gmTwinAudio(params, ties, notes, first, bars, per, noteBeats = 4) {
  const total = first + bars;
  if (total * per * 6 * 8 > 512 * 1024 * 1024) throw new Error('This SoundFont range is too long for the browser; it is built by the server.');
  const [{ loadSubset, presetOf }, { planGm, renderGm, toFloat }] = await Promise.all([import('../lib/sf2-twin-load.mjs'), import('../lib/sf2-twin-render.mjs')]);
  const file = String(params.file || 'samples/musescore-general/MuseScore_General.sf2').replace(/^"|"$/g, '');
  const font = await loadSubset(file, [presetOf(params)], getToken());
  const tieFrames = ties === 'restrike' || ties === 'ample-legacy-v0.1.32' ? 0 : 2;   // TieJoin.FramesOf
  const plan = planGm(font, params, { notes }, [], { rate: RATE, samplesPerBar: per, firstBar: 1, barCount: total, tieFrames, barBeats: noteBeats });
  const from = (first - 1) * per, to = from + bars * per;
  return { sampleRate: RATE, channels: toFloat(renderGm(plan).audio.map((c) => c.subarray(from, to))) };
}

async function synthTwoAudio(node, notes, firstBar, bars, perBar, signal, params) {
  const header = S.doc?.blocks.find((b) => b.name === node?.title)?.line, specs = S.tpl?.synth?.sections;
  if (header === undefined || !specs) throw new Error('The synth 2.0 has no live twin without its sections.');
  const load = async (name) => {
    const response = await fetch(`/api/project/audio?path=${encodeURIComponent(name)}`, { headers: { 'X-Ample-Token': getToken() }, signal });
    if (!response.ok || Number(response.headers.get('content-length')) > 64 * 1024 * 1024) throw new Error(`the file ${name} cannot be loaded`);
    return new Uint8Array(await response.arrayBuffer());
  };
  const gainDb = Number.parseFloat(params.gain ?? '-6');
  const out = await previewSynth2({
    load, lines: String(S.doc.text).split(/\r?\n/), header, block: node.title, specs, notes, rate: RATE, firstBar, bars, samplesPerBar: perBar, beatsPerBar: barBeats(),
    bpm: tempo(), gainDb: Number.isFinite(gainDb) ? gainDb : -6, maxPreRollBars: SYNTH2_PRE_ROLL_BARS, signal, costLimit: PREVIEW_COST_LIMIT_S,
    tieFrames: tieFramesOf(params), origin: blockOrigin(S.doc?.blocks || [], node.id),   // a free phase counts from the song (FreePhase)
  });
  if (params.channels === 'mono') return { sampleRate: RATE, channels: [Float32Array.from(out.left, (v, i) => (v + out.right[i]) * 0.5)] };
  return { sampleRate: RATE, channels: [out.left, out.right] };
}

/** The notes after the transforms, worked out now (synchronously apart from a seed that is asked once). */
export async function notesOf(chain, paramsOf) {
  const version = songVersion(S.doc?.project), bar = barBeats();   // AmpleVersions.ForBuild; the song's bar
  const given = (id, all) => playedNotes({ ...nodeOf(id), params: paramsOf(id) }, all, version);   // no block gives notes in a gap between its clips
  let notes = given(chain.clip, chain.fire ? await fireOf(chain, paramsOf) : await clipNotes(chain.clip));
  for (const { id, tpl } of chain.transforms) {
    const params = paramsOf(id), off = params.enabled === 'off';
    if (tpl === 'transpose') notes = transposeMidiEvents({ notes }, params).notes;
    else if (tpl === 'chord') notes = chordMidiEvents({ notes }, params).notes;
    else if (tpl === 'quantize') notes = quantizeMidiEvents({ notes }, stepParams(tpl, params, { version: blockVersion(nodeOf(id), version) }), bar).notes;
    else if (tpl === 'midi-humanize') notes = humanizeMidiEvents({ notes }, stepParams(tpl, params, { version: blockVersion(nodeOf(id), version) }), off ? '0' : await effectiveSeed(id), bar).notes;
    else if (tpl === 'strum') {
      const played = stepParams(tpl, params, { version: blockVersion(nodeOf(id), version) });
      notes = strumMidiEvents({ notes }, played, off || params.loose !== 'on' ? '0' : await effectiveSeed(id), bar).notes;
    }
    else if (tpl === 'arpeggiator') {
      const played = stepParams(tpl, params, { version: blockVersion(nodeOf(id), version) });
      notes = arpeggiateMidiEvents({ notes }, played, off || params.pattern !== 'random' ? '0' : await effectiveSeed(id), bar).notes;
    }
    else if (tpl === 'marbles') notes = marblesMidiEvents({ notes }, params, off ? '0' : await effectiveSeed(id), bar).notes;
    notes = given(id, notes);
  }
  return notes;
}

async function sampleOf(file, context) {
  if (!cache.samples.has(file)) {
    const response = await fetch(`/api/project/audio?path=${encodeURIComponent(file)}`, { headers: { 'X-Ample-Token': getToken() } });
    if (!response.ok) throw new Error(`The sample ${file} could not be loaded.`);
    const bytes = await response.arrayBuffer();
    if (bytes.byteLength > 32 * 1024 * 1024) throw new Error(`The sample ${file} is too large for the live preview.`);
    cache.samples.set(file, context.decodeAudioData(bytes));
  }
  return cache.samples.get(file);
}

/** The bars the drums block plays: its placements, or the whole song. */
export const drumBars = (node, bars, first = 1) => (node?.parts?.length ? node.parts.flatMap((part) => Array.from({ length: part.length }, (_, k) => part.at + k)) : Array.from({ length: bars }, (_, k) => first + k)).filter((bar) => bar >= first && bar < first + bars);
const hitBuffers = new Map(), noises = new Map();   // every hit is rendered once: the key is the sound (seed, kind, length, place in the noise), so a pattern change reuses the buffers it shares
/**
 * The built-in drums as single hits for the Fuse chain: { rate, loop (seconds), hits: [{ at (seconds), kind, samples }] }. The hits are the exact ones of the offline render
 * (drum-core.mjs), so a pattern or song knob only changes which hits play and when; nothing is rendered again for the hits that were heard before.
 */
/** The hits of a built-in kit made of voices (the same samples as the offline render, drum-kits.mjs), for the Fuse chain. */
async function kitDrumPlan(item, full, bars, first, node, folders, context = {}) {
  if (drumWorkingSetBytes(bars * samplesPerBar(RATE)) > 128 * 1024 * 1024) throw new Error('The drums are too long for the live preview.');
  const seed = String(await effectiveSeed(item.id)), activeBars = drumBars(node, bars, first);
  const folderSets = new Map(folders.map((data) => [data.folder, data]));
  const plan = kitHits({ kit: kitOf(full), params: full, seed, sampleRate: RATE, firstBar: first, bars, activeBars, beatsPerBar: barBeats(), folderSets,
    context: { ...context, placement: placementOf(node?.parts, full) } });
  const audio = new Map();
  const hits = plan.hits.map((hit) => {
    if (!audio.has(hit.samples)) audio.set(hit.samples, { left: hitAudio(hit.samples), right: hit.right ? hitAudio(hit.right) : undefined });
    const made = audio.get(hit.samples);
    return { at: hit.start / RATE, kind: hit.voice, samples: made.left, ...(made.right ? { right: made.right } : {}) };
  });
  return { rate: RATE, loop: plan.total / RATE, hits };
}

export async function drumVoicePlan(item, { paramsOf }) {
  const node = flat().nodes.find((n) => n.id === item.id);
  const written = { ...playParams(paramsOf(item.id), blockVersion(node, songVersion(S.doc?.project))), tempo: tempo() }, bars = liveBars(), first = liveFirstBar();
  const resolved = await resolveDrums(written, RATE, undefined, drumSong(item.id, RATE, effectiveSeed)), full = resolved.params;
  if (resolved.note) infos.set(item.id, resolved.note);   // a folder of map or fallback that is not found: its lanes are silent
  if (resolved.silent) { infos.set(item.id, resolved.silent); return { rate: RATE, loop: (bars * samplesPerBar(RATE)) / RATE, hits: [] }; }   // as the engine: warning and silence
  if (node?.hasSections && !onlyVoiceSections(item.id)) throw new Error('The sections of a drums block other than voice are built by the server.');
  if (!builtinDrumSongSupported(full)) throw new Error('The live drums play beat-A and beat-B (and their song sequence); other patterns are built by the server.');
  if (!liveDrumSongSupported(full)) return kitDrumPlan(item, full, bars, first, node, resolved.folders, resolved.context);
  if (drumWorkingSetBytes(bars * samplesPerBar(RATE)) > 128 * 1024 * 1024) throw new Error('The drums are too long for the live preview.');
  const seed = String(await effectiveSeed(item.id));
  if (!noises.has(seed)) { if (noises.size > 4) noises.clear(); noises.set(seed, noiseStream(seed)); }
  const noise = noises.get(seed), plan = drumHits({ params: full, sampleRate: RATE, firstBar: first, bars, activeBars: drumBars(node, bars, first), beatsPerBar: barBeats(),
    placement: placementOf(node?.parts, full) });
  if (hitBuffers.size > 4000) hitBuffers.clear();
  const hits = plan.hits.map((hit) => {
    const key = [seed, hit.kind, hit.length, hit.fullLength, hit.tonal ? 0 : hit.noiseAt].join(':');
    if (!hitBuffers.has(key)) hitBuffers.set(key, hitAudio(renderHit(hit, noise)));
    return { at: hit.start / RATE, kind: hit.kind, samples: hitBuffers.get(key) };
  });
  return { rate: RATE, loop: plan.total / RATE, hits };
}

/**
 * The sound of an instrument bent by its notes, as the build bends the take of a block (PitchBend.Apply): the bends of the notes after the MIDI effects, and the bend curve of the
 * clip. The same steps as the build preview; from bar 1 on the same samples as the build, in a window of a long song the phases start at the window.
 */
function bendLive(item, audio, notes, paramsOf, firstBar) {
  const version = songVersion(S.doc?.project), node = nodeOf(item.midi?.clip);
  // the parts go along: with placements restart the curve of the clip begins again where its notes do (addClipBend)
  const clip = node ? { ...stepParams('midi-clip', paramsOf(node.id), { version: blockVersion(node, version) }), parts: node.parts } : null;
  const beats = playsNotesIn({ ...nodeOf(item.id), params: paramsOf(item.id) }, S.doc?.project);
  const curve = bendCurveOfNotes(notes, clip, audio.sampleRate, samplesPerBar(audio.sampleRate), firstBar, audio.channels[0]?.length ?? 0, beats);
  return curve ? bendWithCurve(audio, curve, sampleMath(mathIsExact(playedParams({ ...nodeOf(item.id), params: paramsOf(item.id) }, {}, version)))) : audio;
}

/**
 * Makes one local block. item: a plan item; paramsOf(id): the parameters now (song plus the preview of a knob); inputs: the audio of the blocks it works on ({ sampleRate, channels } by id).
 * Returns { sampleRate, channels }.
 */
/**
 * The synth or the bass of a song with later tempos or meters, on the clock of the song (render-clock.mjs): the whole block from the bar where it starts, as the build makes it,
 * and the part of it that the window covers.
 */
async function onClockSource(item, node, params, signal) {
  const origin = originOf(node), parts = node?.parts ?? [];
  const bars = Math.max(1, parts.length ? Math.max(...parts.map((p) => p.at + p.length)) - origin : previewSongBars(flat().nodes) - origin + 1);
  const played = item.tpl === 'sequencer' ? playedParams({ ...node, params }, {}, songVersion(S.doc?.project)) : null, maths = played && sampleMath(mathIsExact(played));
  const read = played ? { ...params, 'tone-level': played['tone-level'] } : params;
  const made = await renderSourceOnClock({ tpl: item.tpl, params: read, clock: SongClock.of(S.doc.project, RATE).from(origin), bars, rate: RATE, signal,
    port: /^lane\d+$/.test(item.port || '') ? item.port : 'mix', M: maths, silent: gapBars({ ...node, params }, songVersion(S.doc?.project)) });
  if (!made) throw new Error(`${item.id}: it cannot be made on the clock of the song.`);
  return inWindow(made, origin, { ...params, channels: undefined });
}

async function onClockAudio(item, node, params, notes, signal, extra = {}) {
  const origin = originOf(node), parts = node?.parts ?? [];
  const bars = Math.max(1, parts.length ? Math.max(...parts.map((p) => p.at + p.length)) - origin : previewSongBars(flat().nodes) - origin + 1);
  const clock = SongClock.of(S.doc.project, RATE).from(origin);
  let made;
  if (item.tpl === 'synth') {
    // the synth in its worker, with the span of the block as one bar (the same call as renderOnClock makes)
    const span = liveSpan(clock, bars, notes);
    made = span && { sampleRate: RATE, channels: await renderSynthChannels(span.notes, params, RATE, span.firstBar, span.bars, span.samplesPerBar, signal, span.beatsPerBar) };
  } else made = renderOnClock({ tpl: item.tpl, params, notes, clock, bars, rate: RATE, ...extra });
  if (!made) throw new Error(`${item.id}: its notes cannot be put on the clock of the song.`);
  return inWindow(made, origin, params);
}

/** The part of a block made on the clock that the window covers, with the channels of the block. */
function inWindow(made, origin, params) {
  const places = songPlaces(), first = liveFirstBar();
  const part = cutToWindow(made, { origin: places.secondsAt(origin), window: places.secondsAt(first), end: places.secondsAt(first + liveBars()) });
  let { channels } = part;
  if (params.channels === 'mono' && channels.length > 1) channels = [Float32Array.from(channels[0], (v, i) => (v + channels[1][i]) * 0.5)];
  if (params.channels === 'stereo' && channels.length === 1) channels = [channels[0], channels[0]];
  return { sampleRate: RATE, channels };
}

async function renderOwn(item, { paramsOf, inputs, context, signal }, own) {
  const params = paramsOf(item.id), bpm = tempo();
  capNote(item);
  if (item.tpl === 'midi') {
    // the whole midi file through the pack SoundFont in the browser (the server's built-in GM render of a midi block, played here); levels as the server: loudest sample at -6 dBFS
    const file = String(params.file || '').replace(/^"|"$/g, ''), response = await fetch(`/api/midi/notes?${new URLSearchParams({ file, track: String(params.track || 'all').replace(/^"|"$/g, '') })}`, { headers: { 'X-Ample-Token': getToken() }, signal });
    if (!response.ok) throw new Error(`The notes of ${file} could not be read.`);
    const data = await response.json();
    if (data.truncated || !data.ppq) throw new Error('This MIDI file is too large for the browser to play.');
    const seconds = (ticks) => ticks / data.ppq * (data.microsecondsPerQuarter / 1e6);
    const notes = data.notes.map((n) => ({ start: seconds(n.start), end: seconds(n.end), pitch: n.pitch, velocity: n.velocity, channel: n.channel, bank: n.bank, program: n.program })).sort((a, b) => a.start - b.start);
    const { localSf2 } = await import('../lib/sf2-local.js');
    const first = own.firstBar, part = windowNotes(notes, first, own.bars, 60 / bpm * barBeats());   // a window of a long song: those seconds of the file
    const sf = await localSf2(RATE, getToken()), length = first > 1 ? own.bars * samplesPerBar(RATE) / RATE : part.reduce((m, n) => Math.max(m, n.end), 0);
    const maths = sampleMath(mathIsExact(playedParams({ ...flat().nodes.find((n) => n.id === item.id), params }, {}, songVersion(S.doc?.project))));   // the block's maths (#2515)
    const [l, r] = sf.renderNotes(part, length, { tail: 1.5, maths });
    return { sampleRate: RATE, channels: [l, r] };
  }
  if (item.onClock && songChanges() && (item.tpl === 'sequencer' || item.tpl === 'click')) return onClockSource(item, flat().nodes.find((n) => n.id === (item.base || item.id)), params, signal);
  if (item.tpl === 'sequencer') {
    // the lanes of an inline sequence, played by the tone renderer of the build preview; every output (mix, lane1..8) comes from one render, kept while the sequence and the song do not change
    const bars = own.bars, first = own.firstBar, per = samplesPerBar(RATE), places = clipPlaces(flat().nodes.find((n) => n.id === item.base)?.parts, params);
    const key = JSON.stringify([item.base, params.sequence, params.lanes, params.gain, params.channels, params.math, params.meter, params.swing, params['tone-level'], bars, first, per, places,
      params['gap-notes'],
      flat().nodes.find((n) => n.id === item.base)?.parts]);
    if (!cache.sequences.has(key)) {
      cache.sequences.clear();
      const plan = sequencePreviewPlan(params.sequence, params.lanes, first, bars,
        sequencerBarBeats({ ...flat().nodes.find((n) => n.id === item.id), params }, S.doc?.project), places, params.swing,
        gapBars({ ...flat().nodes.find((n) => n.id === item.base), params }, songVersion(S.doc?.project)));
      if (!plan) throw new Error('The browser cannot play this sequence; it is built by the server.');
      const played = playedParams({ ...flat().nodes.find((n) => n.id === item.id), params }, {}, songVersion(S.doc?.project)), maths = sampleMath(mathIsExact(played));   // bends its notes (#2789)
      cache.sequences.set(key, renderSequenceChannels(plan, { ...params, 'tone-level': played['tone-level'] }, RATE, first, bars, per, signal || new AbortController().signal, maths));
    }
    const all = await cache.sequences.get(key);
    return all[item.port] || { sampleRate: RATE, channels: [new Float32Array(bars * per)] };
  }
  if (item.tpl === 'tracker') {
    // for a block that works on its sound (cut, reverse …): the bars of the window, every output that is used from one render
    const node = nodeOf(item.base), clip = item.midi ? nodeOf(item.midi.clip) : null, bars = own.bars, first = own.start;
    if (clip && notesAreElsewhere(node, clip)) throw new Error(`${item.base}: its notes stand in other bars of the song; it is built by the server.`);
    const state = await trackerState(node, params, { rate: RATE, bars: first - 1 + bars, notes: item.midi ? await notesOf(item.midi, paramsOf) : null, signal });
    const { loaded, clock, ...rest } = state, used = flat().links.filter((l) => l.from === item.base && l.type === 'audio' && !l.disabled).map((l) => (/^lane\d$/.test(l.outName) ? l.outName : 'mix'));
    const outputs = [...new Set([...used, item.port])].sort(), key = JSON.stringify([rest, sentClock(clock), bars, first, outputs]);
    if (cache.tracker?.key !== key || cache.tracker.module !== loaded.module) {
      const range = trackerRange(node, state, first, bars, outputs);
      cache.tracker = { key, module: loaded.module, made: renderTrackerBlock(state, range, signal) };
    }
    const mine = cache.tracker;
    try { return { sampleRate: RATE, channels: (await mine.made).outputs[item.port] }; } catch (error) { if (cache.tracker === mine) cache.tracker = null; throw error; }
  }
  if (item.voice) {
    // an instrument that plays the notes of a clip: the same renderers as the "Build and play preview" (and the piano roll), made again when a knob or a note changes
    const bars = own.bars, first = own.firstBar, per = samplesPerBar(RATE), node = flat().nodes.find((n) => n.id === item.id),
      notes = playedNotes({ ...node, params }, await notesOf(item.midi, paramsOf), songVersion(S.doc?.project),
        item.onClock && songChanges());
    let channels;
    // the ties word as the build reads it (an ample 1 synth: ties ample-legacy-v0.1.32, an ample 1 piano: restrike)
    const version = songVersion(S.doc?.project), played = { ...node, params };
    if (item.onClock && songChanges() && notes.some((note) => note.bend)) throw new Error(`${item.id}: a bent note in a song that changes tempo is built by the server.`);
    if (item.onClock && songChanges()) return onClockAudio(item, node, { ...params, ...(item.voice === 'synth' ? { ties: playedParams(played, {}, version).ties } : {}) }, notes, signal);
    const bent = (audio) => bendLive(item, audio, notes, paramsOf, own.firstBar);
    if (item.voice === 'synth2') return bent(await synthTwoAudio(node, notes, first, bars, per, signal, params));
    if (item.voice === 'sf2-twin') {
      // the bar the notes' beats count in, as the build reads the block (MidiMeter: the song's meter from ample 3 on)
      const noteBeats = midiBarBeats(playedParams(played, {}, version).meter, blockVersion(node, version), barBeats());
      return bent(await gmTwinAudio(params, playedParams(played, {}, version).ties, notes, first, bars, per, noteBeats));
    }
    if (item.voice === 'synth') {
      const ties = playedParams(played, {}, version).ties;
      channels = await renderSynthChannels(notes, { ...params, ties }, RATE, first, bars, per, signal, barBeats());
    } else if (item.voice === 'piano') {
      const pieces = restrikesTies(played, version) ? notes : joinTiedNotes(notes, per, barBeats());
      channels = [await renderPianoChannels(pieces, RATE, first, bars, per, signal, params, sampleMath(mathIsExact(playedParams(played, {}, version))))];
    } else if (item.voice === 'bass') channels = [await renderBassChannels(notes, RATE, first, bars, per, signal, params)];
    else {
      const render = item.tpl === 'guitar' ? previewGuitar : previewPitchedSampleSet;
      const strums = item.tpl === 'guitar' ? strumBars({ ...node, params }) : null;
      return bent(await render({ ...node, params, parts: [], strums }, context, signal, { firstBar: first, bars }, bars, async () => notes));
    }
    ({ channels } = bent({ sampleRate: RATE, channels }));   // before the channel mode, as the build
    if (params.channels === 'mono' && channels.length > 1) channels = [Float32Array.from(channels[0], (v, i) => (v + channels[1][i]) * 0.5)];
    if (params.channels === 'stereo' && channels.length === 1) channels = [channels[0], channels[0]];
    return { sampleRate: RATE, channels };
  }
  if (item.tpl === 'silence') return silenceAudio(params, Math.round(own.bars * samplesPerBar(RATE) * (context?.sampleRate || RATE) / RATE), context?.sampleRate || RATE);
  if ((item.tpl === 'import-audio' || item.tpl === 'ambience') && item.onClock && songChanges()) {
    // a recording of the project on the clock of the song (file-source-on-clock.mjs): the whole block from its bar, and the part of it that the window covers
    const node = flat().nodes.find((n) => n.id === (item.base || item.id)), parts = node?.parts ?? [];
    const origin = originOf(node), bars = Math.max(1,
      parts.length ? Math.max(...parts.map((p) => p.at + p.length)) - origin : previewSongBars(flat().nodes) - origin + 1),
      clock = SongClock.of(S.doc.project, RATE);
    const file = await projectFileOnClock(node, signal, RATE);
    if (!file) throw new Error(`${item.id}: its recording cannot be read on the clock of the song.`);
    const made = item.tpl === 'ambience' ? ambienceOnClock(file, params, String(await effectiveSeed(item.id)), clock, bars, RATE, origin)
      : importOnClock(file, playedParams({ ...node, params }, {}, songVersion(S.doc?.project)), clock, bars, RATE, item.port === 'body' || item.port === 'region' ? item.port : 'audio', origin);
    return inWindow(made, origin, { ...params, channels: undefined });
  }
  if (item.tpl === 'click' || item.tpl === 'import-audio' || item.tpl === 'ambience') {
    // sources from nothing or from a file of the project, made by the same functions as the "Build and play preview"
    const node = flat().nodes.find((n) => n.id === item.id), bars = own.bars, first = own.start, range = first > 1 ? { firstBar: first, bars } : null;
    if (item.tpl === 'click') return clickAudio(params, node?.parts || [], samplesPerBar(RATE), RATE, first, bars);
    const audio = item.tpl === 'import-audio' ? await importAudio(node, context, signal, new Map(), range, bars, item.port) : await previewAmbience(node, context, signal, range, bars);
    if (!audio) throw new Error(`${item.id} has no sound the browser can make.`);
    return audio;
  }
  if (item.tpl === 'vocoder') {
    // the voice (modulator) shapes the carrier; both come from the sounds the block works on, made again when a knob moves (2.4's second input idea, as two local inputs)
    const voice = inputs.get(item.inputs.find((l) => l.lane === 0)?.from), sound = inputs.get(item.inputs.find((l) => l.lane === 1)?.from);
    if (!voice || !sound) throw new Error('The vocoder needs a sound on both its modulator and its carrier.');
    return vocodeAudio(voice, sound, params, signal || new AbortController().signal);
  }
  if (CLOCK_EFFECTS.has(item.tpl) && item.onClock && songChanges()) {
    // a synced tremolo on the clock: the sound that comes in is the window of the song; it is put where it lies from the bar of the block, the wave counts the quarter notes from
    // there (clientside-tremolo.mjs) and the window is cut out again (the tremolo keeps no state)
    const node = flat().nodes.find((n) => n.id === (item.base || item.id)), input = inputs.get(item.inputs[0]?.from);
    if (!input) throw new Error(`${item.id} has no sound to work on.`);
    const origin = originOf(node), parts = node?.parts ?? [], bars = Math.max(1, parts.length ? Math.max(...parts.map((p) => p.at + p.length)) - origin : previewSongBars(flat().nodes) - origin + 1);
    const places = songPlaces(), shift = Math.round((places.secondsAt(own.firstBar) - places.secondsAt(origin)) * input.sampleRate), length = input.channels[0].length;
    const pad = Math.max(0, shift), start = Math.max(0, -shift);   // before the block: the window is shifted into the buffer; after it starts: zeros first
    const whole = { sampleRate: input.sampleRate, channels: input.channels.map((c) => { const out = new Float32Array(pad + length - start); out.set(c.subarray(start), pad); return out; }) };
    const made = await applyEffectOnClock(item.tpl, whole, params, SongClock.of(S.doc.project, RATE).from(origin), bars, signal);
    return { sampleRate: made.sampleRate, channels: made.channels.map((c) => { const out = new Float32Array(start + c.length - pad); out.set(c.subarray(pad), start); return out; }) };
  }
  if (item.tpl === 'join' || item.tpl === 'crossfade' || item.tpl === 'splitter') {
    const sounds = item.inputs.map((link) => ({ audio: inputs.get(link.from), lane: link.lane })).filter((entry) => entry.audio);
    if (!sounds.length) throw new Error(`${item.id} has no sound to work on.`);
    const rate = sounds[0].audio.sampleRate, bars = own.bars;
    if (item.tpl === 'splitter') return splitAudio(sounds[0].audio)[item.port];
    if (item.tpl === 'crossfade') return crossfadeAudio(sounds.find((s) => s.lane === 0)?.audio, sounds.find((s) => s.lane === 1)?.audio, params, bpm, own.firstBar, bars, rate, signal);
    return joinAudio(sounds.map((s) => ({ audio: s.audio, index: s.lane + 1 })), params, bpm, bars, rate, signal);
  }
  if (item.tpl === 'drums') {
    const node = flat().nodes.find((n) => n.id === item.id);
    const full = { ...playParams(params, blockVersion(node, songVersion(S.doc?.project))), tempo: bpm }, bars = own.bars, first = own.start;
    if (node?.hasSections || !builtinDrumSongSupported(full)) throw new Error('The live drums play beat-A and beat-B (and their song sequence); other patterns are built by the server.');
    if (drumWorkingSetBytes(bars * samplesPerBar(RATE)) > 128 * 1024 * 1024) throw new Error('The drums are too long for the live preview.');
    const activeBars = drumBars(node, bars, first);
    const channels = await renderBuiltinDrumChannels(full, await effectiveSeed(item.id), RATE, first, bars, activeBars, signal, [],
      { ...drumContext(item.id), placement: placementOf(node?.parts, full) });
    return { sampleRate: RATE, channels };
  }
  if (item.tpl === 'sampler' && item.onClock && songChanges()) {
    // a plain sampler on the clock of the song (the 2.0 twin without a patch is the build's 1.x render, to the sample)
    const node = nodeOf(item.id), sampler = await samplerForClock(node, signal);
    if (!sampler) throw new Error(`${item.id}: its file cannot be read for the clock of the song.`);
    return onClockAudio(item, node, params, playedNotes({ ...node, params }, await notesOf(item.midi, paramsOf), songVersion(S.doc?.project), true), signal, { sampler });
  }
  if (item.tpl === 'sampler') {
    const bars = own.bars, first = own.firstBar, per = samplesPerBar(RATE), file = String(params.file || '').replace(/^"|"$/g, '').trim();
    if (params.enabled === 'off') return { sampleRate: RATE, channels: [new Float32Array(bars * per)] };
    const notes = playedNotes({ ...nodeOf(item.id), params }, await notesOf(item.midi, paramsOf), songVersion(S.doc?.project)), decoded = await sampleOf(file, context);
    if (samplerWorkingSetBytes(bars * per, decoded.numberOfChannels, decoded.length, decoded.numberOfChannels) > 128 * 1024 * 1024) throw new Error('The sampler is too large for the live preview.');
    const sampleChannels = Array.from({ length: decoded.numberOfChannels }, (_, c) => decoded.getChannelData(c).slice());
    const hasSections = Boolean(flat().nodes.find((n) => n.id === item.id)?.hasSections);
    const played = stepParams('sampler', params, { sections: hasSections, version: blockVersion(nodeOf(item.id), songVersion(S.doc?.project)) });   // AmpleVersions.ForBuild
    const straight = await renderSamplerChannels(sampleChannels, decoded.sampleRate, notes, played, RATE, first, bars, per, signal);
    const { channels } = bendLive(item, { sampleRate: RATE, channels: straight }, notes, paramsOf, own.firstBar);
    return { sampleRate: RATE, channels: params.channels === 'mono' && channels.length > 1 ? [Float32Array.from(channels[0], (v, i) => (v + channels[1][i]) * 0.5)] : channels };
  }
  const input = inputs.get(item.inputs[0].from);
  if (!input) throw new Error(`${item.id} has no sound to work on.`);
  const bars = Math.max(1, Math.round((input.channels[0].length / input.sampleRate) / (barBeats() * 60 / bpm)));
  if (item.tpl === 'stretch' || item.tpl === 'granular' || item.tpl === 'denoise') {
    // the browser libraries of the build preview, made again from the input when a knob moves (streaming versions are not built, see plan/local-preview/streaming-decision.md); a stretch changes the length of the loop
    if (params.enabled === 'off') return input;
    const over = (bytes) => { if (bytes > 128 * 1024 * 1024) throw new Error(`The ${item.tpl} block is too long for the live preview.`); };
    const stop = signal || new AbortController().signal;
    if (item.tpl === 'stretch') { over(stretchWorkingSetBytes(input.channels[0].length, input.channels.length)); return { sampleRate: input.sampleRate, channels: await processStretchChannels(input.channels, input.sampleRate, params, stop) }; }
    if (item.tpl === 'granular') {
      over(granularWorkingSetBytes(input.channels));
      const seed = await effectiveSeed(item.id), timing = { tempo: bpm, firstBar: own.firstBar };
      return { sampleRate: input.sampleRate, channels: await processGranularChannels(input.channels, input.sampleRate, params, seed, stop, timing) };
    }
    over(denoiseWorkingSetBytes(input.channels));
    // the maths of the block as the build plays it (#2707)
    const M = sampleMath(mathIsExact(playedParams({ ...flat().nodes.find((n) => n.id === item.id), params }, {}, songVersion(S.doc?.project))));
    return { sampleRate: input.sampleRate, channels: await processDenoiseChannels(input.channels, input.sampleRate, params, M, stop) };
  }
  if (item.tpl === 'autotune') {
    // the same steps as the song preview (clientside-autotune.mjs); the pitch is found again when the input or a knob changes
    if (params.enabled === 'off') return input;
    // the maths of the block as the build plays it (#2707): its math line, else the word of its song's version (an ample 2 block reads legacy)
    const math = playedParams({ ...flat().nodes.find((n) => n.id === item.id), params }, {}, songVersion(S.doc?.project)).math;
    return autotuneAudio(input, { ...params, math }, { tempo: bpm, beatsPerBar: barBeats() });
  }
  if (item.tpl === 'trim') { const cut = trimAudio(input, params, bpm, own.firstBar); infos.set(item.id, cut.report.replace(/^trim: /, '').slice(0, 60)); return cut.audio; }
  if (item.tpl === 'pitch') {
    // the pitch of the build preview (granular or WSOLA in a worker), made again from its input when a knob moves; method voice and bend curves work as in the preview
    if (params.enabled === 'off') return input;
    const pitchParams = { ...params, math: playedParams({ ...flat().nodes.find((n) => n.id === item.id), params }, {}, songVersion(S.doc?.project)).math };
    if (pitchWorkingSetBytes(input.channels[0].length, input.channels.length, String(params.method || 'wsola').toLowerCase()) > 128 * 1024 * 1024) throw new Error('The pitch block is too long for the live preview.');
    const stop = signal || new AbortController().signal;
    return { sampleRate: input.sampleRate, channels: await processPitchChannels(input.channels, input.sampleRate, pitchParams, stop, { tempo: bpm, firstBar: own.firstBar }) };
  }
  if (item.tpl === 'normalize') {
    // the gain needs the whole sound, so the block is made again from its input when a knob moves (the measurement is the server's: peak, or BS.1770 loudness)
    const { gainDb } = params.enabled === 'off' ? { gainDb: 0 } : await normalizeGain(input, params, signal);
    infos.set(item.id, `${gainDb >= 0 ? '+' : ''}${gainDb.toFixed(1)} dB`);
    return normalizeAudio(input, params, signal);
  }
  if (item.tpl === 'reverse') return params.enabled === 'off' ? input : reverseAudio(input, signal);
  if (item.tpl === 'cut') return cutAudio(input, params, signal);
  if (item.tpl === 'fade') return fadeAudio(input, params, bpm, own.firstBar, signal);
  if (item.tpl === 'shift') return shiftAudio(input, params, bpm, bars, signal);
  if (item.tpl === 'chop') return chopAudio(input, params, bpm, signal);
  if (item.tpl === 'rewind') {
    if (String(params.sound || '').replace(/^"|"$/g, '') === 'fx') throw new Error('A rewind block with sound fx needs a sample on its fx input; the live preview cannot do that yet.');
    return rewindAudio(input, params, samplesPerBar(input.sampleRate), null, signal, (own.firstBar - 1) * samplesPerBar(input.sampleRate)).audio;
  }
  if (item.tpl === 'scratch') {
    const rate = input.sampleRate;
    return { sampleRate: rate, channels: await processScratchChannels(input.channels, params, rate, samplesPerBar(rate), own.firstBar, signal) };
  }
  throw new Error(`${item.tpl} cannot be made live.`);
}

/**
 * The bars a local block is made for (ownWindow), as in the build preview: a block that begins later counts from its own first bar, and its sound is then put where it begins. In a song with
 * later tempos or meters the blocks on the clock place themselves (inWindow), so the window is that of the song. id: the block.
 */
export function liveWindow(id) {
  const first = liveFirstBar(), bars = liveBars();
  return songChanges() ? { origin: 1, start: first, lead: 0, firstBar: first, bars } : ownWindow(placedBlocks(), id, first, bars);
}

export async function renderLocal(item, { inputs, ...given }) {
  const id = item.base || item.id, blocks = placedBlocks(), own = liveWindow(id), late = own.origin > 1;
  if (!own.bars) return { sampleRate: RATE, channels: [new Float32Array(liveBars() * samplesPerBar(RATE))] };   // it begins behind the window
  // the sounds a block works on lie on the time of the song already: it gets them from its own first bar on
  const fromOwnBar = (audio) => audio && { ...audio, channels: audio.channels.map((c) => c.subarray(own.lead * samplesPerBar(audio.sampleRate))) };
  const heard = late && inputs ? new Map([...inputs].map(([from, audio]) => [from, fromOwnBar(audio)])) : inputs;
  const made = await renderOwn(item, { ...given, inputs: heard }, own);
  if (songChanges() || !made?.channels) return made;
  // the take of a block with clips ends with its last clip, as in the build
  const length = KNOWS_ITS_END.has(item.tpl) ? 0 : takeLength(blocks, id, previewSongBars(flat().nodes)), per = samplesPerBar(made.sampleRate);
  return placeOwn(made, own.lead, per, length ? Math.max(0, length - own.firstBar + 1) * per : Infinity);
}

/** Forgets what was fetched for the open song (a different song, or the samples changed). */
export function forgetLocal() { cache.seeds.clear(); cache.clips.clear(); cache.samples.clear(); cache.sequences.clear(); }
document.addEventListener('ample:open', forgetLocal);
