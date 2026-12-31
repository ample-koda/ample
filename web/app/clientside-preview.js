// Hybrid preview: evaluate mix-family blocks locally and ask the server only for upstream blocks without a local renderer.
import { laneRole } from '../lib/clientside-lane.mjs';
import { floatExport } from '../lib/float-export.mjs';
import { api, getToken } from './api.js';
import { soloInPlan } from '../lib/live-chain-model.mjs';
import { placedBlocks } from './placed-blocks.js';
import { flat, S, build, notify, stopBuild, logProject } from './store.js';
import { nodeBarBeats, playsNotesIn } from '../lib/midi-meter.mjs';
import { exactNoteSteps, hasNewReading, readsFileExactly, saysOldReading, tiesByPitch } from '../lib/sound-words.mjs';
import { evaluate as evaluateNotePipeline, isExpression as isNotePipeline } from '../lib/note-pipeline.mjs';
import { playTransient } from './player.js';
import { soundPeaks } from '../lib/block-activity.mjs';
import { toast } from './ui.js';
import { masterAudioBuffer, mixAudioBuffers, sendAudioBuffers } from '../lib/clientside-mix.mjs';
import { barFrames, previewSongBars, tailBars, tailPlays } from '../lib/master-tail.mjs';
import { importedPort, placeImportedPorts } from '../lib/clientside-import-audio.mjs';
import { regionLinksAsAudio, renderLinksAsAudio, sumSaturated } from '../lib/loop-place.mjs';
import { crossfadeAudio, cutAudio, fadeAudio, joinAudio, reverseAudio, shiftAudio, splitAudio } from '../lib/clientside-sample-ops.mjs';
import { panAudio } from '../lib/clientside-pan.mjs';
import { widthAudio } from '../lib/clientside-width.mjs';
import { tremoloAudio } from '../lib/clientside-tremolo.mjs';
import { ringmodAudio, ringmodNeedsServer } from '../lib/clientside-ringmod.mjs';
import { roundingOf } from '../lib/rounding.mjs';
import { clickAudio } from '../lib/clientside-click.mjs';
import { controlledParams } from '../lib/clientside-controls.mjs';
import { bareExpression, looksLikeExpression, parseExpression } from '../lib/control-expression.mjs';
import { blendMix, connectedPoints, curveControl, expressionPoints, followControl, mapControl, mixPercent } from '../lib/clientside-control-curves.mjs';
import { AUTOMATABLE } from '../lib/automation-model.mjs';
import { peqAudio } from '../lib/clientside-peq.mjs';
import { volumeAudio } from '../lib/clientside-volume.mjs';
import { normalizeAudio } from '../lib/clientside-normalize.mjs';
import { trimAudio } from '../lib/clientside-trim.mjs';
import { CHANGED_MESSAGE, captureOf, changedSince } from '../lib/preview-guard.mjs';
import { delayAudio } from '../lib/clientside-delay.mjs';
import { deesserAudio } from '../lib/clientside-deesser.mjs';
import { vocodeAudio } from '../lib/clientside-vocoder.mjs';
import { talkboxAudio } from '../lib/clientside-talkbox.mjs';
import { galacticAudio } from '../lib/clientside-galactic.mjs';
import { basskitAudio } from '../lib/clientside-basskit.mjs';
import { orbitkickAudio } from '../lib/clientside-orbitkick.mjs';
import { leslieAudio } from '../lib/clientside-mda-leslie.mjs';
import { tapeAudio } from '../lib/clientside-tape.mjs';
import { loudnessAudio } from '../lib/clientside-mda-loudness.mjs';
import { subsynthAudio } from '../lib/clientside-mda-subsynth.mjs';
import { loadMacroTables, macroAudio, macroCost, macroPreviewProblem } from '../lib/clientside-macro.mjs';
import { loadModalSamples, modalAudio, modalCost, modalPreviewProblem } from '../lib/clientside-modal.mjs';
import { loadEPianoWaves, ePianoAudio, ePianoCost } from '../lib/clientside-mda-epiano.mjs';
import { dx10Audio, dx10Cost } from '../lib/clientside-mda-dx10.mjs';
import { oplAudio, oplCost } from '../lib/tracker-host/opl-block.mjs';
import { readOplBlock } from './opl-live.js';
import { samplerForClock } from './sampler-clock.js';
import { chopAudio } from '../lib/clientside-chop.mjs';
import { distortionAudio } from '../lib/clientside-distortion.mjs';
import { saturationAudio, saturationPatch } from '../lib/clientside-saturation.mjs';
import { lofiAudio, lofiPatch } from '../lib/clientside-lofi.mjs';
import { duckAudio } from '../lib/clientside-duck.mjs';
import { eqAudio } from '../lib/clientside-eq.mjs';
import { filterAudio } from '../lib/clientside-filter.mjs';
import { bitcrusherAudio } from '../lib/clientside-bitcrusher.mjs';
import { chorusAudio } from '../lib/clientside-chorus.mjs';
import { flangerAudio } from '../lib/clientside-flanger.mjs';
import { phaserAudio } from '../lib/clientside-phaser.mjs';
import { meterAudio } from '../lib/clientside-meter.mjs';
import { limiterAudio } from '../lib/clientside-limiter.mjs';
import { compressorAudio, thresholdLimits } from '../lib/clientside-compressor.mjs';
import { gateAudio } from '../lib/clientside-gate.mjs';
import { denoiseWorkingSetBytes, processDenoiseChannels } from './studio/preview/denoise.js';
import { granularWorkingSetBytes, parseEffectiveGranularSeed, processGranularChannels } from '../lib/clientside-granular.mjs';
import { BUILD_RATE, convolutionWorkingSetBytes, mapConvolutionImpulse, processConvolutionChannels } from '../lib/clientside-convolution.mjs';
import { processScratchChannels, scratchWorkingSetBytes } from '../lib/clientside-scratch.mjs';
import { rewindAudio } from '../lib/clientside-rewind.mjs';
import { autotuneAudio, melodyOf } from '../lib/clientside-autotune.mjs';
import { pitchWorkingSetBytes, processPitchChannels } from '../lib/clientside-pitch.mjs';
import { bendCurveOfNotes, bendTake, bendWithCurve, clipBends } from '../lib/pitch-bend.mjs';
import { renderLlamaRange, LLAMA_PRE_ROLL_BARS } from '../lib/clientside-delay-llama.mjs';
import { processStretchChannels, stretchWorkingSetBytes } from '../lib/clientside-stretch.mjs';
import { processReverbChannels, reverbWorkingSetBytes } from '../lib/clientside-reverb.mjs';
import { renderSynthChannels, synthWorkingSetBytes } from '../lib/clientside-synth.mjs';
import { previewSynth2, SYNTH2_PRE_ROLL_BARS } from '../lib/clientside-synth2.mjs';
import { blockSectionsAsRead } from '../lib/synth-editing.mjs';
import { bassWorkingSetBytes, renderBassChannels } from '../lib/clientside-bass.mjs';
import { renderSamplerChannels, samplerWorkingSetBytes } from '../lib/clientside-sampler.mjs';
import { previewSampler2, SAMPLER2_PRE_ROLL_BARS } from '../lib/clientside-sampler-two.mjs';
import { chokeGroupPeers, chokeNotesOrThrow, chokeSectionGroups, voiceChokes, voiceGroupsCut } from '../lib/voice-sampler-patch.mjs';
import { checkPreviewCost, guitarCost, llamaCost, PREVIEW_COST_LIMIT_S } from '../lib/preview-cost.mjs';
import { renderSequenceChannels, sequencePlanFirst, sequencePreviewPlan, sequencerWorkingSetBytes } from '../lib/clientside-sequencer.mjs';
import { pipelineLoop } from '../lib/clip-loop.mjs';
import { clipPlaces, notePlaces, placementOf, placeNotes, restarts } from '../lib/clip-places.mjs';
import { silentBars } from '../lib/note-gaps.mjs';
import { gapBars, gapsOf, playedNotes, silencesGaps } from '../lib/played-notes.mjs';
import { sequencerBarBeats } from '../lib/sequencer-meter.mjs';
import { pianoWorkingSetBytes, renderPianoChannels } from '../lib/clientside-piano.mjs';
import { gainCurvePlan } from '../lib/gain-curve.mjs';
import { joinTiedNotes, tieFramesOf } from '../lib/note-frames.mjs';
import { transposeMidiEvents } from '../lib/clientside-midi-transpose.mjs';
import { chordMidiEvents } from '../lib/clientside-midi-chord.mjs';
import { quantizeMidiEvents } from '../lib/clientside-midi-quantize.mjs';
import { humanizeMidiEvents } from '../lib/clientside-midi-humanize.mjs';
import { strumMidiEvents } from '../lib/clientside-midi-strum.mjs';
import { arpeggiateMidiEvents } from '../lib/clientside-midi-arpeggiator.mjs';
import { marblesMidiEvents } from '../lib/clientside-midi-marbles.mjs';
import { midiSourceEvents } from '../lib/clientside-midi-source.mjs';
import { buildChannels } from '../lib/dsp-song-sources.mjs';
import { ambienceWorkingSetBytes, processAmbienceChannels } from '../lib/clientside-ambience.mjs';
import { keepsStereo } from '../lib/voice-sampler.mjs';
import { openSoundFile, soundFileChannels } from '../lib/sound-file.mjs';
import { builtinDrumSongSupported, drumWorkingSetBytes, renderBuiltinDrumChannels } from '../lib/clientside-drums.mjs';
import { resolveDrums } from './drum-folders.js';
import { blockVersion, playParams, songVersion } from '../lib/drum-grid.mjs';
import { floatAll, keepFloatMode, setFloatAll, setFloatForBlock } from '../lib/float-all.mjs';
import { blockMode, floatModeOf, makesFloat, needsFloatInput } from '../lib/take-precision.mjs';
import { isDeepWav } from '../lib/float-wav.mjs';
import { mathIsExact, playedParams, restrikesTies, stepParams } from '../lib/ample-steps.mjs';
import { sampleMath } from '../lib/sample-math.mjs';

import { drumSong, onlyVoiceSections } from './drum-song.js';
import { renderTrackerBlock } from '../lib/clientside-tracker.mjs';
import { barsOf } from '../lib/tracker-host/arrangement.mjs';
import { notesAreElsewhere, trackerRange, trackerState } from './tracker-source.js';
import { guitarSampleNotes, renderGuitarChannels } from '../lib/clientside-guitar.mjs';
import { pitchedSampleNotes, pitchedSampleWorkingSetBytes, renderPitchedSamples } from '../lib/clientside-pitched-samples.mjs';
import { barBeats } from '../lib/meter.mjs';
import { MAP_REASON } from '../lib/tempo-map-play.mjs';
import { previewOnClock } from '../lib/clock-preview.mjs';
import { setWaves as setEPianoWaves } from '../lib/mda-epiano-core.mjs';
import { setTables as setMacroTables } from '../lib/macro-tables.mjs';
import { setSamples as setModalSamples } from '../lib/modal-core.mjs';
import { SongClock } from '../lib/song-clock.mjs';
import { songChanges, songPlaces } from './song-time.js';
import { clipLevelProblem, clipNoteEvents, hasTiedNotes, midiFileMeterProblem, noteSourceProblem } from '../lib/preview-note-sources.mjs';
import { PREVIEW_RATE } from '../lib/preview-rate.mjs';
import { blockOrigin, cutTakeToRange, KNOWS_ITS_END, laysOnFirstFrames, ownWindow, placeOwn, rangeTakeReason, readsKeyElsewhere, readsOtherBars, takeLength } from '../lib/range-take.mjs';

// the maths of a block as the build plays it (#2707): its math line, else the word its song's version gives it (the steps write it into an ample 2 block)
/** The notes that a block plays: none begins in a gap between its clips (GapNotes). */
const playedBy = (node, notes) => playedNotes(node, notes, songVersion(S.doc?.project));
const playedMath = (node) => sampleMath(mathIsExact(playedParams(node, {}, songVersion(S.doc?.project))));

let controller = null;
let running = false;
const decodedMemoryLimit = 512 * 1024 * 1024;
export const clientPreviewRunning = () => running;
/** What the preview is busy with: how many of the blocks it needs are done, the block it works on now, and the phase after the last block. Null when no preview is being prepared. */
let progress = null;
export const clientPreviewProgress = () => progress;
const progressListeners = new Set();
/** Called when a block of the preview starts or finishes or a phase begins; notify() would redraw the whole page each time. */
export const subscribePreviewProgress = (f) => { progressListeners.add(f); return () => progressListeners.delete(f); };
export function cancelClientPreview() { controller?.abort(); if (running && S.build.running) stopBuild(); }

let lastMix = null;

/** The last client mix as a WAV file with the chosen export options ({ depth: 16|24|32, limiter, dither }); null when there is none. See web/lib/float-export.mjs. */
export function exportClientMix(options = {}) {
  if (!lastMix) return null;
  const bytes = floatExport(lastMix.channels.map((c) => Float32Array.from(c)), lastMix.sampleRate, { depth: options.depth ?? 24, limiter: options.limiter ?? true, dither: options.dither ?? true });
  return new Blob([bytes], { type: 'audio/wav' });
}

function encodeWav(audio) {
  const channels = audio.channels.length, frames = audio.channels[0].length, bytes = new ArrayBuffer(44 + frames * channels * 2), view = new DataView(bytes);
  const write = (at, text) => [...text].forEach((char, index) => view.setUint8(at + index, char.charCodeAt(0)));
  write(0, 'RIFF'); view.setUint32(4, bytes.byteLength - 8, true); write(8, 'WAVE'); write(12, 'fmt ');
  view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, channels, true);
  view.setUint32(24, audio.sampleRate, true); view.setUint32(28, audio.sampleRate * channels * 2, true);
  view.setUint16(32, channels * 2, true); view.setUint16(34, 16, true); write(36, 'data'); view.setUint32(40, frames * channels * 2, true);
  let offset = 44;
  for (let frame = 0; frame < frames; frame++) for (let channel = 0; channel < channels; channel++) {
    const value = Math.max(-1, Math.min(1, audio.channels[channel][frame]));
    view.setInt16(offset, Math.round(value * (value < 0 ? 32768 : 32767)), true); offset += 2;
  }
  return new Blob([bytes], { type: 'audio/wav' });
}

/** The inputs of a mix at one sample rate (the highest of them): a built take is decoded at the rate of the page's audio context, the 2.0 twins render at
 * 44.1 kHz and the other local blocks at the preview rate, and a mix of them was refused. */
async function sameRate(inputs) {
  const rate = Math.max(...inputs.map((item) => item.audio.sampleRate));
  for (const item of inputs) if (item.audio.sampleRate !== rate) item.audio = await resampled(item.audio, rate);
}

async function resampled(audio, rate) {
  const Offline = window.OfflineAudioContext || window.webkitOfflineAudioContext, count = audio.channels.length, length = audio.channels[0].length;
  const offline = new Offline(count, Math.max(1, Math.round(length * rate / audio.sampleRate)), rate);
  const buffer = offline.createBuffer(count, Math.max(1, length), audio.sampleRate);
  audio.channels.forEach((channel, index) => buffer.copyToChannel(channel, index));
  const player = offline.createBufferSource();
  player.buffer = buffer; player.connect(offline.destination); player.start();
  const out = await offline.startRendering();
  return { sampleRate: rate, channels: Array.from({ length: out.numberOfChannels }, (_, index) => out.getChannelData(index).slice()) };
}

function cacheAudio(id, audio, cache) {
  const size = audio.channels.reduce((sum, channel) => sum + channel.byteLength, 0);
  const used = [...cache.values()].reduce((total, item) => total + item.channels.reduce((sum, channel) => sum + channel.byteLength, 0), 0);
  if (used + size > decodedMemoryLimit) throw new Error('This full-length client preview exceeds the 512 MiB audio buffer limit. Choose a shorter arrangement range or build and play the server render.');
  cache.set(id, audio);
  return audio;
}

// block -> take id for the blocks that already have a preview take. One dry-run request tells which they are, so only the blocks that really need rendering start a build (each build is a line block in the build log and costs about half a second).
// the last finished preview: pressing play again with nothing changed (same song text, same takes) plays it at once instead of preparing it again
let lastPreview = null;
let plannedTakes = null;
async function planTakes(signal) {
  if (S.range) return null;   // the dry run says nothing about a range of bars
  try {
    const plan = await api.get(`/api/build/status?path=${encodeURIComponent(S.path)}&intent=preview`, signal);
    return plan.ok ? { takes: new Map((plan.blocks || []).filter((block) => block.status === 'cached' && block.takeId).map((block) => [block.block, block.takeId])), signature: JSON.stringify((plan.blocks || []).map((block) => [block.block, block.status, block.takeId])) } : null;
  } catch { return null; }
}

// role: the lane of a sequencer that was asked for (lane2); the plain take is the mix of all lanes, which must not stand for one lane (issue 80)
// The blocks of which the sound can be taken from the build instead of being made here: effects and mixes (a send has two outputs and a sequencer its lanes, so they are not).
// the effects whose automated mix the server renders at mix 100 and blends per sample (Effects.cs mixAutomated)
const MIX_BLENDED = new Set(['delay', 'reverb', 'chorus', 'flanger', 'phaser', 'bitcrusher']), AUTOMATED = /^\s*(?:auto|lfo|env|fadein|fadeout)\s*\(/i;
// the parameters that follow the points of a control here (a gain that follows a curve or a control stays with the build when its sound is an approximate local instrument, see the volume branch)
const FOLLOWS_POINTS = {
  delay: ['mix'], reverb: ['mix'], chorus: ['mix'], flanger: ['mix'], phaser: ['mix'], bitcrusher: ['mix'],
  filter: ['cutoff', 'resonance'], pan: ['pan'], compressor: ['threshold'], width: ['width'], pitch: ['semitones'], stretch: ['speed'], volume: ['gain', 'fader'], bus: ['fader'], mixer: ['fader'],
};
// the range of an automatable parameter that the automation editor does not list (a connected control is scaled to it; the template says the same)
const CONTROL_BLOCKS = new Set(['curve', 'map', 'follow']);
const OTHER_RANGES = { stretch: { speed: { min: 25, max: 400 } }, width: { width: { min: 0, max: 200 } } };
const REUSABLE = new Set(['volume', 'eq', 'peq', 'filter', 'compressor', 'duck', 'distortion', 'delay', 'reverb', 'convolution', 'chorus', 'tremolo', 'pan', 'width', 'phaser', 'flanger', 'gate', 'limiter', 'deesser', 'bitcrusher', 'mixer', 'bus', 'master']);
const reusableTake = (node, output) => REUSABLE.has(node.tpl) && ['', 'audio', 'out', 'mix', 'master'].includes(output || '') && Boolean(plannedTakes?.has(node.id));

async function buildAudio(node, context, signal, cache, serverSources, role = '', reused = null) {
  const cacheKey = role ? `${node.id}:${role}` : node.id;
  if (cache.has(cacheKey)) return cache.get(cacheKey);
  signal.throwIfAborted();
  let takeId = plannedTakes?.get(node.id);
  if (!takeId) {
    const report = await build(node.id, S.range || null, 'preview');
    signal.throwIfAborted();
    if (!report) throw new Error(`Could not prepare server audio for “${node.id}”. Check the build log.`);
    const item = (report.blocks || []).find((block) => (block.block ?? block.Block) === node.id);
    const status = item?.status ?? item?.Status;
    if (status === 'failed' || status === 'skipped' || status === 'waiting') throw new Error(`Server audio for “${node.id}” is ${status}.`);
    takeId = item?.takeId ?? item?.TakeId ?? S.build.takes[node.id];
  }
  if (!takeId) throw new Error(`The server did not return audio for “${node.id}”.`);
  const response = await fetch(`/api/takes/${encodeURIComponent(takeId)}/download?format=wav${role ? `&role=${encodeURIComponent(role)}` : ''}`, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!response.ok) throw new Error(`Could not read the stored audio for “${node.id}${role ? ` (${role})` : ''}” (${response.status}).`);
  const decoded = await context.decodeAudioData(await response.arrayBuffer());
  let audio = { sampleRate: decoded.sampleRate, channels: Array.from({ length: decoded.numberOfChannels }, (_, channel) => decoded.getChannelData(channel).slice()) };
  // every take starts at its block's own start also for a range (an arranged block's at bar 1: the build makes it over the whole song), so the range is cut
  // here, as the server's mixer does (range-take.mjs)
  const blocks = placedBlocks();
  // the master of a build of some bars is those bars already
  if (S.range && !(node.tpl === 'master' && songChanges())) {
    const barSeconds = barBeats() * 60 / (Number(S.doc?.project?.tempo) || 120), secondsAt = songChanges() ? (bar) => songPlaces().secondsAt(bar) : null;
    // a block that begins later gives its own bars, as its twin does (ownWindow); the mixer places them
    const own = ownWindow(blocks, node.id, S.range.firstBar, S.range.bars), { start, bars } = own.bars ? own : { start: S.range.firstBar, bars: S.range.bars };
    audio = cutTakeToRange(audio, { firstBar: start, bars, origin: blockOrigin(blocks, node.id), barSeconds, secondsAt });
  }
  (reused ?? serverSources).add(node.id);
  return cacheAudio(cacheKey, audio, cache);
}

export async function effectiveSeed(block, signal) {
  const query = new URLSearchParams({ path: S.path, block });
  const response = await fetch(`/api/control/seed?${query}`, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!response.ok) throw new Error(`Could not read the effective seed for “${block}” (${response.status}).`);
  const seed = parseEffectiveGranularSeed(await response.text());
  if (seed === null) throw new Error(`AMPLE did not return an exact seed for “${block}”.`);
  return seed;
}

async function fetchConvolutionImpulse(block, params, context, sampleRate, signal) {
  const response = await fetch('/api/effects/impulse', { method: 'POST', headers: { 'X-Ample-Token': getToken(), 'Content-Type': 'application/json' }, body: JSON.stringify({ path: S.path, block, params }), signal });
  if (!response.ok || Number(response.headers.get('content-length')) > 8 * 1024 * 1024) throw new Error(`The selected impulse for “${block}” is unavailable for local preview.`);
  const bytes = await response.arrayBuffer();
  if (bytes.byteLength > 8 * 1024 * 1024) throw new Error(`The selected impulse for “${block}” is too large for local preview.`);
  // decoded at the rate of the preview (the browser's resampler, not a linear one) and at the build's rate, which sets the wet level (mapConvolutionImpulse)
  const channelsOf = (decoded) => Array.from({ length: decoded.numberOfChannels }, (_, channel) => decoded.getChannelData(channel));
  const decodeAt = (rate) => new OfflineAudioContext(1, 1, rate).decodeAudioData(bytes.slice(0));
  let decoded, build = null;
  try { decoded = await decodeAt(sampleRate); build = channelsOf(await decodeAt(BUILD_RATE)); } catch { decoded = await context.decodeAudioData(bytes.slice(0)); }
  return mapConvolutionImpulse(channelsOf(decoded), decoded.sampleRate, sampleRate, params, build);
}

/** The ppq of a midi-clip as the engine reads it (Renderers.MidiClip): the written number, else 1000000. */
const clipPpq = (value) => (/^\d+$/.test(String(value ?? '').trim()) ? Number(String(value).trim()) : 1_000_000);

/** The notes a clip gives, as the build does: none in a gap between its clips (played-notes.mjs). */
export const fetchClipNotes = async (node, signal, cache) => playedBy(node, await readClipNotes(node, signal, cache));

async function readClipNotes(node, signal, cache) {
  if (cache.has(node.id)) return cache.get(node.id);
  const source = String(node.params.notes || '').trim(), byNumber = !tiesByPitch(node.params, blockVersion(node, songVersion(S.doc?.project)));
  if (source && isNotePipeline(source)) {
    // a note pipeline: worked out here when it is plain (the same exact maths as the server); anything else is left to the server render
    const { pipelineSources, masterSeedOfSong, streamsOf, songAssertions } = await import('./roll-views.js');
    const made = evaluateNotePipeline(source, {
      sources: pipelineSources(), tempo: Number(S.doc?.project?.tempo) || 120, beatsPerBar: Number(S.doc?.project?.beatsPerBar) || 4,
      limit: 20000, master: masterSeedOfSong(), streams: streamsOf(node), assertions: songAssertions(node),
      version: blockVersion(node, songVersion(S.doc?.project)),   // strum and humanize read ties from ample 2 on
      exactSteps: exactNoteSteps(node.params, blockVersion(node, songVersion(S.doc?.project))),
    });
    const places = notePlaces(node.parts, node.params), events = made.notes === null ? null : clipNoteEvents(made.notes, { beatsPerBar: barBeats(), byNumber });
    const notes = events ? placeNotes(pipelineLoop(events, playedParams(node, {}, songVersion(S.doc?.project)), node.parts, places), places, barBeats()) : null;
    cache.set(node.id, notes);
    return notes;
  }
  // a written notes text is read as the engine reads it (without its quotes, tied pieces, ticks when the clip has its own ppq); what is not keeps the take.
  // The server still says what the clip plays (its loop and bars); the text gives the tie marks, which its answer does not carry.
  let tied = null;
  if (source) {
    const read = clipNoteEvents(source, { ppq: clipPpq(node.params.ppq), beatsPerBar: barBeats(), byNumber });
    if (!read || hasTiedNotes(read) && String(node.params.loop || '').trim()) { cache.set(node.id, null); return null; }
    const places = notePlaces(node.parts, node.params);
    if (hasTiedNotes(read) && places) { const placed = placeNotes(read, places, barBeats()); cache.set(node.id, placed); return placed; }   // the server's answer has no tie marks
    if (hasTiedNotes(read)) tied = new Set(read.filter((n) => n.tie).map((n) => `${n.bar}:${Math.round(n.beat * 1e6)}:${n.pitch}`));
  }
  const response = await fetch('/api/midi/clip-notes', { method: 'POST', headers: { 'X-Ample-Token': getToken(), 'Content-Type': 'application/json' }, body: JSON.stringify({ path: S.path, block: node.id }), signal });
  if (!response.ok) { cache.set(node.id, null); return null; }
  const data = await response.json();
  const notes = String(data.text || '').trim().split(/\s+/).filter(Boolean).map((entry) => {
    const [bar, beat, beats, pitch, velocity] = entry.split(':').map(Number);
    return { bar, beat, beats, pitch, velocity, pan: 0 };
  });
  const result = notes.every((note) => Object.values(note).every(Number.isFinite)) ? notes : null;
  if (result && tied) for (const note of result) if (tied.has(`${note.bar}:${Math.round(note.beat * 1e6)}:${note.pitch}`)) note.tie = true;
  cache.set(node.id, result);
  return result;
}

async function fetchMidiSourceNotes(node, signal, cache) {
  if (cache.has(node.id)) return cache.get(node.id);
  const file = String(node.params.file || '').replace(/^"|"$/g, ''), track = String(node.params.track || 'all').replace(/^"|"$/g, '');
  if (!file) { cache.set(node.id, null); return null; }
  const query = new URLSearchParams({ file, track });
  const response = await fetch(`/api/midi/notes?${query}`, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!response.ok) { cache.set(node.id, null); return null; }
  const data = await response.json();
  const events = midiSourceEvents(data, node.parts, Number(node.params.bars) || 8, nodeBarBeats(node, S.doc?.project), restarts(node.params));   // MidiMeter
  const result = events && events.length <= 20000 ? events : null;
  cache.set(node.id, result);
  return result;
}

export /** The sound of an import-audio block, or one of its ports: `audio` (the whole loop), `body` (the loop without its seam) or `region` (only the seam). */
async function importAudio(node, context, signal, cache, range, totalBars, port = 'audio') {
  const key = port === 'audio' ? node.id : `${node.id}:${port}`;
  if (cache.has(key)) return cache.get(key);
  const audio = await projectFileAudio(node, context, signal, [...cache.values()].reduce((total, item) => total + item.channels.reduce((sum, channel) => sum + channel.byteLength, 0), 0));
  const sampleRate = audio.sampleRate, tempoMilli = Math.round((Number(S.doc?.project?.tempo) || 92) * 1000),
    samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / tempoMilli), placement = placementOf(node.parts, node.params);
  const firstAt = node.parts.length ? Math.min(...node.parts.map((p) => p.at)) : 1, partAt = placement?.places ? placement.origin : node.parts[0]?.at || 1;
  const params = playedParams(node, {}, songVersion(S.doc?.project));   // the words that keep the reading of an older song
  return cacheAudio(key, importedPort(placeImportedPorts(audio, params, samplesPerBar, totalBars, range, partAt, sampleRate, barBeats(), null, placement?.places, firstAt), port), cache);
}

/**
 * The recording of a block (import-audio, ambience) as the build reads it, for a song with later tempos or meters (file-source-on-clock.mjs): the WAV is read by the twin of the
 * build's reader (sound-file.mjs; with the reading of ample 3 buildChannels), not by the browser's decoder, so the samples are the build's.
 * Null for a file that is not a WAV the twin reads.
 */
export async function projectFileOnClock(node, signal, rate) {
  const response = await fetch(`/api/project/audio?path=${encodeURIComponent(String(node.params.file || ''))}`, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!response.ok) return null;
  const bytes = await response.arrayBuffer();
  if (bytes.byteLength > decodedMemoryLimit) return null;
  const wav = new Uint8Array(bytes), { exact, deep, moved, file } = fileReading(node, wav, rate);
  await saysItReads(node, file, rate);
  signal?.throwIfAborted();
  try {
    return { sampleRate: rate, deep, moved, file, channels: exact ? soundFileChannels(wav, rate, deep && !loopsFile(node), file ?? undefined) : buildChannels(wav, rate) };
  } catch { return null; }
}

// a long file at another rate is worked out on the page itself (about 0.8 seconds for each minute), and the page stands still so long: it says so first, and gets the time to draw it
async function saysItReads(node, file, rate) {
  if (!file || file.atRate || file.length < 30 * rate) return;
  toast(`Reading the sound file of “${node.id}”. This can take a few seconds…`);
  await new Promise((done) => { setTimeout(done, 60); });
}

// a loop and a crossfade go the 16-bit way in the build (ImportAudioRenderer.FloatPlaced)
const loopsFile = (node) => node.params.loop === 'on' || Number.parseFloat(String(node.params.crossfade ?? '').replace(/^"/, '')) > 0;

/**
 * How the build reads the file of a block. `exact`: a block that keeps both channels of every file (file-read, ample 4). `deep`: it plays the file at full depth
 * (ImportAudioRenderer.FloatPlaced): 24 bits or more at the rate, or from ample 4 on any WAV at another rate (`moved`), in a song or a block with float takes. @ample:file-read
 */
function fileReading(node, wav, rate) {
  const exact = readsFileExactly(playedParams(node, {}, songVersion(S.doc?.project)));
  if (node.tpl !== 'import-audio') return { exact, deep: false, moved: false };   // an ambience reads 16 bits
  const floats = makesFloat('import-audio', false, blockMode(floatModeOf(S.doc?.project), node.params.takes));
  if (!exact) return { exact: false, deep: floats && isDeepWav(wav, rate), moved: false };
  let file = null;
  try { file = openSoundFile(wav, rate); } catch { /* no WAV the build reads as one, or refused there: the caller says so */ }
  const moved = Boolean(file) && !file.atRate;
  return { exact: true, deep: floats && Boolean(file) && (moved || file.bits >= 24), moved, file };
}

/** The recording of a block (import-audio, ambience) decoded at the preview rate: stereo when the build keeps it so, else mono. `used`: the bytes of the sounds already held. */
export async function projectFileAudio(node, context, signal, used = 0, rate = PREVIEW_RATE) {
  const path = String(node.params.file || '');
  const response = await fetch(`/api/project/audio?path=${encodeURIComponent(path)}`, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!response.ok) throw new Error(`Could not read project audio for “${node.id}” (${response.status}).`);
  const bytes = await response.arrayBuffer();
  if (bytes.byteLength > decodedMemoryLimit) throw new Error('This project audio is too large for a local preview.');
  const { exact, deep, moved, file } = fileReading(node, new Uint8Array(bytes), rate);
  if (moved && node.params.loop === 'on') {
    // the join of a loop at another rate is worked out as the build does it (clientside-import-audio.mjs): the browser's own change of the rate hears silence there, a faint tick
    if (used + file.length * file.channels * Float32Array.BYTES_PER_ELEMENT > decodedMemoryLimit) throw new Error('This project audio is too large for a local preview.');
    await saysItReads(node, file, rate);
    signal?.throwIfAborted();
    return { sampleRate: rate, deep, moved, file, channels: soundFileChannels(new Uint8Array(bytes), rate, false, file) };
  }

  const keeps = keepsStereo(new Uint8Array(bytes), rate);   // read before decoding, which detaches the bytes
  const decoded = await context.decodeAudioData(bytes), stereo = exact ? decoded.numberOfChannels === 2 : keeps;
  if (exact && decoded.numberOfChannels > 2) {
    throw new Error(`The sound file of “${node.id}” has ${decoded.numberOfChannels} channels; only a file with one or two channels can be played.`);
  }
  const sampleRate = rate, Offline = window.OfflineAudioContext || window.webkitOfflineAudioContext;
  const projectedFrames = Math.ceil(decoded.duration * sampleRate), projectedBytes = projectedFrames * Float32Array.BYTES_PER_ELEMENT;
  if (used + projectedBytes > decodedMemoryLimit) throw new Error('This project audio is too large for a local preview.');
  let mono = decoded;
  if (decoded.numberOfChannels > 1 && !stereo) {
    const inputs = Array.from({ length: decoded.numberOfChannels }, (_, channel) => decoded.getChannelData(channel)), output = context.createBuffer(1, decoded.length, decoded.sampleRate), monoChannel = output.getChannelData(0);
    for (let frame = 0; frame < decoded.length; frame++) for (const input of inputs) monoChannel[frame] += input[frame] / inputs.length;
    mono = output;
  }
  let source = mono;
  if (mono.sampleRate !== sampleRate) {
    if (!Offline) throw new Error('Local sample-rate conversion is unavailable in this browser.');
    const resampler = new Offline(mono.numberOfChannels, projectedFrames, sampleRate), player = resampler.createBufferSource();
    player.buffer = mono; player.connect(resampler.destination); player.start(); source = await resampler.startRendering();
  }
  return { sampleRate, deep, moved, channels: Array.from({ length: source.numberOfChannels }, (_, channel) => source.getChannelData(channel).slice()) };
}

export async function previewAmbience(node, context, signal, range, totalBars) {
  if (String(node.params.enabled || 'on') === 'off') {
    const firstBar = range?.firstBar || 1, bars = range?.bars || totalBars, tempoMilli = Math.round((Number(S.doc?.project?.tempo) || 92) * 1000), samplesPerBar = Math.floor(barBeats() * 60 * PREVIEW_RATE * 1000 / tempoMilli);
    return { sampleRate: PREVIEW_RATE, channels: [new Float32Array(bars * samplesPerBar)] };
  }
  if (node.parts.length !== 1) throw new Error('Local ambience preview currently needs one continuous block placement.');
  const file = String(node.params.file || '').replace(/^"|"$/g, ''), response = await fetch(`/api/project/audio?path=${encodeURIComponent(file)}`, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!response.ok) throw new Error(`Could not read ambience source for “${node.id}” (${response.status}).`);
  const bytes = await response.arrayBuffer();
  if (bytes.byteLength > decodedMemoryLimit) throw new Error('The ambience source is too large for local preview.');
  const { exact } = fileReading(node, new Uint8Array(bytes), PREVIEW_RATE), keeps = keepsStereo(new Uint8Array(bytes), PREVIEW_RATE);   // before decoding, which detaches the bytes
  const decoded = await context.decodeAudioData(bytes), sampleRate = PREVIEW_RATE, Offline = window.OfflineAudioContext || window.webkitOfflineAudioContext;
  if (decoded.numberOfChannels > 2) throw new Error('Local ambience preview supports mono or stereo sources.');
  const stereo = exact ? decoded.numberOfChannels === 2 : keeps;
  const channelsAtTarget = stereo ? 2 : 1, projectedFrames = Math.ceil(decoded.duration * sampleRate);
  let input = decoded;
  if (channelsAtTarget === 1 && decoded.numberOfChannels > 1) {
    input = context.createBuffer(1, decoded.length, decoded.sampleRate);
    const mono = input.getChannelData(0);
    for (let frame = 0; frame < decoded.length; frame++) for (let channel = 0; channel < decoded.numberOfChannels; channel++) mono[frame] += decoded.getChannelData(channel)[frame] / decoded.numberOfChannels;
  }
  let source = input;
  if (input.sampleRate !== sampleRate) {
    if (!Offline) throw new Error('Local ambience sample-rate conversion is unavailable in this browser.');
    const resampler = new Offline(channelsAtTarget, projectedFrames, sampleRate), player = resampler.createBufferSource();
    player.buffer = input; player.connect(resampler.destination); player.start(); source = await resampler.startRendering();
  }
  const firstBar = range?.firstBar || 1, bars = range?.bars || totalBars, tempoMilli = Math.round((Number(S.doc?.project?.tempo) || 92) * 1000), samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / tempoMilli), outputFrames = bars * samplesPerBar;
  const part = node.parts[0], offset = (firstBar - part.at) * samplesPerBar, inputChannels = Array.from({ length: source.numberOfChannels }, (_, channel) => source.getChannelData(channel).slice());
  if (ambienceWorkingSetBytes(inputChannels[0].length, outputFrames, inputChannels.length, offset) > 128 * 1024 * 1024) throw new Error('This ambience preview exceeds its 128 MiB working-set limit.');
  const seed = await effectiveSeed(node.id, signal), channels = await processAmbienceChannels(inputChannels, node.params, seed, sampleRate, outputFrames, offset, signal);
  const activeStart = Math.min(outputFrames, Math.max(0, -offset)), activeEnd = Math.min(outputFrames, Math.max(0, part.length * samplesPerBar - offset));
  for (const channel of channels) { channel.fill(0, 0, activeStart); channel.fill(0, Math.max(activeStart, activeEnd)); }
  return { sampleRate, channels };
}

/**
 * What the clips say about the strums of a guitar, as the build has it (SampledInstruments.Guitar): it never strums in a gap between its clips; whether the last strum before the gap stops at the
 * bar line is its word (stopsAtGaps); it stops as well where a clip that gives its chords has a gap (silent: PlayedNotes.StrumStops), and its take ends with its last clip (endBar).
 * node: with the params that play.
 */
export function strumBars(node) {
  const doc = S.moduleStack.length ? S.moduleDoc : S.doc, version = songVersion(S.doc?.project);
  const rings = !hasNewReading('gap-notes', node.params, blockVersion(node, version)), known = node.parts.length > 0 && node.parts.every((p) => p.length > 0);
  return { gaps: gapsOf(node.parts), stopsAtGaps: silencesGaps(node, version), silent: rings ? [] : silentBars(new Map((doc?.blocks || []).map((b) => [b.name, b])), version, node.id),
    endBar: known ? Math.max(...node.parts.map((p) => p.at + p.length)) - Math.min(...node.parts.map((p) => p.at)) : 0 };
}

/** A block whose clips are counted from its own first bar, as its notes are: what an instrument of the preview is made from (ownWindow). */
const inOwnBars = (node) => (node.parts.length ? { ...node, parts: node.parts.map((part) => ({ ...part, at: part.at - Math.min(...node.parts.map((p) => p.at)) + 1 })) } : node);

export async function previewGuitar(node, context, signal, range, totalBars, resolveMidiNotes) {
  const tempo = Number(S.doc?.project?.tempo) || 120;   // the estimate (preview-cost.mjs) comes before any sample is fetched
  checkPreviewCost(guitarCost(44100, range?.firstBar || 1, range?.bars || totalBars, Math.floor(barBeats() * 60 * 44100 * 1000 / Math.round(tempo * 1000))));
  const folder = String(node.params.set || '').trim().replace(/^"|"$/g, '');
  if (!folder || folder.startsWith('pack:') || folder.toLowerCase().endsWith('.sfz')) throw new Error('Local guitar preview currently needs a project folder of note-named mono WAV samples.');
  const listing = await fetch(`/api/project/tree?path=${encodeURIComponent(folder)}&depth=0`, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!listing.ok) throw new Error(`Could not list the guitar sample folder (${listing.status}).`);
  const children = (await listing.json()).children || [];
  if (children.some((file) => file.name.toLowerCase() === 'set.json')) throw new Error('Local guitar preview currently needs a sample folder without set.json tuning, loops or envelope settings.');
  const files = children.filter((file) => !file.isDir && file.name.toLowerCase().endsWith('.wav'));
  const sampleMap = guitarSampleNotes(files);
  if (!sampleMap) throw new Error('Local guitar preview needs one plain note-named WAV per note, without velocity layers or round robins.');
  if (files.some((file) => file.sizeBytes > 16 * 1024 * 1024) || files.reduce((sum, file) => sum + file.sizeBytes, 0) > 32 * 1024 * 1024) throw new Error('The guitar sample set is too large for local preview.');
  const samples = await Promise.all([...sampleMap].map(async ([pitch, file]) => {
    const response = await fetch(`/api/project/audio?path=${encodeURIComponent(file.path)}`, { headers: { 'X-Ample-Token': getToken() }, signal });
    if (!response.ok) throw new Error(`Could not read guitar sample “${file.name}” (${response.status}).`);
    const decoded = await context.decodeAudioData(await response.arrayBuffer());
    if (decoded.numberOfChannels !== 1) throw new Error(`Guitar sample “${file.name}” must be mono for local preview.`);
    return { pitch, sourceRate: decoded.sampleRate, channels: [decoded.getChannelData(0).slice()] };
  }));
  const graph = flat(), link = graph.links.find((item) => item.to === node.id && item.type === 'midi' && item.inName === 'notes' && !item.disabled);
  const source = link ? graph.nodes.find((item) => item.id === link.from) : null;
  const notes = await resolveMidiNotes(source);
  if (!notes || notes.length > 20000) throw new Error('Local guitar preview needs at most 20,000 supported MIDI notes.');
  const firstBar = range?.firstBar || 1, bars = range?.bars || totalBars, sampleRate = 44100;
  const samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000));
  // every active bar of the song: a strum before the range rings into it, and a strum in the range rings until the next one, also after the range (#1813, #2018)
  const songBars = Math.max(totalBars, firstBar + bars - 1);
  // node.strums (strumBars): the live chain has no clips on the node, its bars count from the first clip; a key that is tried in the piano roll has none of it
  const activeBars = (node.parts.length ? node.parts.flatMap((part) => Array.from({ length: part.length }, (_, index) => part.at + index))
    : Array.from({ length: songBars }, (_, index) => 1 + index)).filter((bar) => !node.strums?.gaps?.includes(bar));
  const channels = await renderGuitarChannels(samples, notes, node.params, sampleRate, firstBar, bars, samplesPerBar, activeBars, signal, songBars, node.strums);
  return { sampleRate, channels: node.params.channels === 'stereo' ? [channels[0], channels[0].slice()] : channels };
}

export async function previewPitchedSampleSet(node, context, signal, range, totalBars, resolveMidiNotes) {
  const mode = node.tpl, folder = String(node.params.set || '').trim().replace(/^"|"$/g, '');
  if (!folder || folder.startsWith('pack:') || folder.toLowerCase().endsWith('.sfz')) throw new Error(`Local ${mode} preview needs a project folder of note-named mono WAV samples.`);
  const listing = await fetch(`/api/project/tree?path=${encodeURIComponent(folder)}&depth=0`, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!listing.ok) throw new Error(`Could not list the ${mode} sample folder (${listing.status}).`);
  const children = (await listing.json()).children || [];
  if (children.some((file) => ['set.json'].includes(file.name.toLowerCase()) || file.name.toLowerCase().endsWith('.sfz'))) throw new Error(`Local ${mode} preview currently needs a plain WAV sample folder without set.json or SFZ mappings.`);
  const files = children.filter((file) => !file.isDir && file.name.toLowerCase().endsWith('.wav'));
  const sampleMap = pitchedSampleNotes(files);
  if (!sampleMap) throw new Error(`Local ${mode} preview needs one plain note-named WAV per pitch, without layers or round robins.`);
  if (files.some((file) => file.sizeBytes > 16 * 1024 * 1024) || files.reduce((sum, file) => sum + file.sizeBytes, 0) > 32 * 1024 * 1024) throw new Error(`The ${mode} sample set is too large for local preview.`);
  const samples = await Promise.all([...sampleMap].map(async ([pitch, file]) => {
    const response = await fetch(`/api/project/audio?path=${encodeURIComponent(file.path)}`, { headers: { 'X-Ample-Token': getToken() }, signal });
    if (!response.ok) throw new Error(`Could not read ${mode} sample “${file.name}” (${response.status}).`);
    const decoded = await context.decodeAudioData(await response.arrayBuffer());
    if (decoded.numberOfChannels !== 1) throw new Error(`${mode} sample “${file.name}” must be mono for local preview.`);
    return { pitch, sourceRate: decoded.sampleRate, channels: [decoded.getChannelData(0).slice()] };
  }));
  const graph = flat(), link = graph.links.find((item) => item.to === node.id && item.type === 'midi' && item.inName === 'notes' && !item.disabled);
  const source = link ? graph.nodes.find((item) => item.id === link.from) : null, given = await resolveMidiNotes(source);
  const samplesPerBarOf = Math.floor(barBeats() * 60 * 44100 * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000));
  // a piano joins the pieces of a tied note (ample 2); ties restrike (an ample 1 song) strikes each again
  const joined = Boolean(given) && mode === 'piano' && !restrikesTies(node, songVersion(S.doc?.project)), notes = joined ? joinTiedNotes(given, samplesPerBarOf, barBeats()) : given;
  if (!notes || notes.length > 20000) throw new Error(`Local ${mode} preview needs at most 20,000 supported MIDI notes.`);
  const firstBar = range?.firstBar || 1, bars = range?.bars || totalBars, sampleRate = 44100;
  const samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000));
  if (pitchedSampleWorkingSetBytes(bars * samplesPerBar, samples.reduce((sum, sample) => sum + sample.channels[0].length, 0)) > 128 * 1024 * 1024) throw new Error(`The ${mode} sample set exceeds the local preview memory limit.`);
  // the notes before the range stay: one that still sounds in the range is played from where it starts (the worker's pre-roll, #1813)
  const activeBars = node.parts.length ? new Set(node.parts.flatMap((part) => Array.from({ length: part.length }, (_, index) => part.at + index))) : null;
  const activeNotes = activeBars ? notes.filter((note) => activeBars.has(note.bar)) : notes;
  // a curve on the gain of a piano: the notes are played at the default gain and the curve scales the take of the range (GainCurve.cs)
  const gain = gainCurvePlan(mode, node.params, { samplesPerBar, rate: sampleRate, firstBar, length: bars * samplesPerBar });
  const [channel] = gain.apply([await renderPitchedSamples(samples, activeNotes, mode, gain.params.gain, sampleRate, firstBar, bars, samplesPerBar, signal, joined, playedMath(node))]);
  return { sampleRate, channels: node.params.channels === 'stereo' ? [channel, channel.slice()] : [channel] };
}

let currentRun = null;

/** A newer preview ends the one that runs (#2018 review): the older one stops at its next await (its workers end at once) and the newer one starts after it. */
/** from: the second of the song it starts at. */
export async function buildAndPlayClientPreview({ from = 0 } = {}) {
  if (running && currentRun) {
    const older = currentRun;
    cancelClientPreview();
    await older.catch(() => {});
    if (running) return;
  }
  const run = currentRun = runClientPreview(from);
  try { await run; } finally { if (currentRun === run) currentRun = null; }
}

async function runClientPreview(from = 0) {
  if (running || S.build.running || !S.doc || S.peek || S.doc.diagnostics?.some((item) => item.severity === 'error')) return;
  const initialPath = S.path, initialText = S.doc.text, initialRange = S.range ? { ...S.range } : null;
  const captured = captureOf(initialPath, initialText, initialRange);
  const whole = flat(), graph = { ...whole, links: regionLinksAsAudio(whole.nodes, renderLinksAsAudio(whole.nodes, whole.links)) };   // a region or a render link into an effect is read as its audio input (issue 79)
  // an ample 1 song plays its blocks as the build reads them (AmpleVersions.ForBuild; the drum steps are applied where drums are played)
  const version = songVersion(S.doc?.project), upgraded = (node) => {
    // a module block: its file's version; a distortion with a saturation model is left as it is
    const model = node.saturationModel ?? null;
    const params = stepParams(node.tpl, node.params, { sections: Boolean(node.hasSections), version: blockVersion(node, version), model });
    return params === node.params ? node : { ...node, params };
  };
  const nodes = new Map(graph.nodes.map((node) => [node.id, upgraded(node)])), memo = new Map(), audioCache = new Map();
  for (const link of graph.links) if (link.type === 'any') {
    const from = nodes.get(link.from), to = nodes.get(link.to);
    if (from?.tpl === 'group' && to?.ins.some((port) => port[0] === link.inName && port[1] === 'audio') || to?.tpl === 'group' && from?.outs.some((port) => port[0] === link.outName && port[1] === 'audio')) link.type = 'audio';
  }
  const sectionTwins = new Set();   // the blocks that played a twin of a 2.0 block (reported in the toast)
  const serverSources = new Set(), localApproximationSources = new Set(), localEffectApproximations = new Set(), localExactSources = new Set();
  const localMidiTransforms = new Set(), localInstrumentFallbackReasons = new Set(), reusedTakes = new Set(), localFallbackReasons = new Set();
  const midiCache = new Map(), midiResults = new Map(), meterReports = [], totalBars = previewSongBars(graph.nodes);
  const isDisabled = (node) => !!node.disabledBy || node.flags?.includes('disabled');
  const target = [...graph.nodes].reverse().find((node) => node.tpl === 'master' && !isDisabled(node)) || [...graph.nodes].reverse().find((node) => ['mixer', 'bus', 'send'].includes(node.tpl) && !isDisabled(node));
  if (!target) { toast('This song has no enabled master or mix block to preview.'); return; }
  // tail on (MasterTail): the mixers, the buses and the effects after them run on after the last bar and the master is cut where it is quiet; a range has no tail
  const tailMaster = target.tpl === 'master' && !S.range && tailPlays(nodes.get(target.id), version) ? target : null;
  controller = new AbortController(); running = true;
  const needed = new Set([target.id]);   // the blocks this preview needs: everything that leads into the target
  {
    const queue = [target.id];
    while (queue.length) { const id = queue.pop(); for (const link of graph.links) if (link.to === id && !link.disabled && !needed.has(link.from) && nodes.get(link.from) && !isDisabled(nodes.get(link.from))) { needed.add(link.from); queue.push(link.from); } }
    progress = { total: needed.size, done: new Set(), active: [], phase: '' };
  }
  let touchQueued = false;
  const touch = () => { if (touchQueued) return; touchQueued = true; requestAnimationFrame(() => { touchQueued = false; progressListeners.forEach((f) => f()); }); };
  notify();
  let context;
  const active = new Set();
  const soloBus = soloInPlan(graph.nodes.filter((node) => !isDisabled(node)), needed);   // a solo bus that does not lead into the target cannot silence it
  try {
    context = new AudioContext();
    const plan = await planTakes(controller.signal);
    plannedTakes = plan?.takes ?? null;
    const planKey = plan ? JSON.stringify([S.path, initialText, plan.signature]) : null;   // without a plan (a range of bars is chosen) nothing is reused
    if (planKey && lastPreview?.key === planKey) {
      // the status of the builds took a moment: the song or the range may have changed meanwhile, and then the old preview is not what was asked for
      if (changedSince(captured, S.path, S.doc?.text, S.range)) throw new Error(CHANGED_MESSAGE);
      progress.phase = 'starting playback'; touch();
      await playTransient(lastPreview.blob, from, { song: true, peaks: lastPreview.peaks });
      logProject('client preview', 'preview', 'Played the previous preview again: the song and its takes did not change.');
      toast('Played the previous preview again: nothing changed.');
      return;
    }
    /** A block of the graph that plays (not disabled), for noteSourceProblem. */
    const liveNode = (at) => { const found = nodes.get(at); return found && !isDisabled(found) ? found : undefined; };
    // ties: the caller joins tied pieces as the engine does (the synth 2.0 and sampler 2.0 twins); every other caller keeps the built take for a clip with ties
    const resolveMidiNotes = async (node, { ties = false } = {}) => {
      if (!node || isDisabled(node)) return null;
      if (midiResults.has(node.id)) return midiResults.get(node.id);
      if (node.tpl === 'midi-clip') {
        // every instrument asks here for its notes: the volume, expression and pan of the clip are in the built take only (#3152)
        const levels = clipLevelProblem(node.id, node.params);
        if (levels) { localInstrumentFallbackReasons.add(`${node.id}: ${levels}`); midiResults.set(node.id, null); return null; }
        const notes = await fetchClipNotes(node, controller.signal, midiCache);
        if (ties || !hasTiedNotes(notes)) return notes;
        localInstrumentFallbackReasons.add(`${node.id}: its tied notes are joined only by the synth 2.0 and sampler 2.0 previews`);
        return null;
      }
      if (node.tpl === 'midi') {
        // the build reads a MIDI file in bars of 4 quarter notes in every meter: in another meter the notes land elsewhere, so the built takes play (#2018 review 3)
        const meterProblem = midiFileMeterProblem(node.id, barBeats());
        if (meterProblem) { localInstrumentFallbackReasons.add(`${node.id}: ${meterProblem}`); midiResults.set(node.id, null); return null; }
        const notes = await fetchMidiSourceNotes(node, controller.signal, midiCache);
        if (notes) localExactSources.add(node.id);
        else localInstrumentFallbackReasons.add(`${node.id}: its MIDI note data is unavailable or exceeds the local preview limit`);
        midiResults.set(node.id, notes);
        return notes;
      }
      const link = graph.links.find((item) => item.to === node.id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
      const upstream = link ? nodes.get(link.from) : null;
      let notes = await resolveMidiNotes(upstream);
      if (!notes || notes.length > 20000) { midiResults.set(node.id, null); return null; }
      if (node.tpl === 'transpose') {
        notes = transposeMidiEvents({ notes }, node.params).notes;
        localMidiTransforms.add(node.id);
      } else if (node.tpl === 'chord') {
        notes = chordMidiEvents({ notes }, node.params).notes;
        localMidiTransforms.add(node.id);
      } else if (node.tpl === 'quantize') {
        notes = quantizeMidiEvents({ notes }, playedParams(node, {}, songVersion(S.doc?.project)), barBeats()).notes;
        localMidiTransforms.add(node.id);
      } else if (node.tpl === 'midi-humanize') {
        const seed = node.params.enabled === 'off' ? '0' : await effectiveSeed(node.id, controller.signal);
        notes = humanizeMidiEvents({ notes }, playedParams(node, {}, songVersion(S.doc?.project)), seed, barBeats()).notes;
        localMidiTransforms.add(node.id);
      } else if (node.tpl === 'strum') {
        const seed = node.params.enabled === 'off' || node.params.loose !== 'on' ? '0' : await effectiveSeed(node.id, controller.signal);
        notes = strumMidiEvents({ notes }, playedParams(node, {}, songVersion(S.doc?.project)), seed, barBeats()).notes;
        localMidiTransforms.add(node.id);
      } else if (node.tpl === 'arpeggiator') {
        const seed = node.params.enabled === 'off' || node.params.pattern !== 'random' ? '0' : await effectiveSeed(node.id, controller.signal);
        notes = arpeggiateMidiEvents({ notes }, playedParams(node, {}, songVersion(S.doc?.project)), seed, barBeats()).notes;
        localMidiTransforms.add(node.id);
      } else if (node.tpl === 'marbles') {
        const seed = node.params.enabled === 'off' ? '0' : await effectiveSeed(node.id, controller.signal);
        notes = marblesMidiEvents({ notes }, playedParams(node, {}, songVersion(S.doc?.project)), seed, barBeats()).notes;
        localMidiTransforms.add(node.id);
      } else if (node.tpl !== 'midi-clip') { midiResults.set(node.id, null); return null; }
      notes = playedBy(node, notes);   // a gap of its own gives nothing
      midiResults.set(node.id, notes);
      return notes;
    };
    // a block that plays the notes of a bent midi-clip (its bend curve, the ;bend= of notes) is heard bent, like the engine does it
    const bent = new Map();
    const withBend = (id, output, result) => {
      if (!result?.channels?.length || serverSources.has(id)) return result;   // the take of the server is bent already
      const link = flat().links.find((item) => item.to === id && item.type === 'midi' && !item.disabled), first = link && nodes.get(link.from);
      // a transpose, a chord and the other MIDI effects hand the curve of the clip on with their notes, as in the build
      let clip = first;
      for (let depth = 0; clip && clip.tpl !== 'midi-clip' && depth < 64; depth++) {
        const at = clip.id, up = graph.links.find((item) => item.to === at && item.type === 'midi' && item.inName === 'notes' && !item.disabled);
        clip = up && nodes.get(up.from);
      }
      if (!clip || clip.tpl !== 'midi-clip' || !clipBends(clip.params)) return result;
      const key = `${id}:${output || ''}`;
      if (bent.get(key)?.from === result) return bent.get(key).audio;
      // PitchBend.Apply of the build (pitch-bend.mjs, the step the song twins check against the vectors): the take as 16 bits, each sample read at its own bend
      const bends = { ...clip.params, parts: clip.parts }, per = barSamples(result.sampleRate), from = win.firstBar, maths = playedMath(nodes.get(id));
      const beats = playsNotesIn(nodes.get(id), S.doc?.project);
      let audio = result;
      if (clip === first) audio = bendTake(result, bends, per, from, maths, beats);
      else {
        const notes = midiResults.get(first.id);   // the notes behind the effects; none: the block did not play them here
        const curve = notes && bendCurveOfNotes(notes, bends, result.sampleRate, per, from, result.channels[0].length, beats);
        if (curve) audio = bendWithCurve(result, curve, maths);
      }
      bent.set(key, { from: result, audio });
      return audio;
    };
    /** The block's own mode (takes 16 / takes float over the song's): 'none', 'legacy' or 'all'. */
    const modeOfBlock = (node) => blockMode(floatModeOf(S.doc?.project), node?.params?.takes);
    /** Whether Build writes the take of this block as a float take: its type is float in its mode, and a guarded effect of an ample 3 song also needs a float input (TakePrecision.NeedsFloatInput). */
    const guarded = (node) => needsFloatInput(node.tpl, node.ampleVersion ?? songVersion(S.doc?.project), node.params, node.hasSections === true);
    const takeIsFloat = (id, depth = 0) => {
      const node = nodes.get(id);
      if (!node || isDisabled(node) || depth > 64 || !makesFloat(node.tpl, node.hasSections === true, modeOfBlock(node))) return false;
      if (!guarded(node)) return true;
      const link = audioInput(id);
      return link ? takeIsFloat(link.from, depth + 1) : false;
    };
    // the bars the block that is made now works on (ownWindow). A block that begins later counts from its own first bar, as in the build, until a mixer, a bus or the master places it.
    const placed = placedBlocks();
    const windowOf = (id) => {
      const own = ownWindow(placed, id, S.range?.firstBar || 1, S.range?.bars || totalBars), late = own.origin > 1;
      return {
        ...own, songBars: totalBars - own.origin + 1,
        range: S.range ? { firstBar: own.firstBar, bars: own.bars } : null,
        songRange: S.range || late ? { firstBar: own.start, bars: own.bars } : null,   // for a source that counts the bars of the song itself
      };
    };
    let win = windowOf('');
    /** Why a block that begins later plays its built take: what it reads counts in other bars than its own. */
    const readsElsewhere = (node) => (placed.some((b) => b.name === node.id && b.window) ? 'it plays only its own bars of the sound behind a mixer'
      : readsOtherBars(placed, node.id, graph.links) || readsKeyElsewhere(placed, node.id, graph.links) ? 'it begins at another bar than a sound that goes into it'
      // the build lays those sounds on their first frames, which a range that begins later does not have
      : S.range && laysOnFirstFrames(placed, node.id, graph.links) ? 'a sound that goes into it begins at another bar'
      : win.origin > 1 && graph.links.some((l) => l.to === node.id && l.type === 'control' && !l.disabled) || win.origin > 1 && controlledParams(node, graph.nodes, graph.links).length
        ? 'it begins later and follows a control, which counts from the start of the song' : '');
    // the take of a block with clips ends with its last clip; a recording knows its own end (tail-bars)
    const ended = new Map();
    const endsWithClips = (id, output, result) => {
      const node = nodes.get(id), length = takeLength(placed, id, totalBars);
      if (!length || !result?.channels || serverSources.has(id) || KNOWS_ITS_END.has(node.tpl)) return result;
      const key = `${id}:${output || ''}`, ends = Math.max(0, length - win.firstBar + 1) * barSamples(result.sampleRate);
      if (ended.get(key)?.from !== result) ended.set(key, { from: result, audio: placeOwn(result, 0, 0, ends) });
      return ended.get(key).audio;
    };
    const resolve = async (id, output) => {
      const node = nodes.get(id);
      if (!windowOf(id).bars) return null;   // it begins behind the range
      const fresh = !!node && !isDisabled(node) && !memo.has(`${id}:${output || ''}`) && !progress.done.has(id);
      if (fresh) { progress.active.push(id); touch(); }
      // a block sets its own float mode: the caller's is put back when this one is done (also on a memo hit), so its own DSP runs with its own mode
      const caller = win;   // the bars of the block that asks for it are put back as well
      try {
        return await keepFloatMode(async () => {
          win = windowOf(id);
          const taken = endsWithClips(id, output, withBend(id, output, await resolveNode(id, output)));
          globalThis.__previewTap?.(id, output, taken);   // __previewTap: measuring hook (tools/live-capture/preview-blocks.mjs)
          return taken;
        });
      }
      finally { win = caller; if (fresh) { progress.active.splice(progress.active.lastIndexOf(id), 1); progress.done.add(id); touch(); } }
    };
    const rangeFirst = () => win.firstBar, rangeBars = () => win.bars;
    const barSamples = (rate) => Math.floor(barBeats() * 60 * rate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 92) * 1000));
    const audioInput = (id) => graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
    /** The control that comes out of a curve, map or follow block, as the server makes it; null when this port cannot make it (the block then comes from the server). */
    const controlOf = async (id, output, rate, depth = 0) => {
      const block = nodes.get(id);
      if (!block || depth > 8 || isDisabled(block)) return null;
      if (block.tpl === 'curve') return curveControl(block.params, rangeFirst(), rangeBars(), barSamples(rate), rate);
      if (block.tpl === 'map') {
        const up = graph.links.find((l) => l.to === id && l.type === 'control' && (l.inName === 'input' || l.inName === 'in') && !l.disabled);
        const source = up ? await controlOf(up.from, up.outName, rate, depth + 1) : { firstBar: 1, unit: null, values: new Int32Array(Math.floor(rangeBars() * barSamples(rate) * 1000 / rate) + 1) };
        return source && mapControl(block.params, source);
      }
      if (block.tpl === 'follow') {
        const link = audioInput(id), sound = link ? await resolve(link.from, link.outName) : null;
        if (!sound?.channels?.length) return null;
        const l = sound.channels[0], r = sound.channels[1] || l, mono = new Int32Array(l.length);
        for (let i = 0; i < l.length; i++) mono[i] = Math.trunc((Math.round(l[i] * 32768) + Math.round(r[i] * 32768)) / 2);
        const made = followControl(block.params, mono, sound.sampleRate, rangeFirst(), barSamples(sound.sampleRate));
        return made ? made[output === 'gate' ? 'gate' : 'level'] : null;
      }
      return null;
    };
    // curves step 9: the song time a size or decay curve of the reverb is read on
    const roomTiming = () => ({ tempo: Number(S.doc?.project?.tempo) || 120, beatsPerBar: Number(S.doc?.project?.beatsPerBar) || 4, firstBar: win.firstBar });
    /** The mix of the six blended effects with an automation or a control on it; undefined when it cannot be made here. */
    const automatedMix = async (node, id) => {
      const link = audioInput(id), source = link ? await resolve(link.from, link.outName) : null;
      if (!source) return null;
      const rate = source.sampleRate, spb = barSamples(rate), length = source.channels[0].length;
      const percent = mixPercent(node.params.mix, rangeFirst(), spb, rate, length);
      if (!percent) return undefined;
      const wetParams = { ...node.params, mix: '100' }, tempo = Number(S.doc?.project?.tempo) || 120;
      const wet = node.tpl === 'delay' ? await delayAudio(source, wetParams, controller.signal, tempo, win.firstBar)
        : node.tpl === 'chorus' ? await chorusAudio(source, wetParams, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar)
          : node.tpl === 'flanger' ? await flangerAudio(source, wetParams, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar)
            : node.tpl === 'phaser' ? await phaserAudio(source, wetParams, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar)
              : node.tpl === 'bitcrusher' ? await bitcrusherAudio(source, wetParams, controller.signal, tempo, win.firstBar)
                : reverbWorkingSetBytes(length, source.channels.length) <= 128 * 1024 * 1024
                  ? { sampleRate: rate, channels: await processReverbChannels(source.channels, wetParams, rate, controller.signal, roomTiming()) } : null;
      if (!wet) return undefined;
      if (node.tpl === 'reverb') localEffectApproximations.add(node.id);
      return blendMix(source, wet, percent);
    };
    /** The points of a parameter that is an expression over controls (cutoff 600 + 3000 * traffic.level); null when a control it reads cannot be made here. */
    const expressionOf = async (text) => {
      const expression = parseExpression(bareExpression(text));
      if (!expression) return null;
      const controls = [];
      for (const reference of expression.references) {
        // the server reads 0 for what is not a control (a block that is missing or makes no control)
        if (!CONTROL_BLOCKS.has(nodes.get(reference.block)?.tpl)) { controls.push(null); continue; }
        const made = await controlOf(reference.block, reference.output, PREVIEW_RATE);
        if (!made) return null;
        controls.push(made);
      }
      return expressionPoints(expression, controls, rangeFirst(), rangeBars(), barSamples(PREVIEW_RATE), PREVIEW_RATE);
    };
    /** A parameter that a curve, map or follow control is connected to, or that is an expression over controls, becomes points, for the effects that follow points here. */
    const prepared = new Set();
    const prepareSteered = async (id) => {
      if (prepared.has(id)) return;
      prepared.add(id);
      const node = nodes.get(id);
      if (!node || isDisabled(node)) return;
      const names = (FOLLOWS_POINTS[node.tpl] || []);
      if (saysOldReading('width-control', node.params)) return;   // ample 3: a width keeps the first number (WidthControl)
      const wires = graph.links.filter((l) => l.to === id && l.type === 'control' && !l.disabled && names.includes(l.inName));
      const expressions = names.filter((name) => looksLikeExpression(bareExpression(node.params[name])));
      if (!wires.length && !expressions.length) return;
      const params = { ...node.params };
      for (const name of expressions) {
        const points = await expressionOf(node.params[name]);
        if (points) params[name] = points;
      }
      for (const wire of wires) {
        if (expressions.includes(wire.inName)) continue;   // the expression of the parameter wins over a link, as on the server
        const control = await controlOf(wire.from, wire.outName, PREVIEW_RATE);
        const range = AUTOMATABLE[node.tpl]?.[wire.inName] || OTHER_RANGES[node.tpl]?.[wire.inName];
        if (control) params[wire.inName] = connectedPoints(control, range, rangeFirst(), rangeBars(), barSamples(PREVIEW_RATE), PREVIEW_RATE);
      }
      nodes.set(id, { ...node, params, original: node.params });   // original: what the block says, for the build when this block stays with the server
    };
    const serverNode = (node) => (node.original ? { ...node, params: node.original } : node);
    /** The notes an instrument plays (bars of its clip), or null when they are not known here (soundsBeforeRange counts that as sound). */
    const notesOfInstrument = async (id) => {
      const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled);
      return link ? resolveMidiNotes(nodes.get(link.from), { ties: true }) : null;
    };
    /** Whether a sound that reaches this block went through a local instrument that is only approximate here (the build makes those louder or softer than this preview). */
    const reachesApproximation = (start) => {
      const seen = new Set(), todo = [start];
      while (todo.length) {
        const at = todo.pop();
        if (seen.has(at)) continue;
        seen.add(at);
        if (localApproximationSources.has(at)) return true;
        for (const link of graph.links) if (link.to === at && link.type !== 'control' && !link.disabled) todo.push(link.from);
      }
      return false;
    };
    /** The sections of a block as the twins of the 2.0 blocks read them: { sections, specs }, or null when the song text or the template is not at hand. */
    const sectionOptions = (node) => {
      const header = S.doc?.blocks.find((b) => b.name === node.title)?.line, specs = S.tpl?.[node.tpl]?.sections;
      return header === undefined || !specs ? null : { sections: blockSectionsAsRead(String(S.doc.text).split(/\r?\n/), header), specs, block: node.title };
    };
    const resolveNode = async (id, output) => {
      controller.signal.throwIfAborted();
      if (!readsElsewhere(nodes.get(id) ?? { id, params: {} })) await prepareSteered(id);
      const node = nodes.get(id);
      setFloatForBlock(floatModeOf(S.doc?.project), node?.params?.takes);   // ample 3: the cores of this block leave their 16-bit steps out
      // ample 3: a 16-bit input gives a 16-bit take, as v0.3.0
      if (node && guarded(node) && floatAll() && !takeIsFloat(audioInput(id)?.from ?? '')) setFloatAll(false);
      if (!node || isDisabled(node)) return null;
      const key = `${id}:${output || ''}`;
      if (memo.has(key)) return memo.get(key);
      if (active.has(key)) throw new Error(`The client preview found a cycle at “${id}”.`);
      active.add(key);
      try {
      const elsewhere = readsElsewhere(node);
      if (elsewhere) {
        localFallbackReasons.add(`${id}: ${elsewhere}, so it plays its built take`);
        const audio = await buildAudio(serverNode(node), context, controller.signal, audioCache, serverSources, laneRole(output));
        memo.set(key, audio);
        return audio;
      }
      // the effects 2.0 (delay, reverb, width) have their twins when the sections of their template are known, else the built take
      if (node.hasSections && ['delay', 'reverb', 'width', 'compressor', 'chorus', 'peq', 'eq', 'limiter', 'gate', 'distortion', 'bitcrusher'].includes(node.tpl) && !sectionOptions(node)) {
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      // an effect 2.0 with its sections at hand plays its twin, unless one of the rules below takes the built take (it is then in serverSources or reusedTakes)
      if (node.hasSections && ['delay', 'reverb', 'width', 'compressor', 'chorus', 'peq', 'eq', 'limiter', 'gate', 'distortion', 'bitcrusher'].includes(node.tpl)) sectionTwins.add(id);
      // a block whose built sound is up to date on the server is taken from there: the same sound as the build, and nothing before it has to be made here
      if (reusableTake(node, output)) {
        try {
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources, '', reusedTakes);
          memo.set(key, audio);
          return audio;
        } catch (error) {
          controller.signal.throwIfAborted();
          localFallbackReasons.add(`${id}: its built sound could not be read (${error?.message || error}), so it is made here`);
        }
      }
      // a range: an effect carries the tail of the sound before the range into it in the build (its take starts at its own start), while a
      // twin here starts at the range; when sound can come in before the range it plays its built take (#2027 follow-up review). An effect that is not known to be
      // range-safe (RANGE_SAFE) reads or places its whole input, so it plays its built take too
      const rangeReason = S.range ? await rangeTakeReason(S.doc?.blocks || [], id, node.tpl, S.range.firstBar, notesOfInstrument, node.params) : null;
      if (rangeReason) {
        localFallbackReasons.add(rangeReason === 'tail' ? `${id}: the sound before the range rings into it through this ${node.tpl}, so it plays its built take`
          : `${id}: this ${node.tpl} reads its whole sound, not only the range, so it plays its built take`);
        const audio = await buildAudio(serverNode(node), context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      // a parameter that follows a control (a control link to it, or an expression that reads one) changes over time; the effects here do not
      // apply controls yet, so the block would sound as if the control were not there: it comes from the server, which applies it
      const steered = controlledParams(node, graph.nodes, graph.links).filter((name) => !Array.isArray(node.params[name]));
      // an automated mix of the six effects that blend it (Effects.cs mixAutomated): the effect at mix 100, then dry and wet blended per sample as the server
      if (MIX_BLENDED.has(node.tpl) && !node.hasSections && node.params.enabled !== 'off' && !steered.length && (Array.isArray(node.params.mix) || AUTOMATED.test(String(node.params.mix || '')))) {
        const blended = await automatedMix(node, id);
        if (blended !== undefined) { memo.set(key, blended); return blended; }
      }
      if (steered.length) {
        localFallbackReasons.add(`${id}: ${steered.join(', ')} follow${steered.length === 1 ? 's' : ''} a control, which the browser preview does not apply yet`);
        const audio = await buildAudio(serverNode(node), context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'silence') {
        // blank audio over the whole range, as the server's silence block (ExtraSilence.cs) is blank wherever it is placed
        const tempoMilli = Math.round((Number(S.doc?.project?.tempo) || 92) * 1000), samplesPerBar = Math.floor(barBeats() * 60 * PREVIEW_RATE * 1000 / tempoMilli);
        const audio = { sampleRate: PREVIEW_RATE, channels: [new Float32Array(samplesPerBar * (win.bars))] };
        memo.set(`${id}:audio`, audio); memo.set(`${id}:out`, audio);
        return audio;
      }
      if (node.tpl === 'crossfade') {
        const sources = {};
        for (const link of graph.links.filter((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}))) sources[link.inName] = await resolve(link.from, link.outName);
        const sourceRate = sources.a?.sampleRate || sources.b?.sampleRate || PREVIEW_RATE;
        const result = await crossfadeAudio(sources.a, sources.b, node.params, Number(S.doc?.project?.tempo) || 120, win.firstBar, S.range ? totalBars : win.bars, sourceRate, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'join') {
        const inputs = [];
        for (const link of graph.links.filter((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {})).sort((a, b) => a.inp - b.inp)) {
          const audio = await resolve(link.from, link.outName);
          if (audio) inputs.push({ audio, index: Number(/^in(\d+)$/.exec(link.inName)?.[1] || inputs.length + 1) });
        }
        const result = await joinAudio(inputs, node.params, Number(S.doc?.project?.tempo) || 120, S.range ? totalBars : win.bars, inputs[0]?.audio.sampleRate || PREVIEW_RATE, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'splitter') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = splitAudio(source);
        for (const [port, audio] of Object.entries(result)) memo.set(`${id}:${port}`, audio);
        return result[output];
      }
      if (node.tpl === 'pan' || node.tpl === 'width') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = node.tpl === 'pan'
          ? await panAudio(source, node.params, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar)
          : await widthAudio(source, node.params, controller.signal,
          Number(S.doc?.project?.tempo) || 120, win.firstBar, node.hasSections ? sectionOptions(node) ?? {} : {});
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'peq') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        // curves step 5: a curve of a frequency or a gain needs the song time
        const timing = { tempo: Number(S.doc?.project?.tempo) || 120, beatsPerBar: Number(S.doc?.project?.beatsPerBar) || 4, firstBar: win.firstBar };
        const result = await peqAudio(source, node.params, controller.signal, timing, node.hasSections ? { ...sectionOptions(node) } : {});
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'tremolo') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await tremoloAudio(source, node.params, Number(S.doc?.project?.tempo) || 120, win.firstBar, controller.signal);
        memo.set(key, result);
        return result;
      }
      // ring mod (NT8): a steady or wobbling tone is made here; a tone that follows notes, a curve or a control comes from the build
      if (node.tpl === 'ringmod') {
        if (ringmodNeedsServer(node.params)) {
          const audio = await buildAudio(serverNode(node), context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await ringmodAudio(source, node.params, Number(S.doc?.project?.tempo) || 120, win.firstBar, controller.signal);
        memo.set(key, result);
        return result;
      }
      // a gain that follows a curve (auto, lfo, env, fadein, fadeout) or a control is made here as the server makes it. When its sound is a local instrument (piano, guitar) that the preview
      // renders with its approximate synth, +3 to +13 dB louder than the build (OneMoreLight), the block comes from the build: the louder sound would show in the gain.
      if (node.tpl === 'volume') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const shapedText = (value) => Array.isArray(value) || /^\s*(?:auto|lfo|env|fadein|fadeout)\s*\(/i.test(String(value || ''));
        const shaped = shapedText(node.params.gain) || shapedText(node.params.fader);
        if (shaped && reachesApproximation(link.from)) {
          const audio = await buildAudio(serverNode(node), context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
        const result = volumeAudio(source, node.params, Number(S.doc?.project?.tempo) || 120, win.firstBar, modeOfBlock(node) !== 'none');
        memo.set(key, result);
        return result;
      }
      // the loudness of a part of a song is not the loudness of the song: with a range chosen the loudness mode stays with the build
      if (node.tpl === 'normalize' && ((node.params.mode || 'peak') === 'peak' || !S.range)) {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await normalizeAudio(source, node.params, controller.signal);
        memo.set(key, result);
        return result;
      }
      // trim decides from the whole recording where the sound starts and ends: with a range chosen it stays with the build
      if (node.tpl === 'trim' && !S.range) {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = trimAudio(source, node.params, Number(S.doc?.project?.tempo) || 120, rangeFirst()).audio;
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'delay' && (node.hasSections || !/^(?:auto|lfo|env)\s*\(/i.test(String(node.params.mix || '')))) {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        // curves step 9: the time and the feedback may be curves, read on the song time
        const result = await delayAudio(source, node.params, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar,
          node.hasSections ? { ...sectionOptions(node), beatsPerBar: barBeats() } : {});
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'chop') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        try {
          const result = await chopAudio(source, node.params, Number(S.doc?.project?.tempo) || 120, controller.signal);
          memo.set(key, result);
          return result;
        } catch (error) {
          // a pattern or a list of cuts the browser cannot read: the build says why
          controller.signal.throwIfAborted();
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
      }
      if (node.tpl === 'vocoder') {
        // two inputs: the voice (modulator) and the sound that speaks (carrier), both worked out in the browser
        const find = (name) => graph.links.find((item) => item.to === id && item.inName === name && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const voiceLink = find('modulator'), carrierLink = find('carrier');
        const voice = voiceLink ? await resolve(voiceLink.from, voiceLink.outName) : null, sound = carrierLink ? await resolve(carrierLink.from, carrierLink.outName) : null;
        if (!voice || !sound || voice.sampleRate !== sound.sampleRate) { memo.set(key, null); return null; }
        // curves step 7: a curve of the vocoder needs the song time
        const timing = { tempo: Number(S.doc?.project?.tempo) || 120, beatsPerBar: Number(S.doc?.project?.beatsPerBar) || 4, firstBar: win.firstBar };
        const result = await vocodeAudio(voice, sound, node.params, controller.signal, timing);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'talkbox') {
        // two inputs: the sound that speaks (audio) and the voice (modulator), both worked out in the browser
        const find = (name) => graph.links.find((item) => item.to === id && item.inName === name && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const voiceLink = find('modulator'), soundLink = find('audio');
        const voice = voiceLink ? await resolve(voiceLink.from, voiceLink.outName) : null, sound = soundLink ? await resolve(soundLink.from, soundLink.outName) : null;
        if (!voice || !sound || voice.sampleRate !== sound.sampleRate) { memo.set(key, null); return null; }
        const result = await talkboxAudio(voice, sound, node.params, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'mda-loudness') {
        // the engine's equal-loudness contour sample for sample (mda-loudness-core.mjs); in a range it is a tail effect (range-take.mjs)
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await loudnessAudio(source, node.params, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'mda-subsynth') {
        // the engine's sub-octave generator sample for sample (mda-subsynth-core.mjs); in a range it is a tail effect (range-take.mjs)
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await subsynthAudio(source, node.params, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'mda-leslie') {
        // the engine's rotating speaker sample for sample (mda-leslie-core.mjs); in a range it is a tail effect (range-take.mjs)
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await leslieAudio(source, node.params, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'tape') {
        // the engine's ToTape9 and TapeDust sample for sample (tape-core.mjs)
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await tapeAudio(source, node.params, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'galactic') {
        // the engine's reverb sample for sample (galactic-core.mjs); in a range it is a tail effect (range-take.mjs), so sound before the range keeps the built take
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await galacticAudio(source, node.params, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'basskit') {
        // the engine's bass enhancer sample for sample (basskit-core.mjs); the sub-octave follows the whole history, so in a range it is a tail effect (range-take.mjs)
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await basskitAudio(source, node.params, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'orbitkick') {
        // the engine's kick synth sample for sample (orbitkick-core.mjs); a kick still rings from a peak before a range, so in a range it is a tail effect (range-take.mjs)
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await orbitkickAudio(source, node.params, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'deesser') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        // curves step 5: a curve of the frequency needs the song time
        const timing = { tempo: Number(S.doc?.project?.tempo) || 120, beatsPerBar: Number(S.doc?.project?.beatsPerBar) || 4, firstBar: win.firstBar };
        const result = await deesserAudio(source, node.params, controller.signal, timing);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'distortion' && !/^(?:auto|lfo|env)\s*\(/i.test(String(node.params.mix || ''))) {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        // distortion 2.0: a saturation model (saturation { model density3 }) is rendered by the twin of the build's models; model ample is the plain distortion below
        const saturation = node.hasSections ? sectionOptions(node) : null;
        const result = saturation && saturationPatch(node.params, saturation).knobs
          ? await saturationAudio(source, node.params, controller.signal, saturation)
          : await distortionAudio(source, node.params, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar, blockVersion(node, version));
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'duck') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await duckAudio(source, node.params, Number(S.doc?.project?.tempo) || 120, controller.signal, rangeFirst());
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'eq') {
        // a legacy eq or filter (written, or pinned at 1.0) counts in whole 16-bit steps; the twin counts in floats, so it comes from the build (#2625)
        if (roundingOf(node) === 'legacy') {
          const audio = await buildAudio(serverNode(node), context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        // curves step 5: a curve of a band or a corner needs the song time
        const timing = { tempo: Number(S.doc?.project?.tempo) || 120, beatsPerBar: Number(S.doc?.project?.beatsPerBar) || 4, firstBar: win.firstBar };
        const result = await eqAudio(source, node.params, controller.signal, timing, node.hasSections ? { ...sectionOptions(node) } : {});
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'filter') {
        // a legacy eq or filter (written, or pinned at 1.0) counts in whole 16-bit steps; the twin counts in floats, so it comes from the build (#2625)
        if (roundingOf(node) === 'legacy') {
          const audio = await buildAudio(serverNode(node), context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await filterAudio(source, node.params, Number(S.doc?.project?.tempo) || 120, win.firstBar, controller.signal);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'bitcrusher' && !/^(?:auto|lfo|env)\s*\(/i.test(String(node.params.mix || ''))) {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        // bitcrusher 2.0: a lo-fi model (crusher { model bitglitter }) is rendered by the twin of the build's models; model ample is the plain bitcrusher
        const lofi = node.hasSections ? sectionOptions(node) : null;
        const result = lofi && lofiPatch(node.params, lofi).knobs
          ? await lofiAudio(source, node.params, controller.signal, lofi)
          : await bitcrusherAudio(source, node.params, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'chorus' && !/^(?:auto|lfo|env)\s*\(/i.test(String(node.params.mix || ''))) {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await chorusAudio(source, node.params, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar,
          node.hasSections ? { ...sectionOptions(node), beatsPerBar: barBeats() } : {});
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'flanger' && !/^(?:auto|lfo|env)\s*\(/i.test(String(node.params.mix || ''))) {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await flangerAudio(source, node.params, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'phaser' && !/^(?:auto|lfo|env)\s*\(/i.test(String(node.params.mix || ''))) {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = await phaserAudio(source, node.params, controller.signal, Number(S.doc?.project?.tempo) || 120, win.firstBar);
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'meter') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const measured = await meterAudio(source, node.params, controller.signal);
        if (measured.report) meterReports.push(`${node.id}: ${measured.report}`);
        memo.set(key, measured.audio);
        return measured.audio;
      }
      if (node.tpl === 'limiter') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && item.inName !== 'key' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const keyLink = graph.links.find((item) => item.to === id && item.type === 'audio' && item.inName === 'key' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        const keyAudio = keyLink ? await resolve(keyLink.from, keyLink.outName) : null;
        if (!source || (keyLink && !keyAudio)) { memo.set(key, null); return null; }
        const result = await limiterAudio(source, node.params, controller.signal, keyAudio, Number(S.doc?.project?.tempo) || 120, rangeFirst(),
          node.hasSections ? { ...sectionOptions(node), beatsPerBar: barBeats() } : {});
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'compressor') {
        const audioLink = graph.links.find((item) => item.to === id && item.type === 'audio' && item.inName === 'in' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const keyLink = graph.links.find((item) => item.to === id && item.type === 'audio' && item.inName === 'key' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = audioLink ? await resolve(audioLink.from, audioLink.outName) : null;
        const keyAudio = keyLink ? await resolve(keyLink.from, keyLink.outName) : null;
        if (!source || (keyLink && !keyAudio)) { memo.set(key, null); return null; }
        // an automated threshold (auto/lfo/env or a control) is a limit per sample, as the server
        const limits = node.hasSections ? null : thresholdLimits(node.params.threshold, barSamples(source.sampleRate), source.sampleRate, rangeFirst(), source.channels[0].length);
        const result = await compressorAudio(source, node.params, keyAudio, controller.signal, limits, Number(S.doc?.project?.tempo) || 120, rangeFirst(),
          node.hasSections ? { ...sectionOptions(node), beatsPerBar: barBeats() } : {});
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'gate') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && item.inName !== 'key' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const keyLink = graph.links.find((item) => item.to === id && item.type === 'audio' && item.inName === 'key' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        const keyAudio = keyLink ? await resolve(keyLink.from, keyLink.outName) : null;
        if (!source || (keyLink && !keyAudio)) { memo.set(key, null); return null; }
        const result = await gateAudio(source, node.params, controller.signal, keyAudio, Number(S.doc?.project?.tempo) || 120, rangeFirst(),
          node.hasSections ? { ...sectionOptions(node), beatsPerBar: barBeats() } : {});
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'denoise') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        if (node.params.enabled === 'off') { memo.set(key, source); return source; }
        if (denoiseWorkingSetBytes(source.channels) > 128 * 1024 * 1024) {
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
        const result = { sampleRate: source.sampleRate, channels: await processDenoiseChannels(source.channels, source.sampleRate, node.params, playedMath(node), controller.signal) };
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'reverb') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        if (node.params.enabled === 'off') { memo.set(key, source); return source; }
        const reverbBytes = reverbWorkingSetBytes(source.channels[0].length, source.channels.length);
        if ((!node.hasSections && /^(?:auto|lfo|env)\s*\(/i.test(String(node.params.mix || ''))) || reverbBytes > 128 * 1024 * 1024) {
          localFallbackReasons.add(`${id}: ${reverbBytes > 128 * 1024 * 1024 ? `the sound is too long for the local reverb (${Math.round(reverbBytes / 1048576)} MB of 128 MB)` : 'its mix follows a curve, which only the server makes'}`);
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
        try {
          const sections = node.hasSections ? sectionOptions(node) : {};
          const channels = await processReverbChannels(source.channels, node.params, source.sampleRate, controller.signal, roomTiming(), sections);
          const result = { sampleRate: source.sampleRate, channels };
          localEffectApproximations.add(node.id);
          memo.set(key, result);
          return result;
        } catch (error) {
          controller.signal.throwIfAborted();
          localFallbackReasons.add(`${id}: the local reverb failed (${error?.message || error})`);
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
      }
      if (node.tpl === 'granular') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        if (node.params.enabled === 'off') { memo.set(key, source); return source; }
        if (granularWorkingSetBytes(source.channels) > 128 * 1024 * 1024) {
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
        let seed;
        try { seed = await effectiveSeed(node.id, controller.signal); }
        catch {
          controller.signal.throwIfAborted();
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
        const result = { sampleRate: source.sampleRate, channels: await processGranularChannels(source.channels, source.sampleRate, node.params, seed, controller.signal,
          { tempo: Number(S.doc?.project?.tempo) || 120, firstBar: rangeFirst() }) };
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'convolution') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        if (node.params.enabled === 'off') { memo.set(key, source); return source; }
        try {
          const impulse = await fetchConvolutionImpulse(node.id, node.params, context, source.sampleRate, controller.signal);
          if (convolutionWorkingSetBytes(source.channels[0].length, source.channels.length, impulse.length) > 128 * 1024 * 1024) throw new Error('local convolution exceeds the worker memory budget');
          const timing = { tempo: Number(S.doc?.project?.tempo) || 120, firstBar: win.firstBar };   // a curve on mix or level is read from there
          const channels = await processConvolutionChannels(source.channels, impulse, node.params, source.sampleRate, playedMath(node), controller.signal, timing);
          const result = { sampleRate: source.sampleRate, channels };
          memo.set(key, result);
          return result;
        } catch (error) {
          controller.signal.throwIfAborted();
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
      }
      if (node.tpl === 'scratch') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        if (node.params.enabled === 'off') { memo.set(key, source); return source; }
        if (scratchWorkingSetBytes(source.channels[0].length, source.channels.length) > 128 * 1024 * 1024) {
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
        const tempoMilli = Math.round((Number(S.doc?.project?.tempo) || 92) * 1000), samplesPerBar = Math.floor(barBeats() * 60 * source.sampleRate * 1000 / tempoMilli);
        try {
          const channels = await processScratchChannels(source.channels, node.params, source.sampleRate, samplesPerBar, win.firstBar, controller.signal);
          const result = { sampleRate: source.sampleRate, channels };
          memo.set(key, result);
          return result;
        } catch (error) {
          controller.signal.throwIfAborted();
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
      }
      if (node.tpl === 'rewind') {
        const live = (item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {});
        const link = graph.links.find((item) => live(item) && item.inName !== 'fx'), fxLink = graph.links.find((item) => live(item) && item.inName === 'fx');
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const fx = fxLink ? await resolve(fxLink.from, fxLink.outName) : null;
        const tempoMilli = Math.round((Number(S.doc?.project?.tempo) || 92) * 1000), samplesPerBar = Math.floor(barBeats() * 60 * source.sampleRate * 1000 / tempoMilli);
        try {
          const done = rewindAudio(source, node.params, samplesPerBar, fx, controller.signal);
          for (const port of ['out', 'audio']) memo.set(`${id}:${port}`, done.audio);
          memo.set(`${id}:region`, done.region);
          return output === 'region' ? done.region : done.audio;
        } catch (error) {
          controller.signal.throwIfAborted();
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
      }
      if (node.tpl === 'autotune') {
        // the steps of the engine with the key and the fixes (a melody on the Melody input is left to the build)
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        if (node.params.enabled === 'off') { for (const port of ['out', 'audio']) memo.set(`${id}:${port}`, source); return source; }   // switched off: the sound passes untouched, as in the build (it was tuned anyway, +1.2 dB on the vocal of OneMoreLight)
        try {
          // the Melody input is followed as the build does: its notes decide the target; a source the browser cannot read goes to the server render (issue 78)
          const tempo = Number(S.doc?.project?.tempo) || 92, beatsPerBar = barBeats();
          const targetLink = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'target' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
          let melody = [];
          if (targetLink) {
            const notes = await resolveMidiNotes(nodes.get(targetLink.from));
            if (!notes) throw new Error('The melody of this Autotune cannot be read in the browser: the server render is used.');
            const samplesPerBar = Math.floor(beatsPerBar * 60 * source.sampleRate * 1000 / Math.round(tempo * 1000));
            melody = melodyOf(notes, { firstBar: win.firstBar, samplesPerBar, beatsPerBar });
          }

          const result = autotuneAudio(source, { ...node.params, math: playedParams(node, {}, songVersion(S.doc?.project)).math }, { tempo, beatsPerBar, melody, firstBar: win.firstBar });
          for (const port of ['out', 'audio']) memo.set(`${id}:${port}`, result);
          return result;
        } catch (error) {
          controller.signal.throwIfAborted();
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
      }
      if (node.tpl === 'pitch') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        if (node.params.enabled === 'off') { memo.set(key, source); return source; }
        try {
          const method = String(node.params.method || 'wsola').toLowerCase();
          if (pitchWorkingSetBytes(source.channels[0].length, source.channels.length, method) > 128 * 1024 * 1024) throw new Error('local pitch preview exceeds the worker memory budget');
          // the maths of the block as the build plays it (#2707): an ample 2 block reads the legacy word
          const pitchParams = { ...node.params, math: playedParams(node, {}, songVersion(S.doc?.project)).math };
          const timing = { tempo: Number(S.doc?.project?.tempo) || 92, firstBar: win.firstBar };
          const channels = await processPitchChannels(source.channels, source.sampleRate, pitchParams, controller.signal, timing);
          const result = { sampleRate: source.sampleRate, channels };
          memo.set(key, result);
          return result;
        } catch (error) {
          controller.signal.throwIfAborted();
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
      }
      if (node.tpl === 'stretch') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        if (node.params.enabled === 'off') { memo.set(key, source); return source; }
        try {
          if (stretchWorkingSetBytes(source.channels[0].length, source.channels.length) > 128 * 1024 * 1024) throw new Error('local stretch preview exceeds the worker memory budget');
          const timing = { tempo: Number(S.doc?.project?.tempo) || 92, firstBar: win.firstBar };
          const channels = await processStretchChannels(source.channels, source.sampleRate, node.params, controller.signal, timing);
          const result = { sampleRate: source.sampleRate, channels };
          memo.set(key, result);
          return result;
        } catch (error) {
          controller.signal.throwIfAborted();
          const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
          memo.set(key, audio);
          return audio;
        }
      }
      const localBarsOf = (audio) => Math.ceil((audio.channels[0]?.length || 0) / Math.floor(audio.sampleRate * (barBeats() * 60) / (Number(S.doc?.project?.tempo) || 120)));   // BlockTiming.Bars of a block that is not on the timeline: as long as what feeds it
      if (node.tpl === 'reverse' || node.tpl === 'cut' || node.tpl === 'fade' || node.tpl === 'shift') {
        const input = graph.links.find((link) => link.to === id && link.type === 'audio' && !link.disabled && !isDisabled(nodes.get(link.from) || {}));
        const source = input ? await resolve(input.from, input.outName) : null;
        if (!source) { memo.set(key, null); return null; }
        const result = node.tpl === 'reverse' ? node.params.enabled === 'off' ? source : await reverseAudio(source, controller.signal)
          : node.tpl === 'cut' ? await cutAudio(source, node.params, controller.signal)
            : node.tpl === 'fade' ? await fadeAudio(source, node.params, Number(S.doc?.project?.tempo) || 120, win.firstBar, controller.signal)
              : await shiftAudio(source, node.params, Number(S.doc?.project?.tempo) || 120, localBarsOf(source), controller.signal);   // the build cuts the moved sound at the length of the block (its own bars, the bars of the sound that feeds it), not at the end of the song
        memo.set(key, result);
        return result;
      }
      if (node.tpl === 'sequencer') {
        const firstBar = win.firstBar, bars = win.bars;
        const sampleRate = 44100, samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000));
        // the notes before the range that still sound in it are planned too (the longest note of the patterns says how far back); renderSynthNotes starts early enough (#1813)
        const quarters = sequencerBarBeats(node, S.doc?.project), sequence = String(node.params.sequence || '');
        const planFirst = sequencePlanFirst(sequence, firstBar, samplesPerBar, sampleRate, quarters, node.params.swing);
        const plan = sequence.trim() ? sequencePreviewPlan(sequence, node.params.lanes, planFirst, bars + firstBar - planFirst, quarters, clipPlaces(node.parts, node.params),
          node.params.swing, gapBars(node, songVersion(S.doc?.project))) : null;
        if (plan && plan.channels.every(({ channel }) => ['square', 'saw', 'triangle'].includes(channel.settings.wave || (channel.type === 'bass' ? 'saw' : channel.type === 'piano' ? 'triangle' : 'square'))) && sequencerWorkingSetBytes(bars * samplesPerBar, plan.lanes.length) <= 128 * 1024 * 1024) {
          try {
            const result = await renderSequenceChannels(plan, playedParams(node, {}, songVersion(S.doc?.project)), sampleRate, firstBar, bars, samplesPerBar, controller.signal, playedMath(node));
            for (const [port, audio] of Object.entries(result)) memo.set(`${id}:${port}`, audio);
            localApproximationSources.add(node.id);
            return result[output] || null;
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        }
        const lane = laneRole(output);   // only the connected lane is taken from the server take
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources, lane);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'tracker') {
        // every output that the song hears comes from one render in the browser; a module with plugins, or one that costs too much, plays its built take
        const firstBar = win.start, bars = win.bars, rate = 44100;   // it reads its place itself (trackerRange)
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        try {
          const notes = link ? await resolveMidiNotes(nodes.get(link.from), { ties: true }) : null;
          if (link && !notes) throw new Error('its notes cannot be read in the browser');
          if (link && notesAreElsewhere(node, nodes.get(link.from))) throw new Error('its notes stand in other bars of the song than the tracker');
          const heard = graph.links.filter((l) => l.from === id && l.type === 'audio' && !l.disabled).map((l) => laneRole(l.outName) || 'mix'), port = laneRole(output) || 'mix';
          const state = await trackerState(node, node.params, { rate, bars: firstBar - 1 + bars, notes, signal: controller.signal });
          const range = trackerRange(node, state, firstBar, bars, [...new Set([...heard, port])]);
          const made = await renderTrackerBlock(state, range, controller.signal);
          for (const [name, channels] of Object.entries(made.outputs)) {
            const audio = { sampleRate: rate, channels };
            memo.set(`${id}:${name}`, audio);
            if (name === 'mix') for (const other of ['', 'audio']) memo.set(`${id}:${other}`, audio);
          }
          localApproximationSources.add(node.id);
          return memo.get(`${id}:${port}`);
        } catch (error) {
          controller.signal.throwIfAborted();
          localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? 'too long for the browser preview, so the built take is used' : error.message}`);
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources, laneRole(output));
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'group') {
        const link = graph.links.find((item) => item.to === id && item.type === 'audio' && item.inName === 'in' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? await resolve(link.from, link.outName) : null;
        memo.set(key, source);
        return source;
      }
      if (node.tpl === 'delay-llama') {
        // the same voice as the engine, sung in the browser (the bend of the notes is added by the bend step after it)
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? nodes.get(link.from) : null;
        if (source && node.params.enabled !== 'off') {
          try {
            const notes = playedBy(node, await resolveMidiNotes(source));
            if (notes) {
              const firstBar = win.firstBar, bars = win.bars, sampleRate = 44100;
              const samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000));
              checkPreviewCost(llamaCost(node.params, sampleRate, firstBar, bars, samplesPerBar));
              const sung = renderLlamaRange(notes, node.params, sampleRate, firstBar, bars, samplesPerBar, 1, LLAMA_PRE_ROLL_BARS,
                blockVersion(node, songVersion(S.doc?.project)));
              const audio = { sampleRate, channels: [sung.left, sung.right] };
              localApproximationSources.add(node.id);
              memo.set(key, audio);
              return audio;
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'synth') {
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link && !node.hasSections ? nodes.get(link.from) : null;   // a synth with sections is rendered by the twin of the 2.0 engine below
        const synthNotesProblem = link && node.hasSections ? noteSourceProblem(id, graph.links, liveNode, barBeats()) : null;
        if (synthNotesProblem) localInstrumentFallbackReasons.add(`${node.id}: ${synthNotesProblem}`);
        if (link && node.hasSections && S.tpl?.synth?.sections && !synthNotesProblem) {
          try {
            const notes = playedBy(node, await resolveMidiNotes(nodes.get(link.from), { ties: true })), header = S.doc?.blocks.find((b) => b.name === node.title)?.line;
            if (notes && notes.length <= 20000 && header !== undefined) {
              const firstBar = win.firstBar, bars = win.bars, rate = 44100, bpm = Number(S.doc?.project?.tempo) || 120;
              const samplesPerBar = Math.floor(barBeats() * 60 * rate * 1000 / Math.round(bpm * 1000));
              const gainDb = Number.parseFloat(node.params.gain ?? '-6');
              const lines = String(S.doc.text).split(/\r?\n/);
              const load = async (name) => {
                const response = await fetch(`/api/project/audio?path=${encodeURIComponent(name)}`, { headers: { 'X-Ample-Token': getToken() }, signal: controller.signal });
                if (!response.ok || Number(response.headers.get('content-length')) > 64 * 1024 * 1024) throw new Error(`the file ${name} cannot be loaded`);
                return new Uint8Array(await response.arrayBuffer());
              };
              const out = await previewSynth2({
                load, lines, header, block: node.title, specs: S.tpl.synth.sections, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar: barBeats(), bpm,
                gainDb: Number.isFinite(gainDb) ? gainDb : -6, maxPreRollBars: SYNTH2_PRE_ROLL_BARS, signal: controller.signal, costLimit: PREVIEW_COST_LIMIT_S,
                tieFrames: tieFramesOf(node.params),   // ties ample-legacy-v0.1.32: the exact frame (TieJoin.FramesOf)
                origin: blockOrigin(S.doc?.blocks || [], node.id),   // where its take starts: a free phase counts from the song (FreePhase)
              });
              const mono = node.params.channels === 'mono';
              const mixed = Float32Array.from(out.left, (value, index) => (value + out.right[index]) * 0.5);
              const audio = { sampleRate: rate, channels: mono ? [mixed] : [out.left, out.right] };
              localApproximationSources.add(node.id);
              sectionTwins.add(node.id);
              memo.set(key, audio);
              return audio;
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${error.message}`); }
        }
        if (source) {
          try {
            const notes = playedBy(node, await resolveMidiNotes(source));
            if (notes && notes.length <= 20000) {
              const firstBar = win.firstBar, bars = win.bars;
              const sampleRate = 44100, samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000));
              if (synthWorkingSetBytes(bars * samplesPerBar, 2) <= 128 * 1024 * 1024) {
                const channels = await renderSynthChannels(notes, node.params, sampleRate, firstBar, bars, samplesPerBar, controller.signal, barBeats());
                const audio = node.params.channels === 'mono' ? { sampleRate, channels: [Float32Array.from(channels[0], (value, index) => (value + channels[1][index]) * 0.5)] } : { sampleRate, channels };
                localApproximationSources.add(node.id);
                memo.set(key, audio);
                return audio;
              }
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'guitar') {
        try {
          const audio = await previewGuitar({ ...inOwnBars(node), strums: { ...strumBars(node), gaps: [] } }, context, controller.signal, win.range, win.songBars, resolveMidiNotes);
          localApproximationSources.add(node.id);
          memo.set(key, audio);
          return audio;
        } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'bass') {
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? nodes.get(link.from) : null;
        const set = String(node.params.set || 'analog-808'), supported = source && set === 'analog-808' && Number(node.params.humanize || 0) === 0 && String(node.params.pattern || 'bass-A') === 'bass-A';
        if (supported) {
          try {
            const notes = playedBy(node, await resolveMidiNotes(source));
            const firstBar = win.firstBar, bars = win.bars;
            const sampleRate = 44100, samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000));
            if (notes && notes.length <= 20000 && bassWorkingSetBytes(bars * samplesPerBar) <= 128 * 1024 * 1024) {
              const channel = await renderBassChannels(notes, sampleRate, firstBar, bars, samplesPerBar, controller.signal, node.params);
              localApproximationSources.add(node.id);
              const audio = { sampleRate, channels: [channel] };
              memo.set(key, audio);
              return audio;
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        }
        if (source && set !== 'analog-808' && Number(node.params.humanize || 0) === 0 && String(node.params.pattern || 'bass-A') === 'bass-A') {
          try {
            const audio = await previewPitchedSampleSet(inOwnBars(node), context, controller.signal, win.range, win.songBars, resolveMidiNotes);
            localApproximationSources.add(node.id); memo.set(key, audio);
            return audio;
          }
          catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'sampler' && node.hasSections && S.tpl?.sampler?.sections) {   // a sampler 2.0 is rendered by the twin of the 2.0 engine
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const chokeLink = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'choke' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const samplerNotesProblem = noteSourceProblem(id, graph.links, liveNode, barBeats());
        if (samplerNotesProblem) localInstrumentFallbackReasons.add(`${node.id}: ${samplerNotesProblem}`);
        if (!samplerNotesProblem) try {
          const notes = link ? playedBy(node, await resolveMidiNotes(nodes.get(link.from), { ties: true })) : null, header = S.doc?.blocks.find((b) => b.name === node.title)?.line;
          if (notes && notes.length <= 20000 && header !== undefined) {
            const chokeNotes = chokeLink ? chokeNotesOrThrow(await resolveMidiNotes(nodes.get(chokeLink.from), { ties: true }), 'the choke input') : [];
            // the notes of every sampler 2.0 whose cuts names the group of this one (twin of ChokeGroup.Links of the build)
            const songLines = String(S.doc.text).split(/\r?\n/), samplers = [];
            for (const other of nodes.values()) {
              const at = other.tpl === 'sampler' && other.hasSections && !isDisabled(other) ? S.doc.blocks.find((b) => b.name === other.title)?.line : undefined;
              if (at !== undefined) samplers.push({ name: other.title, id: other.id, ...chokeSectionGroups(blockSectionsAsRead(songLines, at)) });
            }
            // a voice of a drum block that cuts the group of this sampler: its hits come from the build (ChokeGroup.Links), so the server plays it
            const own = samplers.find((s) => s.name === node.title)?.chokeGroup;
            const drumCuts = (other) => {
              const line = ['drums', 'drum-voice'].includes(other.tpl) && !isDisabled(other) ? S.doc.blocks.find((b) => b.name === other.title)?.line : undefined;
              return line !== undefined && voiceGroupsCut(voiceChokes(blockSectionsAsRead(songLines, line))).includes(own);
            };
            const drumCutter = own ? [...nodes.values()].find(drumCuts) : null;
            if (drumCutter) throw new Error(`a voice of ${drumCutter.title} cuts the choke group of ${node.title}: built by the server`);
            for (const peer of chokeGroupPeers(node.title, samplers)) {
              const peerId = samplers.find((s) => s.name === peer).id;
              const peerLinks = graph.links.filter((l) => l.to === peerId && l.type === 'midi' && l.inName === 'notes' && !l.disabled && !isDisabled(nodes.get(l.from) || {}));
              for (const l of peerLinks) chokeNotes.push(...chokeNotesOrThrow(
                playedBy(nodes.get(peerId), await resolveMidiNotes(nodes.get(l.from), { ties: true })), `the choke group peer ${peer}`));
            }
            const firstBar = win.firstBar, bars = win.bars, rate = 44100, bpm = Number(S.doc?.project?.tempo) || 120;
            const samplesPerBar = Math.floor(barBeats() * 60 * rate * 1000 / Math.round(bpm * 1000));
            const load = async (name) => {
              const response = await fetch(`/api/project/audio?path=${encodeURIComponent(name)}`, { headers: { 'X-Ample-Token': getToken() }, signal: controller.signal });
              if (!response.ok || Number(response.headers.get('content-length')) > 32 * 1024 * 1024) throw Object.assign(new Error(`the file ${name} cannot be loaded`), { status: response.status });
              return new Uint8Array(await response.arrayBuffer());
            };
            const out = await previewSampler2({
              load, lines: String(S.doc.text).split(/\r?\n/), header, block: node.title, specs: S.tpl.sampler.sections, notes, chokeNotes, rate, firstBar, bars, samplesPerBar,
              beatsPerBar: barBeats(), maxPreRollBars: SAMPLER2_PRE_ROLL_BARS, costLimit: PREVIEW_COST_LIMIT_S, origin: blockOrigin(S.doc?.blocks || [], node.id),
            });
            const audio = node.params.channels === 'mono' ? { sampleRate: rate, channels: [Float32Array.from(out.left, (value, index) => (value + out.right[index]) * 0.5)] }
              : { sampleRate: rate, channels: [out.left, out.right] };
            localApproximationSources.add(node.id);
            sectionTwins.add(node.id);
            memo.set(key, audio);
            return audio;
          }
        } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${error.message}`); }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'sampler' && !node.hasSections) {   // a sampler 2.0 is the built take: no browser twin yet
        const firstBar = win.firstBar, bars = win.bars, sampleRate = 44100;
        if (node.params.enabled === 'off') {
          const audio = { sampleRate, channels: [new Float32Array(bars * Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000)))] };
          memo.set(key, audio);
          return audio;
        }
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? nodes.get(link.from) : null;
        if (source) {
          try {
            const notes = playedBy(node, await resolveMidiNotes(source)), file = String(node.params.file || '').trim();
            if (notes && notes.length <= 20000 && file) {
              const response = await fetch(`/api/project/audio?path=${encodeURIComponent(file)}`, { headers: { 'X-Ample-Token': getToken() }, signal: controller.signal });
              if (response.ok && Number(response.headers.get('content-length')) <= 32 * 1024 * 1024) {
                const bytes = await response.arrayBuffer();
                if (bytes.byteLength <= 32 * 1024 * 1024) {
                  const decoded = await context.decodeAudioData(bytes);
                  const samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000));
                  if (samplerWorkingSetBytes(bars * samplesPerBar, decoded.numberOfChannels, decoded.length, decoded.numberOfChannels) <= 128 * 1024 * 1024) {
                    const sampleChannels = Array.from({ length: decoded.numberOfChannels }, (_, channel) => decoded.getChannelData(channel).slice());
                    const channels = await renderSamplerChannels(sampleChannels, decoded.sampleRate, notes, node.params, sampleRate, firstBar, bars, samplesPerBar, controller.signal);
                    const audio = node.params.channels === 'mono' && channels.length > 1 ? { sampleRate, channels: [Float32Array.from(channels[0], (value, index) => (value + channels[1][index]) * 0.5)] }
                      : node.params.channels === 'stereo' && channels.length === 1 ? { sampleRate, channels: [channels[0], channels[0].slice()] } : { sampleRate, channels };
                    localApproximationSources.add(node.id);
                    memo.set(key, audio);
                    return audio;
                  }
                }
              }
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'mda-dx10') {
        // the twin of MdaDX10Renderer from bar 1 to the end of the range (clientside-mda-dx10.mjs, the float bits of the build); a control keeps the built take
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const steered = controlledParams(node, graph.nodes, graph.links);
        const problem = (steered.length ? `${steered.join(', ')} follow${steered.length === 1 ? 's' : ''} a control, which the browser preview does not apply yet` : null)
          ?? (link ? noteSourceProblem(id, graph.links, liveNode, barBeats()) : null);
        if (problem) localInstrumentFallbackReasons.add(`${node.id}: ${problem}`);
        else if (link) {
          try {
            const notes = playedBy(node, await resolveMidiNotes(nodes.get(link.from), { ties: true }));
            if (notes && notes.length <= 20000) {
              const firstBar = win.firstBar, bars = win.bars, rate = 44100, bpm = Number(S.doc?.project?.tempo) || 120;
              const samplesPerBar = Math.floor(barBeats() * 60 * rate * 1000 / Math.round(bpm * 1000));
              const job = { params: node.params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar: barBeats(), songBars: win.songBars, tieFrames: tieFramesOf(node.params) };
              checkPreviewCost(dx10Cost(job));
              const audio = await dx10Audio({ ...job, float: floatAll() }, controller.signal);
              localExactSources.add(node.id);
              memo.set(key, audio);
              return audio;
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'opl') {
        // the twin of OplRenderer from bar 1 to the end of the range (tracker-host/opl-block.mjs, the float bits of the build); a control keeps the built take
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled
          && !isDisabled(nodes.get(item.from) || {}));
        const steered = controlledParams(node, graph.nodes, graph.links);
        const problem = (steered.length ? `${steered.join(', ')} follow${steered.length === 1 ? 's' : ''} a control, which the browser preview does not apply yet` : null)
          ?? (link ? noteSourceProblem(id, graph.links, liveNode, barBeats()) : null);
        if (problem) localInstrumentFallbackReasons.add(`${node.id}: ${problem}`);
        else if (link) {
          try {
            const notes = playedBy(node, await resolveMidiNotes(nodes.get(link.from), { ties: true }));
            if (notes && notes.length <= 20000) {
              const firstBar = win.firstBar, bars = win.bars, rate = 44100, bpm = Number(S.doc?.project?.tempo) || 120;
              const samplesPerBar = Math.floor(barBeats() * 60 * rate * 1000 / Math.round(bpm * 1000));
              const sound = await readOplBlock(node, node.params, controller.signal);
              const job = {
                params: node.params, sound, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar: barBeats(), songBars: win.songBars, tieFrames: tieFramesOf(node.params),
              };
              checkPreviewCost(oplCost(job));
              const audio = await oplAudio(job, controller.signal);
              localExactSources.add(node.id);
              memo.set(key, audio);
              return audio;
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'mda-epiano') {
        // the twin of MdaEPianoRenderer from bar 1 to the end of the range (clientside-mda-epiano.mjs, the float bits of the build); a control keeps the built take
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const steered = controlledParams(node, graph.nodes, graph.links);
        const problem = (steered.length ? `${steered.join(', ')} follow${steered.length === 1 ? 's' : ''} a control, which the browser preview does not apply yet` : null)
          ?? (link ? noteSourceProblem(id, graph.links, liveNode, barBeats()) : null);
        if (problem) localInstrumentFallbackReasons.add(`${node.id}: ${problem}`);
        else if (link) {
          try {
            const notes = playedBy(node, await resolveMidiNotes(nodes.get(link.from), { ties: true }));
            if (notes && notes.length <= 20000) {
              const firstBar = win.firstBar, bars = win.bars, rate = 44100, bpm = Number(S.doc?.project?.tempo) || 120;
              const samplesPerBar = Math.floor(barBeats() * 60 * rate * 1000 / Math.round(bpm * 1000));
              const job = { params: node.params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar: barBeats(), songBars: win.songBars, tieFrames: tieFramesOf(node.params) };
              checkPreviewCost(ePianoCost(job));
              const waves = await loadEPianoWaves(getToken(), fetch, controller.signal);
              const audio = await ePianoAudio({ ...job, float: floatAll() }, waves, controller.signal);
              localExactSources.add(node.id);
              memo.set(key, audio);
              return audio;
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'macro' || node.tpl === 'modal') {
        // the twin of MacroRenderer / ModalRenderer from bar 1 to the end of the range (clientside-macro.mjs, clientside-modal.mjs); audio inputs, user data,
        // controls and an estimate over the limit keep the built take
        const modal = node.tpl === 'modal';
        const links = graph.links.filter((item) => item.to === id && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const link = links.find((item) => item.type === 'midi' && item.inName === 'notes');
        const steered = controlledParams(node, graph.nodes, graph.links);
        const problem = (modal ? modalPreviewProblem : macroPreviewProblem)(node.params, links.map((item) => item.inName))
          ?? (steered.length ? `${steered.join(', ')} follow${steered.length === 1 ? 's' : ''} a control, which the browser preview does not apply yet` : null)
          ?? (link ? noteSourceProblem(id, graph.links, liveNode, barBeats()) : null);
        if (problem) localInstrumentFallbackReasons.add(`${node.id}: ${problem}`);
        else if (link) {
          try {
            const notes = playedBy(node, await resolveMidiNotes(nodes.get(link.from), { ties: true }));
            if (notes && notes.length <= 20000) {
              const firstBar = win.firstBar, bars = win.bars, rate = 44100, bpm = Number(S.doc?.project?.tempo) || 120;
              const samplesPerBar = Math.floor(barBeats() * 60 * rate * 1000 / Math.round(bpm * 1000));
              const job = { params: node.params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar: barBeats(), songBars: win.songBars, tieFrames: tieFramesOf(node.params) };
              checkPreviewCost(modal ? modalCost(job) : macroCost(job));
              const data = await (modal ? loadModalSamples : loadMacroTables)(getToken(), fetch, controller.signal);
              const seed = await effectiveSeed(node.id, controller.signal);
              const audio = await (modal ? modalAudio : macroAudio)({ ...job, seed, float: floatAll() }, data, controller.signal);
              localExactSources.add(node.id);
              memo.set(key, audio);
              return audio;
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'piano') {
        const link = graph.links.find((item) => item.to === id && item.type === 'midi' && item.inName === 'notes' && !item.disabled && !isDisabled(nodes.get(item.from) || {}));
        const source = link ? nodes.get(link.from) : null;
        const supported = source && String(node.params.set || 'felt-piano') === 'felt-piano' && Number(node.params.humanize || 0) === 0;
        if (supported) {
          try {
            const given = playedBy(node, await resolveMidiNotes(source)), firstBar = win.firstBar, bars = win.bars;
            const sampleRate = 44100, samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000));
            const notes = given && !restrikesTies(node, songVersion(S.doc?.project)) ? joinTiedNotes(given, samplesPerBar, barBeats()) : given;   // ample 2 joins tied pieces
            if (notes && notes.length <= 20000 && pianoWorkingSetBytes(bars * samplesPerBar) <= 128 * 1024 * 1024) {
              const channel = await renderPianoChannels(notes, sampleRate, firstBar, bars, samplesPerBar, controller.signal, node.params, playedMath(node));
              localApproximationSources.add(node.id);
              const audio = { sampleRate, channels: [channel] };
              memo.set(key, audio);
              return audio;
            }
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        }
        if (source && String(node.params.set || 'felt-piano') !== 'felt-piano' && Number(node.params.humanize || 0) === 0) {
          try {
            const audio = await previewPitchedSampleSet(inOwnBars(node), context, controller.signal, win.range, win.songBars, resolveMidiNotes);
            localApproximationSources.add(node.id); memo.set(key, audio);
            return audio;
          }
          catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'drums') {
        const version = blockVersion(node, songVersion(S.doc?.project));
        const params = { ...playParams(node.params, version), tempo: S.doc?.project?.tempo || 120 }, firstBar = win.start, bars = win.bars;
        const onlyVoices = onlyVoiceSections(node.title);
        const supported = onlyVoices && builtinDrumSongSupported(params);   // other sections are built by the server
        const activeBars = (node.parts?.length ? node.parts.flatMap((part) => Array.from({ length: part.length }, (_, index) => part.at + index)) : Array.from({ length: bars }, (_, index) => firstBar + index)).filter((bar) => bar >= firstBar && bar < firstBar + bars);
        const sampleRate = 44100, frames = bars * Math.floor((barBeats() * 60 * sampleRate * 1000) / Math.round(Number(params.tempo) * 1000));
        if (supported && drumWorkingSetBytes(frames) <= 128 * 1024 * 1024) {
          try {
            const seed = await effectiveSeed(node.id, controller.signal);
            const song = drumSong(node.title, sampleRate, (block) => effectiveSeed(block, controller.signal));
            const resolved = await resolveDrums(params, sampleRate, controller.signal, song);
            if (resolved.silent || !builtinDrumSongSupported(resolved.params)) throw new Error(resolved.silent || 'the server builds this drums block');   // the server gives silence and the warning
            const channels = await renderBuiltinDrumChannels(resolved.params, seed, sampleRate, firstBar, bars, activeBars, controller.signal, resolved.folders,
              { ...resolved.context, placement: placementOf(node.parts, node.params) });
            const audio = { sampleRate, channels };
            localExactSources.add(node.id);
            memo.set(key, audio);
            return audio;
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${/working-set limit/.test(error.message) ? "too long for the browser preview, so the built take is used" : error.message}`); }
        }
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      if (node.tpl === 'region-merge') {   // the body of a loop and its processed seam, added and cut at full scale like the build does (issue 79)
        const parts = [];
        for (const link of graph.links.filter((item) => item.to === id && (item.type === 'audio' || item.type === 'region') && !item.disabled && !isDisabled(nodes.get(item.from) || {}))) {
          const part = await resolve(link.from, link.outName);
          if (part) parts.push(part);
        }

        const merged = parts.length ? sumSaturated(parts) : null;
        for (const port of ['audio', 'out']) memo.set(`${id}:${port}`, merged);
        return merged;
      }
      const local = ['mixer', 'bus', 'send', 'master'].includes(node.tpl);
      if (node.tpl === 'import-audio') {
        try {
          const audio = await importAudio(node, context, controller.signal, audioCache, win.songRange, totalBars, output === 'body' ? 'body' : output === 'loop-region' ? 'region' : 'audio');
          memo.set(key, audio);
          return audio;
        } catch (error) {
          controller.signal.throwIfAborted();
        }
      }
      if (node.tpl === 'click') {
        // a source with no input and no file: the same integer bursts as the server (ExtraClick.cs), computed here
        const tempoMilli = Math.round((Number(S.doc?.project?.tempo) || 92) * 1000), samplesPerBar = Math.floor(barBeats() * 60 * PREVIEW_RATE * 1000 / tempoMilli);
        const audio = clickAudio(node.params, node.parts, samplesPerBar, PREVIEW_RATE, win.start, win.bars);
        memo.set(`${id}:audio`, audio); memo.set(`${id}:out`, audio);
        return audio;
      }
      if (node.tpl === 'ambience') {
        try {
          const audio = await previewAmbience(node, context, controller.signal, win.songRange, totalBars);
          localEffectApproximations.add(node.id);
          memo.set(`${id}:audio`, audio); memo.set(`${id}:out`, audio);
          return audio;
        } catch (error) { controller.signal.throwIfAborted(); }
      }
      if (!local) {
        const audio = await buildAudio(node, context, controller.signal, audioCache, serverSources);
        memo.set(key, audio);
        return audio;
      }
      const links = graph.links.filter((link) => link.to === id && link.type === 'audio' && !link.disabled && !isDisabled(nodes.get(link.from) || {})).sort((a, b) => a.inp - b.inp);
      const inputs = [];
      for (const link of links) {
        // a mixer, a bus and the master hear a block that is not on the time of the song from the bar where it begins; one behind the range is silent. So does a send without
        // clips (placesSounds), counted from the bar where the send itself begins
        const own = node.tpl === 'send' && !placed.find((b) => b.name === id)?.placesSounds ? null : windowOf(link.from), source = nodes.get(link.from);
        const made = own?.bars === 0 && source && !isDisabled(source) ? { sampleRate: PREVIEW_RATE, channels: [new Float32Array(win.bars * barSamples(PREVIEW_RATE))] }
          : await resolve(link.from, link.outName);
        const audio = own ? placeOwn(made, own.bars ? own.start - win.start : 0, barSamples(made?.sampleRate || PREVIEW_RATE)) : made;
        if (audio) inputs.push({ audio, index: Number(/^in(\d+)$/.exec(link.inName)?.[1] || inputs.length + 1) - 1 });
      }
      if (!inputs.length && node.tpl !== 'master') { memo.set(key, null); return null; }
      if (inputs.length > 1) await sameRate(inputs);
      let result;
      if (node.tpl === 'send') {
        const pair = await sendAudioBuffers(inputs,
          { ...node.params, timing: {
          samplesPerBar: Math.floor(barBeats() * 60 * (inputs[0]?.audio.sampleRate || PREVIEW_RATE) * 1000 / Math.round((Number(S.doc?.project?.tempo)
          || 120) * 1000)), firstBar: win.firstBar }, floatTakes: makesFloat('send', false, modeOfBlock(node)) }, controller.signal);
        result = { through: pair.through, send: pair.send };
      } else if (node.tpl === 'mixer' || node.tpl === 'bus') {
        const muted = node.tpl === 'bus' && (node.params.mute === 'on' || soloBus && node.params.solo !== 'on');
        const mixRate = inputs[0]?.audio.sampleRate || PREVIEW_RATE, tempoMilli = Math.round((Number(S.doc?.project?.tempo) || 120) * 1000);
        const timing = { samplesPerBar: Math.floor(barBeats() * 60 * mixRate * 1000 / tempoMilli), firstBar: win.firstBar };   // a curve on the bus gain
        const frames = tailMaster ? (totalBars + tailBars(mixRate, timing.samplesPerBar)) * timing.samplesPerBar : 0;   // the song and the tail bars
        result = { mix: await mixAudioBuffers(inputs, { ...node.params, mute: muted, busGain: node.tpl === 'bus' ? node.params.gain : '0', timing, frames,
          floatTakes: modeOfBlock(node) !== 'none' }, controller.signal) };   // takes float: the float mix of the build
      } else {
        const source = inputs.find((item) => item.index === 0)?.audio;
        if (!source) throw new Error(`Master “${id}” has no enabled mix input.`);
        const tempo = Number(S.doc?.project?.tempo) || 120;
        // floats in (a mixer of an ample 2 song with takes float): the float limiter and one dithered rounding, keyed by the frame of the song (the first bar of the range);
        // from ample 3 on the master keeps the floats; a 16-bit take goes through the limiter of 16 bits, as in the build
        const params = { ...(S.range ? { ...node.params, slice_from: '', slice_to: '' } : node.params), floatTakes: modeOfBlock(node) === 'all' || takeIsFloat(audioInput(id)?.from ?? ''),
          firstBar: win.firstBar, tailEnd: tailMaster?.id === id ? totalBars * barFrames(source.sampleRate, tempo) : undefined };
        result = { master: await masterAudioBuffer(source, params, tempo, controller.signal) };
      }
      for (const [port, audio] of Object.entries(result)) memo.set(`${id}:${port}`, audio);
      return result[output] || result.mix || result.master || result.through || null;
      } finally {
        active.delete(key);
      }
    };
    // the preview on the clock of the song, or null when a block behind the target needs the take of the build
    const clockPreview = async () => {
      if (S.range || !['master', 'mixer'].includes(target.tpl)) return null;
      const mode = floatModeOf(S.doc?.project);
      if (mode === 'legacy' || [...nodes.values()].some((node) => blockMode(mode, node.params?.takes) !== mode)) return null;   // one precision for the whole preview
      setFloatAll(mode === 'all');
      const played = new Map([...nodes].map(([key, node]) => [key,
        node.tpl === 'synth' ? { ...node, params: { ...node.params, ties: playedParams(node, {}, songVersion(S.doc?.project)).ties } } : node]));
      // a tracker without a placement is as long as its module, and the song at least as long as that
      for (const [key, node] of played) {
        if (node.tpl !== 'tracker' || node.parts?.length || isDisabled(node)) continue;
        const fed = graph.links.some((l) => l.to === key && l.type === 'midi' && l.inName === 'notes' && !l.disabled);
        try {
          const { block, loaded, clock } = await trackerState(node, node.params, { rate: 44100, bars: 1, signal: controller.signal }), { bars, end, play = 'auto' } = block.params;
          // a loop, or a tracker that only plays the notes it gets, has the length of what feeds it
          if (!/^\d+$/.test(bars ?? '') && (end === 'loop' || play === 'notes' || (play === 'auto' && fed))) return null;
          played.set(key, { ...node, parts: [{ at: 1, length: barsOf(block, loaded, clock) }] });
        } catch (error) { controller.signal.throwIfAborted(); return null; }
      }
      const notesOf = async (clip) => {
        if (isNotePipeline(String(clip.params.notes || '').trim())) return null;   // a pipeline counts bars of one length: the build's take
        const notes = await fetchClipNotes(clip, controller.signal, midiCache);
        return notes && !hasTiedNotes(notes) ? notes : null;
      };
      if ([...nodes.values()].some((node) => node.tpl === 'mda-epiano')) {
        try { setEPianoWaves(await loadEPianoWaves(getToken(), fetch, controller.signal)); } catch (error) { controller.signal.throwIfAborted(); return null; }
      }
      if ([...nodes.values()].some((node) => node.tpl === 'macro')) {
        try { setMacroTables(await loadMacroTables(getToken(), fetch, controller.signal)); } catch (error) { controller.signal.throwIfAborted(); return null; }
      }
      if ([...nodes.values()].some((node) => node.tpl === 'modal')) {
        try { setModalSamples(await loadModalSamples(getToken(), fetch, controller.signal)); } catch (error) { controller.signal.throwIfAborted(); return null; }
      }
      return previewOnClock({ target, nodes: played, links: graph.links, notesOf, seedOf: (node) => effectiveSeed(node.id, controller.signal),
        soundOf: async (node) => { try { return await readOplBlock(node, node.params, controller.signal); } catch (error) { controller.signal.throwIfAborted(); return null; } },
        samplerOf: async (node) => { try { return await samplerForClock(node, controller.signal); } catch (error) { controller.signal.throwIfAborted(); return null; } },
        versionOf: (node) => blockVersion(node, songVersion(S.doc?.project)),
        fileOf: async (node) => { try { return await projectFileOnClock(node, controller.signal, 44100); } catch (error) { controller.signal.throwIfAborted(); return null; } },
        trackerOf: async (node, { bars, ports, notes }) => {
          try {
            const state = await trackerState(node, node.params, { rate: 44100, bars, notes, signal: controller.signal });
            return (await renderTrackerBlock(state, { lead: 0, from: 0, frames: state.clock.song.frames(1, bars), outputs: ports }, controller.signal)).outputs;
          } catch (error) { controller.signal.throwIfAborted(); localInstrumentFallbackReasons.add(`${node.id}: ${error.message}`); return null; }
        },
        clock: SongClock.of(S.doc.project, 44100), rate: 44100, songBars: previewSongBars([...played.values()]), tail: Boolean(tailMaster), signal: controller.signal });
    };
    const outputName = target.tpl === 'master' ? 'master' : target.tpl === 'send' ? 'through' : 'mix';
    // a song with later tempos or meters: the twins here count bars of one length. A master or mixer with the plain synth and the bass behind it is made on the clock of the song
    // (clock-preview.mjs: sample for sample the build); anything else is the sound of the build, which follows the clock of the song
    let result;
    if (songChanges()) {
      result = await keepFloatMode(clockPreview);
      if (result) localExactSources.add(target.id);
      else {
        localFallbackReasons.add(`${target.id}: ${MAP_REASON}`);
        result = await buildAudio(nodes.get(target.id), context, controller.signal, audioCache, serverSources);
      }
    } else result = await resolve(target.id, outputName);
    progress.phase = 'mixing down'; touch();
    if (!result?.channels?.[0]?.length) throw new Error('The client preview produced no audio. Check the enabled inputs.');
    controller.signal.throwIfAborted();
    if (changedSince(captured, S.path, S.doc?.text, S.range)) throw new Error(CHANGED_MESSAGE);
    progress.phase = 'starting playback'; touch();
    lastMix = result;
    const wav = encodeWav(result);
    // the loudness of every block that was made, so the meters of the mixer move while a song plays that was never built
    const peaks = new Map();
    for (const [key, audio] of memo) { const id = key.slice(0, key.lastIndexOf(':')); if (audio?.channels && !peaks.has(id)) peaks.set(id, soundPeaks(audio)); }
    if (planKey) lastPreview = { key: planKey, blob: wav, peaks };
    await playTransient(wav, from, { song: true, peaks });
    const sources = [...serverSources];
    const base = sources.length ? `Client mix preview is playing; unsupported audio came from server blocks: ${sources.join(', ')}.` : 'Client mix preview is playing; the audio graph was processed locally.';
    const twins = [...sectionTwins].filter((id) => !serverSources.has(id) && !reusedTakes.has(id));
    const twinLine = twins.length ? ` 2.0 twins: ${twins.join(', ')}.` : '';
    const approximation = localApproximationSources.size ? ` Local instrument approximation: ${[...localApproximationSources].join(', ')}.` : '';
    const effectApproximation = localEffectApproximations.size ? ` Local effect approximation: ${[...localEffectApproximations].join(', ')}.` : '';
    const exactInstruments = localExactSources.size ? ` Local exact instruments: ${[...localExactSources].join(', ')}.` : '';
    const midiTransforms = localMidiTransforms.size ? ` Local MIDI transforms: ${[...localMidiTransforms].join(', ')}.` : '';
    const reused = reusedTakes.size ? ` Taken from the build, not made here: ${[...reusedTakes].join(', ')}.` : '';
    const fallbackWhy = localFallbackReasons.size ? ` Why a block came from the server: ${[...localFallbackReasons].join('; ')}.` : '';
    const instrumentFallback = localInstrumentFallbackReasons.size ? ` Local instrument fallback: ${[...localInstrumentFallbackReasons].join('; ')}.` : '';
    const lines = [base, reused, fallbackWhy, twinLine, approximation, effectApproximation, exactInstruments, midiTransforms, instrumentFallback,
      ...meterReports.map((report) => `Meter ${report}`)].map((line) => line.trim()).filter(Boolean);
    for (const line of lines) logProject('client preview', 'preview', line);   // the toast is gone in a few seconds: the Log tab keeps it
    toast(lines.join(' '));
  } catch (error) {
    if (error.name !== 'AbortError') { logProject('client preview', 'failed', error.message || String(error)); toast(error.message || String(error)); } else logProject('client preview', 'cancelled', 'The preview was cancelled.');
  } finally {
    await context?.close().catch(() => {});
    controller = null; running = false; progress = null; plannedTakes = null; notify();
  }
}
