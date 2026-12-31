// The Fuse chain of the song: the built sounds that lead to a chosen block loop in the browser through persistent Web Audio nodes for every effect and mixer in between,
// so several blocks in a row can be tuned while they play and bypassed one by one (a dry/wet crossfade: the nodes stay in the graph). The plan (which blocks, in what order)
// is web/lib/live-chain-model.mjs; the song text stays the truth: a knob preview is local, the written value arrives through the store and clears the preview.
// Advisory like every live preview: nothing is built or written here. @ample:live-chain
import { lfoNode, liveEffectGraph, decodedInput, fetchTakeAudio, prepareWorklets, decodePreviewBlob, decodeImpulseBlob } from './studio/preview/audio.js';
import { api } from './api.js';
import { bumpRevision, runRenderJob, createCompareGate } from '../lib/chain-render-jobs.mjs';
import { failedAlready } from '../lib/chain-start-guard.mjs';
import { liveAudioContext } from './live-play.js';
import { playbackOutput } from './playback-volume.js';
import { flat, S, subscribe, subscribeSelection } from './store.js';
import { placedBlocks } from './placed-blocks.js';
import { blockSectionsAsRead } from '../lib/synth-editing.mjs';
import { readReverb } from '../lib/effect-sections.mjs';
import { setExternalPlayer, stop as stopPlayer } from './player.js';
import { clearToast, toast } from './ui.js';
import { onlyVoiceSections } from './drum-song.js';
import { chainNodes, planChain, windowGate, CHAIN_EFFECTS, SUM_TYPES, baseId, soloInPlan, upstreamOf, changedSources } from '../lib/live-chain-model.mjs';
import { mixerGraph, regionMergeGraph, sendGraph } from '../lib/live-mixer.mjs';
import { getToken } from './api.js';
import { padChannels } from '../lib/live-pad.mjs';
import { matchGain, voiceOf } from '../lib/talkbox-stream.mjs';
import { localInfo, renderLocal, toAudio, toBuffer, drumVoicePlan, notesOf, liveFirstBar, liveBars, songBars, setLiveWindow, liveWindow } from './live-local.js';
import { barAt, songSeconds } from '../lib/live-bars.mjs';
import { createDrumVoice } from './live-drums.js';
import { LiveTrackers } from './live-tracker.js';
import { notesAreElsewhere, sourceOfBlock, trackerState } from './tracker-source.js';
import { latencyReport } from '../lib/chain-latency.mjs';
import { outputLatency, getContext } from '../lib/audio-engine.mjs';
import { barBeats } from '../lib/meter.mjs';
import { blockOrigin, isArranged, laysOnFirstFrames, readsKeyElsewhere } from '../lib/range-take.mjs';
import { songChanges, songPlaces } from './song-time.js';
import { playedParams } from '../lib/ample-steps.mjs';
import { blockVersion, songVersion } from '../lib/drum-grid.mjs';
import { chainLevel, chainTyped, controlTargets, controlledValue } from '../lib/control-live.mjs';
import { followSeries } from '../lib/control-follow.mjs';
import { parameterLive } from '../lib/live-parameters.mjs';
import { gainAtSeconds } from '../lib/live-auto.mjs';
import { isAutomation } from '../lib/automation-model.mjs';
import { regionAt, regionOnMap, positionIn } from '../lib/loop-region.mjs';
import { createCpuMonitor, estimateLoad, heaviest } from '../lib/cpu-monitor.mjs';
import { synth2OrTake } from '../lib/synth2-take-fallback.mjs';
import { liveEnsemble } from '../lib/clientside-chorus-two.mjs';
import { liveFreeverb, liveKCyberCity } from '../lib/clientside-reverb-two.mjs';

let session = null;
const listeners = new Set();
const emit = () => listeners.forEach((f) => f(chainState()));
/** Told when the chain starts, stops or its blocks change (the bar follows it). */
export const onChain = (f) => { listeners.add(f); return () => listeners.delete(f); };

// the values a block plays: an ample 1 song reads them through the steps (AmpleVersions.ForBuild), like the build does
const nodeOf = (id) => flat().nodes.find((n) => n.id === id);
// the version a chain item's block is read as (its params are stepped; a distortion's oversample still follows it, legacyOversample)
const versionOf = (id) => blockVersion(nodeOf(baseId(id)), songVersion(S.doc?.project));
// the knobs of a reverb with room { model nectar }, read from the song text as the build reads them (null for another block); the live chain plays them in a worklet
const nectarOf = (node) => {
  if (!node || node.tpl !== 'reverb' || !node.hasSections) return null;
  try {
    const header = S.doc?.blocks.find((b) => b.name === node.title)?.line, specs = S.tpl?.reverb?.sections;
    return header === undefined || !specs ? null : readReverb(node.title, blockSectionsAsRead(String(S.doc.text).split(/\r?\n/), header), specs).nectar ?? null;
  } catch { return null; }
};
const withNectar = (id, params) => { const k = nectarOf(nodeOf(baseId(id))); return k ? { ...params, $nectar: k } : params; };
const chainNodesNow = () => chainNodes(flat().nodes.map((n) => { const k = nectarOf(n); return k ? { ...n, nectar: k } : n; }), onlyVoiceSections, liveOf, kcityOf);
/** The live StereoEnsemble of a chorus 2.0 (voices { model stereo-ensemble }): { depth, level } from its sections in the song text, or null (liveEnsemble). */
const ensembleOf = (id) => {
  const header = S.doc?.blocks?.find((b) => b.name === id)?.line, specs = S.tpl?.chorus?.sections;
  if (header === undefined || !specs) return null;
  try { return liveEnsemble(blockSectionsAsRead(String(S.doc.text).split(/\r?\n/), header), specs); } catch { return null; }
};
// a StereoEnsemble gets its knobs next to the flat values (the worklet reads $ensemble)
const withEnsemble = (id, params) => (nodeOf(id)?.tpl === 'chorus' && nodeOf(id)?.hasSections ? { ...params, $ensemble: ensembleOf(id) } : params);
/**
 * The live room of a reverb 2.0 from its sections in the song text (liveFreeverb): { knobs, freeze } for room { model freeverb }, { alien } for
 * room { model alien-spaceship }, or null.
 */
const freeverbOf = (id) => {
  const header = S.doc?.blocks?.find((b) => b.name === id)?.line, specs = S.tpl?.reverb?.sections;
  if (header === undefined || !specs) return null;
  try { return liveFreeverb(blockSectionsAsRead(String(S.doc.text).split(/\r?\n/), header), specs); } catch { return null; }
};
/** The live kCyberCity room of a reverb 2.0 (room { model kcybercity }): its knobs from the sections in the song text, or null (liveKCyberCity). */
const kcityOf = (id) => {
  const header = S.doc?.blocks?.find((b) => b.name === id)?.line, specs = S.tpl?.reverb?.sections;
  if (header === undefined || !specs) return null;
  try { return liveKCyberCity(blockSectionsAsRead(String(S.doc.text).split(/\r?\n/), header), specs); } catch { return null; }
};
// a Freeverb or kCyberCity room gets its knobs next to the flat values (the worklet reads $freeverb or $kcybercity)
const withFreeverb = (id, params) => (nodeOf(id)?.tpl === 'reverb' && nodeOf(id)?.hasSections ? { ...params, $freeverb: freeverbOf(id), $kcybercity: kcityOf(id) } : params);
const liveOf = (id) => (nodeOf(id)?.tpl === 'chorus' ? ensembleOf(id) : nodeOf(id)?.tpl === 'reverb' ? freeverbOf(id) : null);
const paramsOf = (id) => withFreeverb(id, withEnsemble(id, withNectar(id, playedParams(nodeOf(id), {}, songVersion(S.doc?.project)))));
/** A volume gain written as auto(...) / fadein(...) / fadeout(...) is a number at the loop position (the server applies the curve per sample; the live graph follows it every 40 ms). */
const withAuto = (id, params, s = session) => {
  if (!s || flat().nodes.find((n) => n.id === id)?.tpl !== 'volume' || !isAutomation(params.gain)) return params;
  const at = s.t0 === undefined ? 0 : songSecondsAt(s, Math.max(0, loopPosition(s, s.context.currentTime)));
  const db = gainAtSeconds(params.gain, Math.max(0, at - secondsBefore(s, id)), barSeconds(s));
  return db === null ? params : { ...params, gain: `${Math.round(Math.max(-60, db) * 10) / 10} dB` };
};
const takeOf = (id) => S.build?.takes?.[id];
/** The bar of the song a block counts its own time from: 1 behind a mixer, a bus or the master. */
const originNow = (id) => { const blocks = placedBlocks(); return isArranged(blocks, id) ? 1 : blockOrigin(blocks, id); };
/** The seconds of the song before a block begins to count its own time. */
const secondsBefore = (s, id) => (songChanges() ? songPlaces().secondsAt(originNow(id)) : (originNow(id) - 1) * barSeconds(s));
// an instrument is made here from the first frame of its key, and a crossfade or a vocoder from the first frames of both: one that hears a sound that begins elsewhere plays its built take.
// An effect hears the key at its place in the chain
const onFirstFrames = (id) => laysOnFirstFrames(placedBlocks(), id, flat().links)
  || (['synth', 'modal', 'macro', 'crossfade', 'vocoder'].includes(nodeOf(id)?.tpl) && readsKeyElsewhere(placedBlocks(), id, flat().links));
const planNow = (target) => planChain({ nodes: chainNodesNow(), links: flat().links, target, takeOf,
  songVersion: songVersion(S.doc?.project), mapped: songChanges(), onFirstFrames,
});
// the take of a local block (a synth 2.0 plays it only when its twin refuses) is not part of it: a rebuild of that block does not restart the chain
// the level each talkbox gives its whole voice (TalkBox.MatchGain), when its modulator is a take the chain has whole; a voice that is made live is estimated
function voiceGains(plan, buffers) {
  const gains = new Map();
  for (const item of plan.items.filter((i) => i.tpl === 'talkbox' && i.key)) {
    const take = buffers.get(item.key);
    if (!take?.getChannelData) continue;
    const channels = Array.from({ length: take.numberOfChannels }, (_, c) => take.getChannelData(c));
    gains.set(item.id, matchGain(voiceOf(channels), take.sampleRate));
  }
  return gains;
}

// a built sound has its place in the song from its block: a clip that moves keeps the take
const signatureOf = (plan) => JSON.stringify([plan.items.map((i) => [i.id, i.kind, i.kind === 'local' ? '' : i.take || '', i.role || '', i.inputs, i.midi || null, i.key || null,
  i.kind === 'source' ? liveWindow(baseId(i.id)).lead : 0]), songOf(plan)]);
// a built sound is another take when a later tempo or meter moves; what is made here says it itself, because the loop then has another length
const songOf = (plan) => {
  if (!songChanges() || !plan.items.some((i) => i.kind === 'local')) return null;
  const { tempo, meterNumerator, meterDenominator, timeline } = S.doc.project;
  return [tempo, meterNumerator, meterDenominator, timeline];
};

const blockLatency = () => [...session.built.values()].reduce((sum, entry) => sum + (entry.graph.latency || 0), 0);
const contextLatency = () => { try { return outputLatency(); } catch { return { base: 0, output: 0 }; } };

/** What the user interface shows: whether it plays, the target, and every block that can be tuned or bypassed. */
export function chainState() {
  if (!session) return { active: false, items: [], notes: [] };
  const { context, t0, loop } = session;
  return {
    active: true, target: session.target, comparingBuilt: Boolean(session.builtTake), comparePending: Boolean(session.compare?.pending),
    swaps: session.swaps || 0, notes: session.plan.notes || [], loop,
    latency: blockLatency(),   // seconds of look-ahead in the chain (a limiter)
    latencyReport: latencyReport({ ...contextLatency(), blocks: [...session.built].map(([id, entry]) => ({ id, title: flat().nodes.find((n) => n.id === id)?.title || id, seconds: entry.graph.latency || 0 })) }),
    position: context && loop > 0 ? loopPosition(session, context.currentTime) : 0,
    window: { first: liveFirstBar(), bars: liveBars(), songBars: songBars() },
    loopBars: loopBars(), region: session.region ? { start: session.region.start, length: session.region.length } : null,
    gliding: [...(session.gliding || [])], cpu: chainLoad(), stale: [...(session.stale || [])],
    storedTakes: [...(session.takeTimes || [])].map(([id, created]) => ({ id, created })),   // AI blocks: the stored take that is heard, and when it was made (7.2)
    items: session.plan.items.map((item) => ({ id: item.id, kind: item.kind, tpl: item.tpl, info: item.kind === 'local' ? localInfo(item.id) : '', bypassed: session.bypass.has(item.id), cpuBypassed: session.cpuBypassed.has(item.id) })),
  };
}

const LOOP_KEY = 'ample.live.loopBars';
/** How many bars the Fuse chain loops (0 is the whole take). Remembered per viewer. */
export function loopBars() { try { const n = Number(localStorage.getItem(LOOP_KEY)); return [1, 2, 4, 8].includes(n) ? n : 0; } catch { return 0; } }
const barSeconds = (s) => 60 / s.tempo * barBeats();
// in a song with later tempos or meters a bar is as long as the song has it there: the window starts at its first bar, and a place in it is asked of the song
const windowStartSeconds = (s) => (songChanges() ? songPlaces().secondsAt(liveFirstBar()) : (liveFirstBar() - 1) * barSeconds(s));
const windowSeconds = (s) => (songChanges() ? songPlaces().lengthOf(liveFirstBar(), liveBars()) : liveBars() * barSeconds(s));
/** The bar of the song (with a fraction) at a number of seconds into the window. */
const songBarAt = (s, seconds) => (songChanges() ? songPlaces().barsAt(windowStartSeconds(s) + seconds) : liveFirstBar() + seconds / barSeconds(s));
const songSecondsAt = (s, seconds) => (songChanges() ? windowStartSeconds(s) + seconds : songSeconds(liveFirstBar(), seconds, barSeconds(s)));
/** The loop of so many bars around a place: from its bar line on. */
const regionOf = (s, position, bars, loop, now) => (songChanges()
  ? regionOnMap(position, bars, loop, now, { barAt: (seconds) => Math.floor(songBarAt(s, seconds) + 1e-6), secondsAt: (bar) => songPlaces().secondsAt(bar) - windowStartSeconds(s) })
  : regionAt(position, barSeconds(s), bars, loop, now));
/** Where in the take the loop is at audio time `now` (seconds), with or without a region. */
const loopPosition = (s, now) => positionIn(s.region, now, s.t0, s.loop);

/** Loops N bars (1, 2, 4, 8) starting at the bar the loop is in now, or the whole take (0). The playhead does not jump: the region contains it. */
export function setLoopBars(bars) {
  try { localStorage.setItem(LOOP_KEY, String(bars || 0)); } catch { /* no storage */ }
  const s = session;
  if (!s || s.starting) { emit(); return; }
  const now = s.context.currentTime, here = loopPosition(s, now);
  s.region = bars ? regionOf(s, here, bars, s.loop, now) : null;
  // a long song: the window follows the loop range, it starts at the first bar of the range
  const moved = () => setLiveWindow(songChanges() ? Math.floor(songBarAt(s, s.region.start) + 1e-6) : barAt(liveFirstBar(), s.region.start, barSeconds(s)));
  if (s.region && liveBars() < songBars() && moved()) { moveWindow(s); return; }
  applyRegion(s);
  emit();
}

function applyRegion(s) {
  const r = s.region;
  const nodes = [...s.slots.values()].map((slot) => slot.node);
  if (s.builtTake) nodes.push(s.builtTake.node);
  for (const node of s.tracked || []) nodes.push(node);   // the LFO waves loop in step with the sources
  for (const slot of s.slots.values()) slot.node.reset?.();   // the drum hits are queued again for the new loop range
  for (const node of nodes) {
    const length = node.buffer?.duration || 0;
    if (r && r.start + r.length <= length + 1e-6) { node.loopStart = r.start; node.loopEnd = r.start + r.length; } else { node.loopStart = 0; node.loopEnd = 0; }
  }
}

const SAFE_KEY = 'ample.live.safeMode';
/** Safe mode: 'auto' (the heaviest block is bypassed, with a notice, when the load stays over 90 percent) or 'off'. Remembered per viewer. */
export function safeMode() { try { return localStorage.getItem(SAFE_KEY) === 'off' ? 'off' : 'auto'; } catch { return 'auto'; } }
export function setSafeMode(mode) { try { localStorage.setItem(SAFE_KEY, mode === 'off' ? 'off' : 'auto'); } catch { /* no storage */ } emit(); }

/** Whether a block of the session stops computing while bypassed (today only the worklet reverb). */
const suspends = (s, id) => Boolean(s.built.get(id)?.graph.suspends);

/** The load of the Fuse chain: { load (0..1+), level, estimated, mode }. Measured by renderCapacity where the browser has it, else estimated from the blocks. */
export function chainLoad() {
  if (!session) return { load: 0, level: 'ok', estimated: true, mode: safeMode() };
  if (session.measured) return { ...session.cpu.state(), estimated: false, mode: safeMode() };
  // a bypassed block that cannot sleep still costs its full share
  const effects = session.plan.items.filter((i) => i.kind === 'effect');
  const load = estimateLoad(effects.map((i) => ({ tpl: i.tpl, bypassed: session.bypass.has(i.id) && suspends(session, i.id) })));
  return { load, level: load >= .7 ? 'warn' : 'ok', estimated: true, mode: safeMode() };
}

/** One load reading (0..1+) of the audio thread, from renderCapacity or a test. In safe mode a load that stays high bypasses the costliest block, with a notice; only the user brings it back. */
export function chainFeedLoad(value, now = performance.now() / 1000) {
  const s = session;
  if (!s || s.starting) return null;
  s.measured = true;
  const state = s.cpu.feed(value, now);
  if (state.level === 'bypass' && safeMode() === 'auto') {
    // only a block that stops computing when bypassed (the worklet reverb) relieves the CPU
    const effects = s.plan.items.filter((i) => i.kind === 'effect');
    const item = heaviest(effects.map((i) => ({ id: i.id, tpl: i.tpl, bypassed: s.bypass.has(i.id) || !suspends(s, i.id) })));
    if (item) {
      s.bypass.add(item.id); s.cpuBypassed.add(item.id); s.cpu.reset(); refresh(); emit();
      toast(`The computer cannot keep up: ${flat().nodes.find((n) => n.id === item.id)?.title || item.id} is bypassed (CPU). Switch it on again with its button when there is room.`);
    }
  }
  return state;
}

/** Loudness of a master block of the chain: { momentary, shortTerm, integrated } in LUFS (-Infinity while silent), or null. The target of the block is a reference: `target - momentary` is the distance. */
export function chainLoudness(id) { return session?.built.get(id)?.graph.loudness?.read() ?? null; }

/** The peak levels (0..1+) of the left and right side of a block of the chain, or null. Every effect and mixer is tapped by a pair of analysers. */
export function chainLevels(id) {
  const tap = session?.taps.get(id);
  if (!tap) return null;
  const peak = (analyser) => { analyser.getFloatTimeDomainData(tap.data); let p = 0; for (let i = 0; i < tap.data.length; i++) p = Math.max(p, Math.abs(tap.data[i])); return p; };
  return { left: peak(tap.left), right: peak(tap.right) };
}

/**
 * What goes into and comes out of a block of the chain, for the spectrum view: { rate, pre, post } as dB bins (AnalyserNode.getFloatFrequencyData), or null.
 * Only effects have a before and an after; read only while the view is visible.
 */
export function chainSpectrum(id) {
  const tap = session?.spectra.get(id);
  if (!tap) return null;
  tap.pre.getFloatFrequencyData(tap.preBins); tap.post.getFloatFrequencyData(tap.postBins);
  return { rate: session.context.sampleRate, pre: tap.preBins, post: tap.postBins };
}

/** The last 2048 samples going into and out of a block, for the scope view: { pre, post } or null. */
export function chainScope(id) {
  const tap = session?.spectra.get(id);
  if (!tap) return null;
  tap.pre.getFloatTimeDomainData(tap.preWave); tap.post.getFloatTimeDomainData(tap.postWave);
  return { pre: tap.preWave, post: tap.postWave };
}

let warm = { target: null, timer: 0, token: 0, count: 0, warmed: new Set() };
/** How many pre-warms ran (tests and the status line). */
export const prewarmCount = () => warm.count;
/**
 * Pre-warm (6.3): when a block that can sit in a Fuse chain is selected, decode the built sounds its chain starts from (into the take cache, under the key the chain uses) and load the worklets,
 * so Fuse starts without a download. Cancelled when the selection moves on, never builds anything and never starts a sound.
 */
export function prewarm(target) {
  clearTimeout(warm.timer);
  const token = ++warm.token;
  if (!target || session) return;
  warm.timer = setTimeout(async () => {
    try {
      const plan = planNow(target);
      if (!plan.ok) return;
      const sources = plan.items.filter((i) => i.kind === 'source');
      for (const item of sources) {
        if (token !== warm.token) return;
        await decodedInput(`chain:${item.take}${item.role ? `:${item.role}` : ''}`, () => fetchTakeAudio(item.take, item.role));
      }
      if (token !== warm.token) return;
      await prepareWorklets(getContext());
      warm.count++;
    } catch { /* a pre-warm is only a head start: the real start reports problems */ }
  }, 250);
}
subscribeSelection(() => { const id = S.sel; const node = id && flat().nodes.find((n) => n.id === id); prewarm(node && (CHAIN_EFFECTS.has(node.tpl) || SUM_TYPES.has(node.tpl)) ? id : null); });

/** Plays the chain that ends at `target`. Returns whether it started. */
// pendingTarget: the chain being prepared, so a song change restarts that one and not the one still playing
let startGeneration = 0, failedStart = null, pendingTarget = null;
// the abort of the start being prepared: a newer start or a Stop ends its renders; once swapped in, the session's own dispose ends them
let preparing = null;
   // a Stop, a project switch or a newer start bumps the generation and so cancels a start that is still preparing
// the last refusal of a plan that was shown; it closes when a chain starts
let refusal = null;
const refuse = (reason) => { refusal = reason; toast(reason); };

export async function startChain(target) { return Boolean(await startSession(target)); }

/**
 * Makes the successor session and swaps it in: the takes, the worklets, the impulses and the local renders are all made
 * while the current chain keeps playing, and the swap itself has no await, so a failure while preparing leaves the old chain
 * playing (with a notice). Returns the new session, or null (superseded, or failed).
 */
async function startSession(target) {
  let swapping = false;
  const generation = ++startGeneration, current = () => generation === startGeneration;
  pendingTarget = target;
  preparing?.abort();
  const stop = (preparing = new AbortController());
  const plan = planNow(target);
  if (!plan.ok) { refuse(plan.reason); return null; }
  const mine = { cpu: createCpuMonitor(), cpuBypassed: new Set(), target, plan, signature: signatureOf(plan), bypass: new Set(), override: new Map(), last: new Map(), built: new Map(), taps: new Map(), spectra: new Map(), starting: true, sources: [], disposables: [], slots: new Map(), localKeys: new Map(), renders: new Map(), watch: new Set() };
  mine.stop = stop;   // ends the renders of this start (a newer start, a Stop) or of this session (dispose)
  const paramsFor = (id) => effective(id, mine);
  try {
    const buffers = new Map();
    for (const item of plan.items.filter((i) => i.kind === 'source')) buffers.set(item.id, await rawSource(item));
    if (!current()) return null;
    const context = liveAudioContext();
    mine.voiceGains = voiceGains(plan, buffers);   // a talkbox's level of its whole voice, from the whole take (before a long song is cut to a window)
    // a window of a long song: those bars of the built sound
    for (const item of plan.items.filter((i) => i.kind === 'source')) buffers.set(item.id, windowBuffer(context, buffers.get(item.id), baseId(item.id)));
    await context.resume();
    await prepareWorklets(context);
    if (!current()) return null;
    Object.assign(mine, { context, buffers, tempo: Number(S.doc?.project?.tempo) || 120, impulses: new Map(), impulseKeys: new Map() });
    // a convolution block needs the impulse response of its `ir` / `file` before its graph is made (the server serves it; length and normalize are done in the graph)
    for (const item of plan.items.filter((i) => i.tpl === 'convolution')) { await loadImpulse(mine, item.id); if (!current()) return null; }
    // the blocks the browser makes itself (drums, sampler, cut, fade, ...), in the order of the plan, each from the sound it works on
    for (const item of plan.items.filter((i) => i.kind === 'local')) {
      if (hitDrums(plan, item)) {   // built-in drums that only feed effects: single hits on the audio clock, no loop render
        const voicePlan = await drumVoicePlan(item, { paramsOf: paramsFor });
        (mine.drumPlans ||= new Map()).set(item.id, voicePlan);
        buffers.set(item.id, context.createBuffer(1, Math.max(1, Math.round(voicePlan.loop * context.sampleRate)), context.sampleRate));   // only its length: the loop of the chain
        mine.localKeys.set(item.id, localKey(item, mine));
        mine.watch.add(baseId(item.id));
        if (!current()) return null;
        continue;
      }
      if (item.tpl === 'tracker' && playsOn(plan, item) && await addTracker(mine, item, buffers)) {
        if (!current()) return null;
        continue;
      }
      buffers.set(item.id, toBuffer(context, await makeLocal(mine, item)));
      mine.localKeys.set(item.id, localKey(item, mine));
      mine.watch.add(baseId(item.id)); item.midi?.transforms.forEach((t) => mine.watch.add(t.id)); mine.watch.add(item.midi?.clip);
      if (!current()) return null;
    }
    // the song may have changed while this was made: then it is made again for the song as it is now
    // (the old chain keeps playing meanwhile)
    const now = planNow(target);
    if (!now.ok) { pendingTarget = null; refuse(now.reason); return null; }
    if (signatureOf(now) !== mine.signature) return await startSession(target);
    // the graph is made while the old chain still plays (it starts 80 ms ahead): if making it throws, nothing was taken away
    try { build(mine); } catch (error) { dispose(mine); throw error; }
    // the swap: no await from here, so nothing can slip in between the old chain stopping and the new one playing
    // stopPlayer() below stops the chain's own player too, and that bumps the generation:
    // a failure after this point still has to be reported
    swapping = true;
    stopPlayer();
    stopChain({ quiet: true });
    session = mine;
    if (preparing === stop) preparing = null;
    try {
      startControls(mine);
      loadTakeTimes(mine);
      mine.starting = false;
      try {
        const capacity = context.renderCapacity;
        if (capacity) {
          capacity.start({ updateInterval: .25 });
          capacity.onupdate = (event) => chainFeedLoad(event.averageLoad);
          mine.capacity = capacity;
        }
      } catch { /* no render capacity here: the figure is estimated */ }
      refresh(true);
      emit();
    } catch (error) {   // the old chain is gone by now: say so, and stay silent rather than half built
      dispose(mine); session = null; emit();
      throw error;
    }
    failedStart = null; pendingTarget = null;
    if (refusal) { clearToast(refusal); refusal = null; }   // a refusal shown before ("Build lead first.") is not true any more
    return mine;
  } catch (error) {
    if (current() || swapping) pendingTarget = null;
    // a request that was superseded stays quiet
    if (current() || swapping) { failedStart = { target, signature: mine.signature }; toast(error?.message || String(error)); }
    return null;
  }
}

// a splitter output `s:left` has the parameters of the block `s`
const effective = (id, s = session) => withFreeverb(baseId(id),
  withEnsemble(baseId(id), withNectar(id, playedParams(nodeOf(baseId(id)), s?.override.get(baseId(id)) || {}, songVersion(S.doc?.project)))));
/** What a local block depends on: its parameters, the notes and transforms feeding it, and the blocks it works on. */
const localKey = (item, s = session) => JSON.stringify([
  liveFirstBar(),
  liveWindow(baseId(item.id)), nodeOf(baseId(item.id))?.parts ?? null,
  effective(item.id, s),
  item.midi ? [effective(item.midi.clip, s), item.midi.transforms.map((t) => effective(t.id, s))] : null,
  item.inputs.map((i) => s?.localKeys.get(i.from) || ''),
  // the effects and mixers before it: a knob or a bypass there makes the block again (issue 73)
  s?.plan ? upstreamOf(s.plan, item.inputs).chain.map((u) => [u.id, effective(u.id, s), Boolean(s.bypass?.has(u.id))]) : null,
  s?.plan ? upstreamOf(s.plan, item.inputs).leaves.map((id) => s.localKeys.get(id) || '') : null,
  S.doc?.project?.tempo,
  item.tpl === 'tracker' ? [trackerKey(item.base), s?.trackerTakes?.has(item.id) ? takeOf(item.base) : null] : null,
]);
/** What the parameters of a tracker do not say: its text, its sections, its place and the files as they are now. */
let trackerFiles = 0;
const trackerKey = (id) => {
  const block = S.doc?.blocks.find((b) => b.name === nodeOf(id)?.title);
  return [sourceOfBlock(block?.name), block?.sections ?? [], nodeOf(id)?.parts ?? [], trackerFiles];
};
document.addEventListener('ample:files-changed', () => { trackerFiles++; if (session?.trackers) refresh(); });

const impulseKey = (id, s = session) => JSON.stringify([effective(id, s).ir, effective(id, s).file]);
/** Fetches and decodes the impulse response of a convolution block (the server picks it from `ir` / `file`) and remembers which values it was made for. */
async function loadImpulse(s, id) {
  const key = impulseKey(id, s);
  s.impulses.set(id, await decodeImpulseBlob(await api.effectImpulse({ path: S.path, block: id, params: effective(id, s) })));
  s.impulseKeys.set(id, key);
}
/** A convolution whose `ir` or `file` changed gets the new impulse in its idle convolver and crossfades to it (the graph does that), without a restart of the chain. */
function refreshImpulses(s) {
  for (const item of s.plan.items.filter((i) => i.tpl === 'convolution')) {
    if (s.impulseKeys.get(item.id) === impulseKey(item.id) || s.loadingImpulse?.has(item.id)) continue;
    (s.loadingImpulse ||= new Set()).add(item.id);
    const wanted = impulseKey(item.id);
    api.effectImpulse({ path: S.path, block: item.id, params: effective(item.id) }).then(decodeImpulseBlob).then((impulse) => {
      if (session !== s) return;
      s.impulses.set(item.id, impulse); s.impulseKeys.set(item.id, wanted);
      s.built.get(item.id)?.graph.replaceImpulse?.(impulse, { ...effective(item.id), ...(s.bypass.has(item.id) ? { enabled: 'off' } : {}) });
    }).catch((error) => { if (session === s) toast(error?.message || String(error)); s.impulseKeys.set(item.id, wanted); }).finally(() => { s.loadingImpulse.delete(item.id); if (session === s) refreshImpulses(s); });
  }
}

const rawSource = (item) => decodedInput(`chain:${item.take}${item.role ? `:${item.role}` : ''}`, () => fetchTakeAudio(item.take, item.role));
/** The bars of a built sound that the window of a long song covers (the sound itself when the window starts at bar 1: songs that fit, and the first bars, are unchanged). */
function windowBuffer(context, buffer, block) {
  const first = liveFirstBar();
  if (songChanges()) return mappedWindow(context, buffer, block, first);
  // a take begins at the bar of its block: a block that begins later is put there, as the mixer of the build does
  const own = liveWindow(block);
  if (first <= 1 && !own.lead) return buffer;
  const per = Math.floor(barBeats() * 60 * buffer.sampleRate * 1000 / Math.round((Number(S.doc?.project?.tempo) || 120) * 1000)), from = (own.firstBar - 1) * per, before = own.lead * per;
  const length = Math.min(own.bars * per, buffer.length - from), out = context.createBuffer(buffer.numberOfChannels, Math.max(1, before + Math.max(0, length)), buffer.sampleRate);
  if (length > 0) for (let c = 0; c < buffer.numberOfChannels; c++) out.copyToChannel(buffer.getChannelData(c).subarray(from, from + length), c, before);
  return out;
}

// in a song with later tempos a take is placed by the clock: it starts at the bar of its block, and the window at its own
function mappedWindow(context, buffer, block, first) {
  const places = songPlaces(), rate = buffer.sampleRate, window = places.secondsAt(first), end = places.secondsAt(first + liveBars());
  const origin = originNow(block);
  const from = Math.round((window - places.secondsAt(origin)) * rate);   // below 0: the block starts after the window does
  const length = Math.max(1, Math.min(Math.round((end - window) * rate), buffer.length - from));
  if (from === 0 && length >= buffer.length) return buffer;
  const out = context.createBuffer(buffer.numberOfChannels, length, rate);
  for (let c = 0; c < buffer.numberOfChannels; c++) {
    const channel = buffer.getChannelData(c).subarray(Math.max(0, from), Math.max(0, from + length));
    if (channel.length) out.copyToChannel(channel, c, Math.max(0, -from));
  }
  return out;
}

/**
 * The window of a long song moved (the loop range was set elsewhere, or a step button): the loop range restarts at the window start, then every built sound is cut again and every
 * local block is made again for the new bars and swapped in at the same place of the loop. Debounced, so a few quick moves make the blocks once.
 */
function moveWindow(s) {
  s.region = loopBars() ? regionOf(s, 0, loopBars(), s.loop, s.context.currentTime) : null;
  applyRegion(s);
  emit();
  clearTimeout(s.windowTimer);
  const token = (s.windowToken = (s.windowToken || 0) + 1);
  s.windowTimer = setTimeout(async () => {
    try {
      for (const item of s.plan.items) {
        if (item.kind === 'source') {
          const buffer = windowBuffer(s.context, await rawSource(item), baseId(item.id));
          if (session !== s || token !== s.windowToken) return;
          s.buffers.set(item.id, buffer); swap(s, item.id, buffer);
        } else if (item.kind === 'local') {
          if (s.drumPlans?.has(item.id)) { await updateDrumHits(s, item); continue; }
          if (playsLive(s, item)) { s.slots.get(item.id)?.node.reset(); continue; }   // it plays on in the new window
          const audio = await makeLocal(s, item);
          if (session !== s || token !== s.windowToken) return;
          s.buffers.set(item.id, toBuffer(s.context, audio)); s.localKeys.set(item.id, localKey(item));
          swap(s, item.id, s.buffers.get(item.id));
        }
      }
      if (session === s && token === s.windowToken) emit();
    } catch (error) { if (session === s) toast(error?.message || String(error)); }
  }, 250);
}
/** Steps the window of a long song by the loop range (or half a window) to the next (1) or the previous (-1) bars. */
export function stepWindow(direction) {
  const s = session;
  if (!s || s.starting || !(liveBars() < songBars())) return;
  if (setLiveWindow(liveFirstBar() + direction * (loopBars() || Math.max(1, Math.floor(liveBars() / 2))))) moveWindow(s);
}

/** The clock of an effect: behind a block that begins later its curves and its sweep count from the first bar of that block, as in the build (ownWindow). */
function clockOf(clock, id) {
  const { origin } = liveWindow(id);
  return origin > 1 ? { ...clock, firstBar: () => liveFirstBar() - origin + 1 } : clock;
}

/**
 * The sound of the chain up to an effect or a mixer, rendered once (offline, from the start of the loop, after a lead-in so tails and smoothing have settled): what a buffer block that
 * comes after it works on. The knobs of those blocks are read as they are now (issue 73).
 */
async function renderUpstream(s, id) {
  const { chain, leaves } = upstreamOf(s.plan, [{ from: id }]);
  const rate = s.context.sampleRate;
  const seconds = Math.max(0.05, ...leaves.map((leaf) => s.buffers.get(leaf)?.duration || 0));
  const lead = Math.min(2, seconds), length = Math.max(1, Math.round((seconds + lead) * rate));
  const offline = new OfflineAudioContext(2, length, rate);
  await prepareWorklets(offline);
  const outs = new Map();
  for (const leaf of leaves) {
    const buffer = s.buffers.get(leaf);
    if (!buffer) throw new Error(`${leaf} is not ready yet.`);
    const out = offline.createGain(), node = offline.createBufferSource();
    node.buffer = buffer; node.loop = true; node.connect(out);
    node.start(0, (buffer.duration - (lead % buffer.duration)) % buffer.duration);   // so the render after the lead-in begins at the start of the loop
    outs.set(leaf, out);
  }

  // the loop clock of this render: after the lead-in the loop is at its start, so a curve (volume gain, convolution mix and level) and an LFO follow the song
  // as in the playing chain; without it they read their default
  const clock = { position: () => (((offline.currentTime - lead) % seconds) + seconds) % seconds, loop: () => seconds, firstBar: () => liveFirstBar() };
  const curves = { clock, curveNode: lfoNode, tempo: s.tempo };   // the curves of a mixer, a bus and a send
  for (const item of chain) {
    const out = offline.createGain();
    outs.set(item.id, out);
    if (item.kind === 'effect') {
      const input = offline.createGain();
      for (const link of item.inputs) outs.get(link.from)?.connect(input);
      const params = { ...effective(item.id, s), ...(s.bypass.has(item.id) ? { enabled: 'off' } : {}) };
      let into = input, from = out;
      if (item.span) {   // the window's gate starts with the loop after the lead-in, as the sources do
        const gates = windowGates(offline, item.span, seconds, s);
        input.connect(gates.into); gates.from.connect(out); into = gates.into; from = gates.from;
        gates.node.start(0, (seconds - (lead % seconds)) % seconds);
      }
      const graph = liveEffectGraph(offline, into, from, item.tpl, params, s.tempo, s.impulses.get(item.id), clockOf(clock, item.id), versionOf(item.id));
      if (item.key && graph.keyInput) { outs.get(item.key)?.connect(graph.keyInput); graph.setKey(true); }
      if (item.key && graph.setVoiceGain) graph.setVoiceGain(s.voiceGains?.has(item.id) ? s.voiceGains.get(item.id) : undefined);
    } else {
      const lanes = Math.max(4, ...item.inputs.map((i) => i.lane + 1));
      const mixer = item.tpl === 'region-merge' ? regionMergeGraph(offline) : item.tpl === 'send' ? sendGraph(offline, lanes, { ...curves, clock: clockOf(clock, item.id) })
        : mixerGraph(offline, lanes, { bus: item.tpl === 'bus', ...curves });
      for (const link of item.inputs) outs.get(link.from)?.connect(mixer.lanes[link.lane]);
      mixer.output.connect(out);
      mixer.update(effective(item.id, s), { anySolo: false });
      if (mixer.sendOutput) { const sendOut = offline.createGain(); mixer.sendOutput.connect(sendOut); outs.set(`${item.id}:send`, sendOut); }
    }
  }

  const last = outs.get(id);
  if (!last) throw new Error(`The sound before ${id} could not be made.`);
  last.connect(offline.destination);
  const rendered = await offline.startRendering();
  const skip = Math.round(lead * rate), kept = Math.max(1, rendered.length - skip);
  return { sampleRate: rate, channels: Array.from({ length: rendered.numberOfChannels }, (_, c) => rendered.getChannelData(c).slice(skip, skip + kept)) };
}

/**
 * The sound of the Fuse chain of a block as one buffer, made without starting a chain (issue 272): its sources are decoded, the blocks the browser makes itself are made,
 * and the effects and mixers up to the block
 * are rendered offline with the knobs as they are now. A lane of the Performance workspace plays this the way it plays a built take.
 */
export async function chainClipBuffer(target) {
  const plan = planNow(target);
  if (!plan.ok) throw new Error(plan.reason);
  const buffers = new Map();
  for (const item of plan.items.filter((i) => i.kind === 'source')) buffers.set(item.id, await decodedInput(`chain:${item.take}${item.role ? `:${item.role}` : ''}`, () => fetchTakeAudio(item.take, item.role)));
  const context = liveAudioContext();
  await prepareWorklets(context);
  const mine = { plan, context, buffers, bypass: new Set(), override: new Map(), tempo: Number(S.doc?.project?.tempo) || 120, impulses: new Map(), impulseKeys: new Map(), localKeys: new Map(), watch: new Set() };
  for (const item of plan.items.filter((i) => i.tpl === 'convolution')) await loadImpulse(mine, item.id);
  for (const item of plan.items.filter((i) => i.kind === 'local')) buffers.set(item.id, toBuffer(context, await makeLocal(mine, item)));
  return toBuffer(context, await renderUpstream(mine, target));
}

/** The blocks a Fuse chain starts from that have no built take yet (empty when it can play), or null when the chain cannot be planned for another reason. */
export function chainMissingSources(target) {
  const plan = planChain({ nodes: chainNodesNow(), links: flat().links, target, takeOf: (id) => takeOf(id) || 'unbuilt', songVersion: songVersion(S.doc?.project), onFirstFrames });
  if (!plan.ok) return null;
  return [...new Set(plan.items.filter((i) => i.kind === 'source' && i.take === 'unbuilt').map((i) => baseId(i.id)))];
}

/** The plan of the Fuse chain of a block as it is now (for the readiness of a set). */
export const chainPlanOf = (target) => planNow(target);

async function makeLocal(s, item) {
  const inputs = new Map();
  for (const link of item.inputs) inputs.set(link.from, s.buffers.has(link.from) ? toAudio(s.buffers.get(link.from)) : await renderUpstream(s, link.from));
  const paramsOf = (id) => effective(id, s);
  if (item.voice !== 'synth2') return renderLocal(item, { paramsOf, inputs, context: s.context });
  // a synth 2.0 the twin refuses plays its built take (the take as it is now, else the one of the plan); an abort (Stop, a newer start) stays quiet
  const signal = s.stop?.signal;
  return synth2OrTake({
    block: item.id, take: takeOf(item.id) || item.take, signal,
    render: () => renderLocal(item, { paramsOf, inputs, context: s.context, signal }),
    loadTake: async (take) => toAudio(windowBuffer(s.context, await rawSource({ take }), baseId(item.id))),
  });
}

/** A local block changed: make it again (and what works on it), then swap the new sound in at the same place of the loop with a short crossfade. */
/** Built-in drums that only feed effects and sums play as single hits; a local block that works on their sound (cut, reverse ...) still needs the rendered loop. */
const playsOn = (plan, item) => !plan.items.some((other) => other.kind === 'local' && upstreamOf(plan, other.inputs).leaves.includes(item.id));
const hitDrums = (plan, item) => item.tpl === 'drums' && playsOn(plan, item);   // also through the effects between them (issue 73)
/** Whether an item is an output of a tracker that plays on by itself (live-tracker.js), so its sound is never a buffer. */
const playsLive = (s, item) => item.tpl === 'tracker' && Boolean(s.trackers?.has(item.base));

/** The state of a tracker with the values as they are now. */
async function trackerNow(s, item) {
  const node = nodeOf(item.base), paramsOf = (id) => effective(id, s);
  if (item.midi && notesAreElsewhere(node, nodeOf(item.midi.clip))) throw new Error('its notes stand in other bars of the song than the tracker');
  const notes = item.midi ? await notesOf(item.midi, paramsOf) : null;
  return trackerState(node, paramsOf(item.base), { rate: s.context.sampleRate, bars: liveFirstBar() - 1 + liveBars(), notes, signal: s.stop?.signal });
}

/** Makes an output of a tracker ready to play on; false when a browser cannot play it (then its built take loops, or the reason is said). */
async function addTracker(s, item, buffers) {
  const { context } = s;
  s.trackers ||= new LiveTrackers(context, {
    span: () => (s.region ? { start: s.region.start, length: s.region.length } : { start: 0, length: s.loop }),
    positionAt: (time) => loopPosition(s, time), first: () => windowStartSeconds(s),
  }, (id, error) => { if (session === s) toast(`${baseId(id)}: ${error.message}`); });
  try {
    if (!s.trackers.has(item.base)) {   // one player for all outputs of the block that the chain hears
      await LiveTrackers.prepare(context);
      const ports = s.plan.items.filter((i) => i.tpl === 'tracker' && i.base === item.base && playsOn(s.plan, i)).map((i) => i.port);
      s.trackers.add(item.base, nodeOf(item.base), await trackerNow(s, item), ports);
    }
  } catch (error) {
    if (s.stop?.signal.aborted || !item.take) throw error;
    toast(`${item.base} plays its built sound: ${error.message}`);
    buffers.set(item.id, windowBuffer(context, await rawSource({ take: item.take, ...(item.port === 'mix' ? {} : { role: item.port }) }), item.base));
    (s.trackerTakes ||= new Set()).add(item.id);
  }
  if (s.trackers.has(item.base)) buffers.set(item.id, context.createBuffer(1, Math.max(1, Math.round(windowSeconds(s) * context.sampleRate)), context.sampleRate));   // only its length
  s.localKeys.set(item.id, localKey(item, s));
  s.watch.add(item.base); item.midi?.transforms.forEach((t) => s.watch.add(t.id)); if (item.midi) s.watch.add(item.midi.clip);
  return true;
}

/** A tracker that a browser cannot play was built again: its new take takes the place of the old one. */
function playTrackerTake(s, item) {
  const take = takeOf(item.base), key = localKey(item);
  if (!take) return;   // it changed and is not built yet: the old build plays on
  rawSource({ take, ...(item.port === 'mix' ? {} : { role: item.port }) }).then((sound) => {
    if (session !== s || takeOf(item.base) !== take) return;
    s.buffers.set(item.id, padded(s.context, windowBuffer(s.context, sound, item.base), s.loop)); s.localKeys.set(item.id, key);
    swap(s, item.id, s.buffers.get(item.id));
  }).catch((error) => { if (session === s) toast(error.message); });
}

/** A knob, the notes or the music of a tracker changed: what plays goes over to it. */
function updateTracker(s, item) {
  // the outputs of one block change together
  const tokens = (s.trackerTokens ||= new Map()), token = (tokens.get(item.base) || 0) + 1;
  const keys = s.plan.items.filter((i) => i.base === item.base && playsLive(s, i)).map((i) => [i.id, localKey(i)]);
  tokens.set(item.base, token);
  trackerNow(s, item).then((state) => {
    if (session !== s || token !== tokens.get(item.base)) return;
    s.trackers.change(item.base, state, nodeOf(item.base));
    for (const [id, key] of keys) { s.localKeys.set(id, key); s.failedKeys?.delete(id); }
  }).catch((error) => {
    if (session !== s || token !== tokens.get(item.base)) return;
    for (const [id, key] of keys) (s.failedKeys ||= new Map()).set(id, key);
    toast(`${item.base}: ${error.message}`);
  });
}

/** A knob of the drums: the hits of the new pattern replace the queued ones at once (hits already heard are not rendered again). */
async function updateDrumHits(s, item) {
  const tokens = (s.drumTokens ||= new Map()), token = (tokens.get(item.id) || 0) + 1;
  tokens.set(item.id, token);
  const key = localKey(item);
  try {
    const voicePlan = await drumVoicePlan(item, { paramsOf: effective });
    if (session !== s || token !== tokens.get(item.id)) return;
    s.drumPlans.set(item.id, voicePlan); s.localKeys.set(item.id, key); s.failedKeys?.delete(item.id);
    s.slots.get(item.id)?.node.set(voicePlan);
  } catch (error) {
    // an older update was already discarded when this one started, so when the newest fails the previous pattern keeps playing;
    // it is not marked up to date, so a change retries
    if (session === s && token === tokens.get(item.id)) {
      s.localKeys.delete(item.id);
      (s.failedKeys ||= new Map()).set(item.id, key);
      toast(error?.message || String(error));
    }
  }
}

function rerender(s, id) {
  const drums = s.drumPlans && s.plan.items.find((i) => i.id === id && s.drumPlans.has(i.id));
  if (drums) { updateDrumHits(s, drums); return; }
  const tracker = s.plan.items.find((i) => i.id === id && i.tpl === 'tracker');
  if (tracker && playsLive(s, tracker)) { updateTracker(s, tracker); return; }
  if (tracker && s.trackerTakes?.has(id)) { playTrackerTake(s, tracker); return; }
  clearTimeout(s.renders.get(id)?.timer);
  // the older results of this block are void from now on, also while this render waits for its timer
  const entry = { timer: 0 }, ticket = bumpRevision(s.revs ||= new Map(), id);
  s.renders.set(id, entry);
  entry.timer = setTimeout(() => runRenderJob({
    items: s.plan.items.filter((i) => i.kind === 'local'), id, ticket, revs: s.revs, alive: () => session === s,
    keyOf: localKey,   // taken before the render: the sound is stored under what it was made for
    render: (item) => makeLocal(s, item),
    adopt: (item, audio, key) => {
      s.buffers.set(item.id, padded(s.context, toBuffer(s.context, audio), s.loop));
      s.localKeys.set(item.id, key); s.failedKeys?.delete(item.id);
      swap(s, item.id, s.buffers.get(item.id));
      if (item.tpl === 'normalize') emit();   // the note on the chip says the new gain
    },
    // the newest render failed: the old sound stays, the block is not "up to date" for these values,
    // and the next change of them tries again (not every 40 ms: refresh() skips the failed values)
    invalidate: (item, key) => { s.localKeys.delete(item.id); (s.failedKeys ||= new Map()).set(item.id, key); },
    report: (error) => toast(error?.message || String(error)),
  }), 150);
}

/** The buffer followed by silence up to `seconds` (the same buffer when it is long enough). */
function padded(context, buffer, seconds) {
  if (!buffer) return buffer;
  const frames = Math.round(seconds * buffer.sampleRate);
  if (buffer.length >= frames) return buffer;
  const channels = padChannels(Array.from({ length: buffer.numberOfChannels }, (_, c) => buffer.getChannelData(c)), frames), out = context.createBuffer(channels.length, frames, buffer.sampleRate);
  channels.forEach((data, c) => out.copyToChannel(data, c));
  return out;
}

function swap(s, id, buffer) {
  const { context } = s, slot = s.slots.get(id), now = context.currentTime;
  const position = s.region ? loopPosition(s, now) : (((now - s.t0) % slot.duration) + slot.duration) % slot.duration;
  const node = context.createBufferSource(), fade = context.createGain();
  node.buffer = buffer; node.loop = true; if (s.region && s.region.start + s.region.length <= buffer.duration) { node.loopStart = s.region.start; node.loopEnd = s.region.start + s.region.length; } fade.gain.value = 0; node.connect(fade).connect(slot.out);
  node.start(now, position % buffer.duration);
  fade.gain.setTargetAtTime(1, now, .008); slot.fade.gain.cancelScheduledValues(now); slot.fade.gain.setTargetAtTime(0, now, .008);
  const old = slot.node, oldFade = slot.fade; try { old.stop(now + .12); } catch { /* ended */ }
  old.onended = () => {   // the crossfade is over: release the retired pair (idempotent, a Stop may have done it already)
    for (const n of [old, oldFade]) { try { n.disconnect(); } catch { /* apart */ } s.disposables = s.disposables.filter((d) => d !== n); }
    s.sources = s.sources.filter((d) => d !== old);
  };
  s.sources.push(node); s.disposables.push(node, fade);
  s.swaps = (s.swaps || 0) + 1;
  if (s.gliding?.delete(id)) emitSoon();   // the exact sound is in: the glide is over
  s.slots.set(id, { node, fade, out: slot.out, duration: buffer.duration });
}

// #2566: the gate of an effect window: a looping buffer of the loop's length drives the gain of the effect's input and output (0 outside the window's bars, 1 inside)
function windowGates(context, span, loopSeconds, s) {
  const secondsAt = songChanges() ? (bar) => songPlaces().secondsAt(bar) - windowStartSeconds(s) : undefined;
  const gate = windowGate(span, { firstBar: liveFirstBar(), barSeconds: barSeconds(s), loopSeconds, sampleRate: context.sampleRate, secondsAt });
  const buffer = context.createBuffer(1, gate.length, context.sampleRate);
  buffer.copyToChannel(gate, 0);
  const node = context.createBufferSource(), into = context.createGain(), from = context.createGain();
  node.buffer = buffer; node.loop = true; into.gain.value = 0; from.gain.value = 0;
  node.connect(into.gain); node.connect(from.gain);
  return { node, into, from };
}

function build(s) {
  const { context, plan } = s, outs = new Map();
  const tap = (id, node) => {
    const splitter = context.createChannelSplitter(2), left = context.createAnalyser(), right = context.createAnalyser();
    left.fftSize = right.fftSize = 1024; node.connect(splitter); splitter.connect(left, 0); splitter.connect(right, 1);
    s.taps.set(id, { left, right, data: new Float32Array(1024) }); s.disposables.push(splitter, left, right);
  };
  // the loop length and the start time are known before the graphs are made: the LFOs of the effects start in step with the loop (live-lfo.mjs)
  const loop = Math.max(0, ...plan.items.filter((i) => i.kind === 'source' || i.kind === 'local').map((i) => s.buffers.get(i.id)?.duration || 0)), when = context.currentTime + .08;
  s.t0 = when; s.loop = loop; s.tracked = new Set();
  // a shorter sound ends in silence, it does not restart inside the loop
  const pads = (item) => (item.kind === 'source' || item.kind === 'local') && !s.drumPlans?.has(item.id) && !playsLive(s, item);
  for (const item of plan.items) if (pads(item)) s.buffers.set(item.id, padded(context, s.buffers.get(item.id), loop));
  const clock = { position: () => (s.loop > 0 ? loopPosition(s, context.currentTime) : 0), loop: () => s.loop, tracked: s.tracked, firstBar: () => liveFirstBar() };
  const curves = { clock, curveNode: lfoNode, tempo: s.tempo };   // the curves of a mixer, a bus and a send
  for (const item of plan.items) {
    const out = context.createGain();
    s.disposables.push(out); outs.set(item.id, out);
    if (item.kind === 'source' || item.kind === 'local') {
      const buffer = s.buffers.get(item.id), voicePlan = s.drumPlans?.get(item.id), fade = context.createGain();
      const node = voicePlan ? createDrumVoice(context, fade, {
        span: () => (s.region ? { start: s.region.start, length: s.region.length } : { start: 0, length: s.loop }),
        positionAt: (time) => loopPosition(s, time),
      })
        : playsLive(s, item) ? s.trackers.source(item.base, item.port, fade) : context.createBufferSource();
      const looped = !voicePlan && !playsLive(s, item);
      if (voicePlan) node.set(voicePlan); else if (looped) { node.buffer = buffer; node.loop = true; }
      if (looped) node.connect(fade);
      fade.connect(out); s.sources.push(node); s.disposables.push(node, fade);
      s.slots.set(item.id, { node, fade, out, duration: buffer.duration });
    } else if (item.kind === 'effect') {
      const input = context.createGain();
      s.disposables.push(input);
      for (const link of item.inputs) outs.get(link.from).connect(input);
      const pre = context.createAnalyser(), post = context.createAnalyser();
      pre.fftSize = post.fftSize = 4096; pre.smoothingTimeConstant = post.smoothingTimeConstant = .7;
      input.connect(pre); out.connect(post); s.disposables.push(pre, post);
      s.spectra.set(item.id, { pre, post, preBins: new Float32Array(pre.frequencyBinCount), postBins: new Float32Array(post.frequencyBinCount), preWave: new Float32Array(2048), postWave: new Float32Array(2048) });
      let into = input, from = out;
      if (item.span) {   // the window's gate loops in step with the sources (s.tracked: a loop region moves it too)
        const gates = windowGates(context, item.span, loop, s);
        input.connect(gates.into); gates.from.connect(out); into = gates.into; from = gates.from;
        s.sources.push(gates.node); s.tracked.add(gates.node); s.disposables.push(gates.node, gates.into, gates.from);
      }
      const graph = liveEffectGraph(context, into, from, item.tpl, paramsOf(item.id), s.tempo, s.impulses.get(item.id), clockOf(clock, item.id), versionOf(item.id));
      if (item.key && graph.keyInput) { outs.get(item.key).connect(graph.keyInput); graph.setKey(true); }   // sidechain: the key take drives the detector
      if (item.key && graph.setVoiceGain) graph.setVoiceGain(s.voiceGains?.has(item.id) ? s.voiceGains.get(item.id) : undefined);
      s.built.set(item.id, { kind: 'effect', graph });
    } else {
      const lanes = Math.max(4, ...item.inputs.map((i) => i.lane + 1)), mixer = item.tpl === 'region-merge' ? regionMergeGraph(context) : item.tpl === 'send'
        ? sendGraph(context, lanes, { ...curves, clock: clockOf(clock, item.id) }) : mixerGraph(context, lanes, { bus: item.tpl === 'bus', ...curves });
      for (const link of item.inputs) outs.get(link.from).connect(mixer.lanes[link.lane]);
      mixer.output.connect(out);
      if (mixer.sendOutput) { const sendOut = context.createGain(); s.disposables.push(sendOut); mixer.sendOutput.connect(sendOut); outs.set(`${item.id}:send`, sendOut); }   // the second output of a send
      s.built.set(item.id, { kind: 'sum', graph: mixer });
    }
    tap(item.id, out);   // every block, sources too, has a left and right meter (the mixer view shows them per input)
  }
  s.liveGain = context.createGain(); s.disposables.push(s.liveGain);   // the chain output; the built take of the target can take its place for an A/B
  outs.get(plan.output).connect(s.liveGain).connect(playbackOutput(context));
  s.sources.forEach((node) => node.start(when));
  if (loopBars()) { s.region = regionOf(s, 0, loopBars(), loop, when); applyRegion(s); }
}

/** Gives every block its parameters: the song's, with a bypass and the local preview on top. Only blocks whose values changed are touched. */
function refresh(force = false) {
  if (!session || session.starting) return;
  for (const id of session.watch) {   // the written value of a local block or a note transform replaces the preview of its knob
    const song = JSON.stringify(paramsOf(id)), seen = session.watchSong?.get(id);
    (session.watchSong ||= new Map()).set(id, song);
    if (seen !== undefined && seen !== song) session.override.delete(id);
  }
  for (const item of session.plan.items.filter((i) => i.kind === 'local')) {
    const key = localKey(item);
    if (session.localKeys.get(item.id) !== key && session.failedKeys?.get(item.id) !== key) {
      session.localKeys.set(item.id, key);
      rerender(session, item.id);
    }
  }
  refreshImpulses(session);
  const inPlan = new Set(session.plan.items.map((i) => i.id));   // only the buses of this audition can solo it; an unrelated branch cannot silence it
  const anySolo = soloInPlan(flat().nodes, inPlan);
  for (const [id, entry] of session.built) {
    const song = paramsOf(id), previous = session.last.get(id);
    if (previous && JSON.stringify(previous.song) !== JSON.stringify(song)) session.override.delete(id);   // the written value has arrived: it replaces the preview
    const params = { ...song, ...(session.override.get(id) || {}) };   // a volume curve goes to the graph as written: it plays the server's curve itself
    if (entry.kind === 'effect' && session.bypass.has(id)) params.enabled = 'off';
    const key = JSON.stringify([params, anySolo]);
    if (!force && previous?.key === key) { session.last.set(id, { key, song }); continue; }
    session.last.set(id, { key, song });
    if (entry.kind === 'effect') entry.graph.update(params); else entry.graph.update(params, { anySolo });
  }
}

/** A knob or fader is being moved: the value is heard at once, and the song is written on release (which clears it). */
// Gliding live variant of rewind and scratch (owner wish 2026-11-12, chunk 2.7b): while a knob of such a block turns, its sound is not yet re-made; the loop of the block slows down like a hand on the record
// (playbackRate, approximate), and when the knob stops the exact re-render is swapped in at the same loop position and the speed is back to 1.
const GLIDE_RATE = { rewind: .6, scratch: .45 };
function glide(s, block) {
  const item = s.plan.items.find((i) => i.id === block && i.kind === 'local' && GLIDE_RATE[i.tpl]), slot = item && s.slots.get(block);
  if (!slot) return;
  const now = s.context.currentTime;
  slot.node.playbackRate.cancelScheduledValues(now); slot.node.playbackRate.setTargetAtTime(GLIDE_RATE[item.tpl], now, .04);
  (s.gliding ||= new Set()).add(block); emitSoon();
}
let emitTimer = 0;
const emitSoon = () => { clearTimeout(emitTimer); emitTimer = setTimeout(emit, 30); };

export function chainPreview(block, name, value) {
  for (const listener of previews) listener(block, name, String(value));
  if (session && session.watch.has(block)) glide(session, block);
  if (!session || !(session.built.has(block) || session.watch.has(block))) return;
  session.override.set(block, { ...(session.override.get(block) || {}), [name]: String(value) });
  refresh();
}

/**
 * Takes the preview of one parameter back: the song's value plays again (also for a value the song does not write,
 * where its default plays).
 */
export function chainRevert(block, name) {
  for (const listener of previews) listener(block, name, null);
  const mine = session?.override.get(block);
  if (!mine || !(name in mine)) return;
  const { [name]: gone, ...rest } = mine;   // eslint-disable-line no-unused-vars
  if (Object.keys(rest).length) session.override.set(block, rest); else session.override.delete(block);
  refresh();
}

/**
 * A/B against the build: the built take of the target block plays in place of the Fuse chain (same place of the loop, a short crossfade); false puts the Fuse chain back.
 * Returns the new state, or null when there is nothing to compare with.
 */
export async function setCompareBuilt(on) {
  const s = session;
  if (!s || s.starting) return null;
  if (!on) {
    const wasPending = (s.compare ||= createCompareGate()).cancel();   // cancels a comparison that is still loading
    if (!s.builtTake) { if (wasPending) emit(); return false; }
    fade(s, s.liveGain, 1); fade(s, s.builtTake.gain, 0);
    const old = s.builtTake;
    s.builtTake = null;
    setTimeout(() => { try { old.node.stop(); old.node.disconnect(); old.gain.disconnect(); } catch { /* gone */ } }, 200);
    emit();
    return false;
  }
  const take = takeOf(s.target);
  if (!take) { toast(`Build ${s.target} first.`); return null; }
  if (s.builtTake) return true;   // one comparison source at most
  const gate = (s.compare ||= createCompareGate()), intent = gate.begin();   // supersedes a load that is still pending
  emit();   // the button shows the pending state (a click on it cancels)
  let buffer;
  try { buffer = await decodedInput(`chain:${take}`, () => fetchTakeAudio(take)); }
  catch (error) { if (session === s && gate.current(intent)) toast(error?.message || String(error)); return null; }
  finally { gate.finish(intent); if (session === s) emit(); }
  if (session !== s || !gate.current(intent)) return null;
  const node = s.context.createBufferSource(), gain = s.context.createGain(), now = s.context.currentTime;
  node.buffer = buffer; node.loop = true; gain.gain.value = 0; node.connect(gain).connect(playbackOutput(s.context));
  // the Fuse chain is late by the look-ahead of its blocks (a limiter); the built sound is delayed by the same amount so the two line up
  node.start(now, (s.region ? loopPosition(s, now - blockLatencyOf(s)) : ((((now - s.t0 - blockLatencyOf(s)) % s.loop) + s.loop) % s.loop)) % buffer.duration);
  s.builtTake = { node, gain };
  applyRegion(s);
  fade(s, s.liveGain, 0); fade(s, gain, 1);
  emit();
  return true;
}
const blockLatencyOf = (s) => [...s.built.values()].reduce((sum, entry) => sum + (entry.graph.latency || 0), 0);
const fade = (s, gain, value) => { const now = s.context.currentTime; gain.gain.cancelScheduledValues(now); gain.gain.setTargetAtTime(value, now, .007); };

/** Bypasses (or brings back) one block of the chain; the block stays in the graph. */
export function setChainBypass(id, on) {
  if (!session) return;
  if (on) session.bypass.add(id); else { session.bypass.delete(id); session.cpuBypassed.delete(id); }
  refresh();
  emit();
}

/** The blocks that a model makes (ace-music, ai-voice, voice-clone, choir) are never built by the Fuse chain: it plays the stored take. When was that take made? Asked once per start. */
const AI_BLOCKS = new Set(['ace-music', 'ai-voice', 'voice-clone', 'choir']);
async function loadTakeTimes(s) {
  s.takeTimes = new Map();
  for (const item of s.plan.items.filter((i) => i.kind === 'source' && AI_BLOCKS.has(i.tpl))) {
    try {
      const response = await fetch(`/api/takes/${encodeURIComponent(item.take)}`, { headers: { 'X-Ample-Token': getToken() } });
      const created = response.ok ? (await response.json()).take?.created : null;
      if (created) s.takeTimes.set(item.id, created);
    } catch { /* offline: no time to show */ }
  }
  if (session === s && s.takeTimes.size) emit();
}

/** Controls (a curve, through maps) that steer parameters of blocks in the chain: evaluated every 40 ms at the loop position and set like a knob that is being moved (plan 2.8). */
function startControls(s) {
  const nodes = flat().nodes.map((n) => ({ id: n.id, tpl: n.tpl, params: n.params }));
  s.controls = controlTargets(nodes, flat().links, (id, param) => s.built.get(id)?.kind === 'effect' && parameterLive(nodes.find((n) => n.id === id)?.tpl, param) === 'param');
  if (!s.controls.length) return;
  // follow: the loudness of the sound that feeds it (a built take of the song), measured once per change of its settings
  const series = new Map();
  const load = (id) => {
    const key = JSON.stringify(effective(id)), link = flat().links.find((l) => l.to === id && l.type === 'audio' && l.inName === 'in' && !l.disabled), take = link && takeOf(link.from);
    series.set(id, { key, data: series.get(id)?.data || null });   // the old series keeps playing until the new one is made
    if (!take) return;
    decodedInput(`chain:${take}`, () => fetchTakeAudio(take)).then((buffer) => {
      if (session !== s) return;
      const data = followSeries(toAudio(buffer), effective(id), { tempo: Number(S.doc?.project?.tempo) || 120, firstBar: 1 });
      if (data && series.get(id)?.key === key) series.set(id, { key, data });
    }).catch(() => {});
  };
  const followAt = (id, out, seconds) => {
    const entry = series.get(id);
    if (!entry || entry.key !== JSON.stringify(effective(id))) { load(id); return series.get(id)?.data ? pick(series.get(id).data, out, seconds) : null; }
    return entry.data ? pick(entry.data, out, seconds) : null;
  };
  const pick = (data, out, seconds) => { const list = out === 'gate' ? data.gate : data.values; return list[Math.min(list.length - 1, Math.max(0, Math.floor(seconds * 1000)))]; };
  const tick = () => {
    if (session !== s || s.starting) return;
    const byId = new Map(flat().nodes.map((n) => [n.id, { id: n.id, tpl: n.tpl, params: effective(n.id) }]));
    const position = loopPosition(s, s.context.currentTime), bar = songBarAt(s, position), seconds = songSecondsAt(s, position);   // the window of a long song starts at its first bar
    let changed = false;
    for (const control of s.controls) {
      // a control steers a block from its own first bar on, as in the build: for one that begins later that is where it begins
      const own = Math.max(1, bar - originNow(control.target) + 1), after = Math.max(0, seconds - secondsBefore(s, control.target));
      const level = chainLevel(control.chain, byId, own, followAt, control.out, after);
      const text = level === null ? null : controlledValue(byId.get(control.target)?.tpl, control.param, level, chainTyped(control.chain, byId));
      if (text === null || s.override.get(control.target)?.[control.param] === text) continue;
      s.override.set(control.target, { ...(s.override.get(control.target) || {}), [control.param]: text }); changed = true;
    }
    if (changed) refresh();
  };
  s.controlTimer = setInterval(tick, 40);
}

function dispose(s) {
  s.stop?.abort();
  clearInterval(s.controlTimer); clearInterval(s.autoTimer); clearTimeout(s.windowTimer);
  s.renders?.forEach((entry) => clearTimeout(entry.timer));   // a render that was only scheduled never starts for a stopped chain
  try { if (s.capacity) { s.capacity.onupdate = null; s.capacity.stop(); } } catch { /* gone */ }
  s.sources.forEach((node) => { try { node.stop(); } catch { /* not started */ } });
  if (s.builtTake) { try { s.builtTake.node.stop(); s.builtTake.node.disconnect(); s.builtTake.gain.disconnect(); } catch { /* gone */ } }
  s.built.forEach((entry) => entry.graph.dispose());
  s.disposables.forEach((node) => { try { node.disconnect(); } catch { /* already apart */ } });
}

/** Stops the chain (the sound stops with it). */
export function stopChain({ quiet = false } = {}) {
  // also cancels a start that is still preparing (the chain it would swap in is not wanted any more)
  if (!quiet) { startGeneration++; pendingTarget = null; preparing?.abort(); preparing = null; }
  if (!session) return;
  const s = session;
  session = null;
  dispose(s);
  if (!quiet) emit();
}

export const chainActive = () => Boolean(session);

// ---- for a sound that is played live through the same effects (keys-chain.js) ----
/** The blocks as the chain reads them, the version of a block, and what a block plays now with values that are not written yet on top. */
export const liveNodes = () => chainNodesNow();
export const liveVersionOf = (id) => versionOf(id);
export const liveParamsOf = (id, over = {}) => effective(id, { override: new Map([[baseId(id), over]]) });
const previews = new Set();
/** Hears a knob that is being turned: (block, name, value), value null when it is taken back. Returns the way to stop. */
export const onChainPreview = (listener) => { previews.add(listener); return () => previews.delete(listener); };

setExternalPlayer({ playing: () => Boolean(session) && !session.starting, take: () => (session ? `chain:${session.target}` : null), stop: () => stopChain(),
  time: () => (session?.context && session.loop > 0 ? loopPosition(session, session.context.currentTime) : 0), duration: () => (session?.loop || 0) });

// the song changed: a different set of blocks or takes builds the graph again (from the start); a changed value is only handed to its block
/**
 * Only the takes of some sources are other ones (a layer was rebuilt): their new sound replaces the old one at the same place of the loop, and the chain keeps its clock, its loop and its region.
 * Returns false when the new sound cannot take the place of the old one (another length): the caller then starts the chain again and says so (issue 275).
 */
async function adoptTakes(s, plan, changed) {
  const fresh = new Map();
  for (const item of changed) {
    const buffer = await decodedInput(`chain:${item.take}${item.role ? `:${item.role}` : ''}`, () => fetchTakeAudio(item.take, item.role));
    if (Math.abs(buffer.duration - (s.buffers.get(item.id)?.duration || 0)) > 0.01) return false;
    fresh.set(item.id, buffer);
  }

  if (session !== s || s.starting) return true;   // another chain took over meanwhile: nothing to adopt
  for (const [id, buffer] of fresh) { s.buffers.set(id, buffer); swap(s, id, buffer); }
  s.plan = plan;
  s.signature = signatureOf(plan);
  // the blocks that work on the new sound are made again from it
  for (const item of plan.items.filter((i) => i.kind === 'local')) {
    const leaves = upstreamOf(plan, item.inputs).leaves;
    if (item.inputs.some((link) => fresh.has(link.from)) || leaves.some((id) => fresh.has(id))) s.localKeys.delete(item.id);
  }

  return true;
}

subscribe(() => {
  if (!session || session.starting) return;
  if (session.adopting) return;   // a rebuilt sound is being put in: the next change is looked at when it is in
  const plan = planNow(session.target);
  // a block upstream changed after its sound was built (the editor drops its take): keep playing the old build, say so, and wait for the next build (8.1)
  const lost = session.plan.items.filter((i) => i.kind === 'source' && !takeOf(i.id)).map((i) => i.id);
  if (!plan.ok && lost.length) {
    const before = [...(session.stale || [])].sort().join();
    session.stale = new Set(lost);
    if (before !== lost.slice().sort().join()) emit();
    refresh();
    return;
  }
  if (!plan.ok) { stopChain(); refuse(plan.reason); return; }
  if (session.stale) { session.stale = null; emit(); }
  if (signatureOf(plan) !== session.signature) {
    const sources = pendingTarget && pendingTarget !== session.target ? null : changedSources(session.plan, plan);
    if (sources && sources.length) {
      const current = session;
      current.adopting = true;
      adoptTakes(current, plan, sources).then((done) => {
        current.adopting = false;
        if (done) { refresh(true); emit(); return; }
        toast('The rebuilt sound has another length than the one that plays: the chain starts again from the beginning.');
        startSession(current.target).then((started) => { if (started && session === started) { started.bypass = new Set(current.bypass); refresh(true); emit(); } });
      }).catch((error) => { current.adopting = false; toast(error?.message || String(error)); });
      return;
    }

    const target = pendingTarget || session.target, bypass = new Set(session.bypass);
    const wanted = target === session.target ? plan : planNow(target);
    // this song state already failed to start: the old chain plays on, no new try (and no new notice) until the song changes again
    if (wanted.ok && failedAlready(failedStart, target, signatureOf(wanted))) { refresh(); return; }
    startSession(target).then((started) => {
      if (started && session === started) { bypass.forEach((id) => started.bypass.add(id)); refresh(true); emit(); }
    });
    return;
  }
  refresh();
});
document.addEventListener('ample:open', () => stopChain());

/** The parameters a control has set on a block of the running chain (tests and the status line), or null. */
export const controlledParams = (id) => (session?.controls?.some((c) => c.target === id) ? { ...(session.override.get(id) || {}) } : null);

/** Tests: how many hits the drums block of the running chain has queued as a plan (0 when it plays as a rendered loop). */
/** Tests: the audio buffer a source or local block of the running chain loops (the window of a long song), and the volume gain the graph is given now (automation read at the song position). */
export const chainBuffer = (id) => session?.buffers.get(id) || null;
export const chainGain = (id) => (session ? String(withAuto(id, effective(id)).gain ?? '') : '');
export const chainDrumHits = (id) => session?.slots.get(id)?.node.hitCount ?? 0;
