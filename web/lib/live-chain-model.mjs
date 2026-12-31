// The Fuse chain of a song: which blocks lie between the built sounds and a chosen block, in the order they must be built into one Web Audio graph. Pure (no audio), so the
// walk is tested in node. Effects with a live graph run live; mixers and buses sum; any other block with audio out must have a built take, which is looped as a source.
// The song text stays the truth: the plan is made again from the flat graph whenever blocks or links change.
import { CLOCK_EFFECTS } from './clock-effects.mjs';
import { channelSteered, channelsMove } from './mix-channels.mjs';
import { playsOnTempoMap, playsOnClockChain, playsOnClockSourceChain, playsOnClockEffectChain, playsOnClockFileChain } from './tempo-map-play.mjs';
import { selectPreviewVoice } from './clientside-note-preview.mjs';
import { clipControllers, clipLevels } from './preview-note-sources.mjs';
import { sequencePreviewPlan } from './clientside-sequencer.mjs';
import { renderLinksAsAudio } from './loop-place.mjs';
import { bareExpression, looksLikeExpression } from './control-expression.mjs';
import { isAutomation } from './automation-model.mjs';
import { blockVersion } from './drum-grid.mjs';
import { playedParams } from './ample-steps.mjs';
import { listensToKey } from './sound-words.mjs';
import { kitOf } from './clientside-drums.mjs';
import { isTableKit } from './drum-kit-names.mjs';

// the effects with a crop line (EffectWindow.Types in src/Ample.Language): an effect with at/for after a mixer plays only its own bars from ample 3
export const WINDOW_TYPES = new Set(['autotune', 'basskit', 'bitcrusher', 'chop', 'chorus', 'compressor', 'convolution', 'cut', 'deesser', 'delay', 'denoise',
  'distortion', 'duck', 'eq', 'fade', 'filter', 'flanger', 'galactic', 'gate', 'granular', 'limiter', 'mda-leslie', 'mda-loudness', 'mda-subsynth', 'meter',
  'normalize', 'orbitkick', 'pan', 'peq', 'phaser', 'pitch', 'reverb', 'reverse', 'rewind', 'ringmod', 'scratch', 'shift', 'stretch', 'talkbox', 'tape',
  'tremolo', 'trim', 'volume', 'width']);

const keyed = (node, version) => (node.tpl === 'gate' || node.tpl === 'limiter') && version !== undefined && listensToKey(playedParams(node, {}, version));

const LEGACY_WINDOW = 'ample-legacy-v0.2.2';

/**
 * Whether a node is an effect that plays only its own bars in the build (twin of EffectWindow.Of): a type with a crop line, with at/for, that reads a mixer, a bus or the
 * master (through effects), in a block of ample 3 or later or with crop own. The browser preview has no such window: the chain refuses it with a reason.
 */
export function effectWindowOf(node, byId, links, version) {
  const type = String(node?.tpl || '').split(' ')[0];
  if (!WINDOW_TYPES.has(type) || !Array.isArray(node.parts) || node.parts.length === 0) return false;
  const written = String(node.params?.crop ?? '').split('#')[0].trim().replace(/^"|"$/g, '').trim();
  if (written ? written === LEGACY_WINDOW : blockVersion(node, version) < 3) return false;
  const seen = new Set();
  for (let at = node; at && !seen.has(at.id);) {
    seen.add(at.id);
    const link = links.find((l) => l.to === at.id && l.type === 'audio' && !l.disabled && l.inName === 'in');
    const up = link ? byId.get(link.from) : null;
    if (!up) return false;
    if (up.tpl === 'mixer' || up.tpl === 'bus' || up.tpl === 'master') return true;
    at = up;
  }
  return false;
}

/** The bars an effect window covers (EffectWindow.Of): from the first bar of its first part to the end of its last, gaps included; null without a part of known length. */
export function effectWindowBars(node) {
  const parts = (node?.parts || []).filter((p) => Number(p.length) > 0 && Number(p.at) > 0);
  if (!parts.length) return null;
  return { first: Math.min(...parts.map((p) => Number(p.at))), end: Math.max(...parts.map((p) => Number(p.at) + Number(p.length))) };
}

/**
 * The gate of an effect window over one loop of the chain (#2566): 1 for the samples inside the window's bars, 0 outside. The loop starts at song bar firstBar.
 * @param {{ first: number, end: number }} span the bars of the window
 * @param {{ firstBar: number, barSeconds: number, loopSeconds: number, sampleRate: number, secondsAt?: (bar: number) => number }} loop
 */
export function windowGate(span, { firstBar, barSeconds, loopSeconds, sampleRate, secondsAt = (bar) => (bar - firstBar) * barSeconds }) {
  const frames = Math.max(1, Math.round(loopSeconds * sampleRate)), gate = new Float32Array(frames);
  const from = Math.max(0, Math.round(secondsAt(span.first) * sampleRate)), to = Math.min(frames, Math.round(secondsAt(span.end) * sampleRate));
  gate.fill(1, from, Math.max(from, to));
  return gate;
}

/**
 * Whether the fader of a bus or mixer, or the level or pan of one input of a mixer, a bus or a send, moves in a way the live sum cannot follow: a connected control, an expression, or a fade on the
 * fader (which the build refuses). A curve is played by the graph (mixerGraph).
 */
export function movingMixFader(node, id, links) {
  if (SUM_TYPES.has(node.tpl) && channelSteered(node.params, links, id)) return true;
  if (node.tpl !== 'bus' && node.tpl !== 'mixer') return false;
  const text = bareExpression(node.params?.fader);
  return Array.isArray(node.params?.fader) || /^fade(in|out)\s*\(/.test(text) || looksLikeExpression(text)
    || links.some((l) => l.to === id && l.type === 'control' && !l.disabled && l.inName === 'fader');
}

/** Whether the browser can play the lanes of a sequencer block itself: an inline sequence of plain tone channels (square, saw, triangle), as the build preview. */
export function sequencerLocal(params = {}) {
  const plan = String(params.sequence || '').trim() ? sequencePreviewPlan(params.sequence, params.lanes, 1, 1, 4) : null;
  return Boolean(plan && plan.channels.every(({ channel }) => ['square', 'saw', 'triangle'].includes(channel.settings.wave || (channel.type === 'bass' ? 'saw' : channel.type === 'piano' ? 'triangle' : 'square'))));
}

/** Block types that have a persistent live graph (studio/preview/audio.js liveEffectGraph) and can sit in a chain (convolution loads its impulse response in the chain, plan 2.3). */
/** A pitch block with method repsycho plays live (the mda RePsycho! twin in the dynamics worklet) when its values are fixed and it lowers, as the build takes it. */
export function liveRePsycho(node) {
  const p = node?.params ?? {};
  return node?.tpl === 'pitch' && String(p.method ?? '').trim() === 'repsycho' && String(p.enabled ?? 'on').trim() !== 'off'
    && !['semitones', 'decay', 'threshold', 'hold', 'mix', 'quality'].some((name) => isAutomation(p[name])) && !(Number.parseFloat(String(p.semitones ?? '0')) > 0);
}
export const CHAIN_EFFECTS = new Set(['volume', 'eq', 'peq', 'filter', 'compressor', 'duck', 'distortion', 'delay', 'reverb', 'convolution', 'chorus', 'tremolo', 'mda-leslie', 'mda-loudness', 'mda-subsynth', 'pan', 'width', 'phaser', 'flanger', 'gate', 'limiter', 'deesser', 'bitcrusher', 'basskit', 'orbitkick', 'reverb nectar', 'galactic', 'tape', 'talkbox', 'master']);
/** Instruments that play the notes of a midi-clip (through the five note transforms) and that the browser renders itself: synth, piano, bass, guitar and the pitched sample sets (plan 3.4, 3.5). */
export const NOTE_INSTRUMENTS = new Set(['synth', 'piano', 'bass', 'guitar']);
export const SUM_TYPES = new Set(['mixer', 'bus', 'send', 'region-merge']);   // a send has two outputs: `through` (its own id) and `send` (id:send); a region merge adds the body of a loop and its processed seam (issue 79)
/** Buffer operations on a sound that is a buffer already (a built take or another local block): re-made in the browser when a knob moves, swapped in without a gap. */
/**
 * The curves (auto, lfo, env, fadein, fadeout) the live graph of an effect plays itself (web/app/studio/preview/audio.js): a volume's gain and fader
 * (volume-auto.mjs), a pan (live-pan-auto.mjs), a convolution's mix and level. A curve on any other value of a chain effect plays the block's take.
 */
export const FOLLOWED_CURVES = { volume: ['gain', 'fader'], pan: ['pan'], convolution: ['mix', 'level'] };

export const LOCAL_OPS = new Set(['cut', 'fade', 'shift', 'reverse', 'chop', 'rewind', 'scratch', 'normalize', 'pitch', 'stretch', 'granular', 'denoise', 'trim', 'autotune']);
/** Buffer blocks with several inputs or none (plan local-preview 2.5): made in the browser from the sounds they work on, or from a file of the project. Splitter is one item per used output (id `splitter:left`). */
export const LOCAL_BUFFERS = new Set(['click', 'import-audio', 'ambience', 'join', 'crossfade', 'splitter']);
/** Blocks that pass the sound on unchanged (a Meter measures and reports, its audio out is its audio in): the plan looks through them, so adding one changes nothing of the audio graph. */
export const PASS_THROUGH = new Set(['meter']);
/** The id of the block behind a plan id (a splitter output `s:left` is the block `s`). */
export const baseId = (id) => String(id).split(':')[0];
/** The five note transforms between a midi-clip and an instrument; they are plain functions of the note list. */
export const MIDI_TRANSFORMS = new Set(['transpose', 'chord', 'quantize', 'midi-humanize', 'arpeggiator', 'strum', 'marbles']);

/** The notes feeding an instrument: { clip, transforms: [{ id, tpl }] } (transforms from the clip towards the instrument), or null when the walk ends anywhere but a midi-clip. */
export function midiChain(id, byId, links) {
  const transforms = [];
  let current = id;
  for (let guard = 0; guard < 16; guard++) {
    const link = links.find((l) => l.to === current && l.type === 'midi' && l.inName === 'notes' && !l.disabled);
    const from = link && byId.get(link.from);
    if (!from) return null;
    if (from.tpl === 'midi-clip') return { clip: from.id, transforms: transforms.reverse() };
    if (from.tpl === 'fire') {   // notes made from a control (a follow of a sound, or a curve): plan 2.8
      const control = links.find((l) => l.to === from.id && l.type === 'control' && (l.inName === 'input' || l.inName === 'in') && !l.disabled);   // the port of map is `input`
      const source = control && byId.get(control.from);
      if (!source || !['follow', 'curve'].includes(source.tpl)) return null;
      return { clip: from.id, fire: { source: source.id, tpl: source.tpl }, transforms: transforms.reverse() };
    }
    if (!MIDI_TRANSFORMS.has(from.tpl)) return null;
    transforms.push({ id: from.id, tpl: from.tpl });
    current = from.id;
  }
  return null;
}

/** The same for an instrument the browser plays from its notes: null also when the clip writes a volume, expression or pan, which only the built take has (#3152). */
export function playedChain(id, byId, links) {
  const chain = midiChain(id, byId, links);
  return chain && clipLevels(byId.get(chain.clip)?.params).length === 0 ? chain : null;
}

/** Whether a compressor 1.x uses the law the live worklet does not follow: mode nectar, reduction db or a knee (as usesCompressorLaw). */
export function compressorLaw(params) {
  const word = (v) => String(v ?? '').replace(/"/g, '').trim();
  if (word(params.enabled) === 'off') return false;
  return word(params.mode) === 'nectar' || word(params.reduction) === 'db' || Math.round((Number.parseFloat(word(params.knee)) || 0) * 100) > 0;
}

/**
 * The nodes of flat() as the planner reads them: hasSections marks a 2.0 block (graph.js), which plays its built take, not a 1.x voice or live graph.
 * onlyVoice(id): true when the sections of a drums block are all voice sections (the live drums play those); other sections are built by the server.
 */
// liveOf(id): the knobs of a block's live form read from its sections (a chorus 2.0 StereoEnsemble, a reverb 2.0 Freeverb room), or null; kcityOf(id) likewise for a kCyberCity room
export const chainNodes = (nodes, onlyVoice = () => true, liveOf = () => null, kcityOf = () => null) => nodes.map((n) => ({
  id: n.id, tpl: n.tpl, params: n.params, hasSections: Boolean(n.hasSections), ...(n.nectar ? { nectar: n.nectar } : {}),
  ...(Array.isArray(n.parts) && n.parts.length ? { parts: n.parts } : {}), ...(n.ampleVersion != null ? { ampleVersion: n.ampleVersion } : {}),
  // a chorus 2.0 with voices { model stereo-ensemble } has a live form (ensemble-worklet.mjs): its knobs, read from its sections
  ...(n.tpl === 'chorus' && n.hasSections && liveOf(n.id) ? { ensemble: liveOf(n.id) } : {}),
  // a reverb 2.0 with room { model freeverb } has a live room (freeverb-worklet.mjs): its knobs, read from its sections
  ...(n.tpl === 'reverb' && n.hasSections && liveOf(n.id) ? { freeverb: liveOf(n.id) } : {}),
  ...(n.tpl === 'reverb' && n.hasSections && kcityOf(n.id) ? { kcybercity: kcityOf(n.id) } : {}),
  ...(n.tpl === 'drums' && n.hasSections && !onlyVoice(n.id) ? { serverSections: true } : {}),
}));

const laneOf = (name) => { if (name === 'body') return 0; if (name === 'region') return 1; const m = /^in(\d+)$/.exec(name || ''); return m ? Number(m[1]) - 1 : -1; };

/**
 * planChain({ nodes, links, target, takeOf, songVersion, mapped })
 *  nodes: [{ id, tpl, params }], links: flat().links, takeOf(id): the built take of a block or a falsy value.
 *  onFirstFrames(id): whether the build lays the sounds of a block on their first frames and not on the bars they lie in (laysOnFirstFrames): it plays its built take.
 * Returns { ok: true, items, output, sources } or { ok: false, reason }.
 *  items (dependencies first): { id, kind: 'source' | 'effect' | 'sum', tpl, take?, inputs: [{ from, lane }] } with lane = the mixer lane, or 0 for an effect.
 */
export function planChain({ nodes, links, target: requested, takeOf, songVersion, mapped = false, onFirstFrames = () => false }) {
  // mapped: the song has later tempos or meters. Instruments, patterns and what counts bars play their built sound, which follows them (tempo-map-play.mjs); a tracker
  // follows them itself (tracker-host/tempo-map.mjs)
  const onMap = new Set(mapped ? nodes.filter((node) => playsOnTempoMap(node) && !links.some((l) => l.to === node.id && l.type === 'control' && !l.disabled)).map((node) => node.id) : []);
  links = renderLinksAsAudio(nodes, links);   // an effect on the render port of another works on the sound of that one
  // the effects 2.0 (delay, reverb, width) have no live graph: they play from their take, as a type without one
  const withSections = ['delay', 'reverb', 'width', 'compressor', 'chorus', 'peq', 'eq', 'limiter', 'gate', 'distortion', 'bitcrusher'];
  // a reverb with room { model nectar } has a live form (the knobs read from the song text by the chain: node.nectar); another reverb 2.0 plays its take
  nodes = nodes.map((node) => (node.tpl === 'reverb' && node.hasSections && node.nectar ? { ...node, tpl: 'reverb nectar' } : node));
  // except the StereoEnsemble (voices { model stereo-ensemble }) and the Freeverb room (room { model freeverb } without a freeze curve): the browser runs
  // them live, as the offline render does (liveEnsemble, liveFreeverb)
  const ensemble = (node) => node.tpl === 'chorus' && node.hasSections && node.ensemble;
  const freeverb = (node) => node.tpl === 'reverb' && node.hasSections && node.freeverb;
  const kcybercity = (node) => node.tpl === 'reverb' && node.hasSections && node.kcybercity;   // the kCyberCity room likewise (its own worklet)
  nodes = nodes.map((node) => (ensemble(node) ? { ...node, tpl: 'chorus ensemble' }
    : freeverb(node) ? { ...node, tpl: node.freeverb.alien ? 'reverb alien' : 'reverb freeverb' }
    : kcybercity(node) ? { ...node, tpl: 'reverb kcybercity' }
    : (node.hasSections && withSections.includes(node.tpl)) ? { ...node, tpl: `${node.tpl} 2.0` } : node));
  // the live compressor follows only the plain law: mode nectar, reduction db or a knee play from the take (as StreamingEffects.TakeReason)
  nodes = nodes.map((node) => (node.tpl === 'compressor' && compressorLaw(node.params || {}) ? { ...node, tpl: 'compressor law' } : node));
  const byId = new Map(nodes.map((node) => [node.id, node]));
  if (!byId.has(requested)) return { ok: false, reason: 'This block is not on the board.' };
  let target = requested;
  const items = [], seen = new Set(), visiting = new Set(), notes = [];
  // what a link carries away from a block: a splitter has two outputs, each its own item
  const audioIn0 = (id) => links.filter((link) => link.to === id && link.type === 'audio' && !link.disabled && !link.expression);
  // a link that comes from a pass-through block is the link that block reads from, followed back until a real block is reached
  const resolveLink = (link) => {
    let current = link;
    for (let guard = 0; guard < 16; guard++) {
      const from = byId.get(current.from);
      if (!from || !PASS_THROUGH.has(from.tpl)) return current;
      const inner = audioIn0(from.id).find((l) => l.inName === 'in' || l.inName === 'audio');
      if (!inner) return current;
      current = inner;
    }
    return current;
  };
  const sourceOf = (raw) => sourceOfDirect(resolveLink(raw));
  const sourceOfDirect = (link) => {
    const tpl = byId.get(link.from)?.tpl;
    if (tpl === 'splitter') return `${link.from}:${link.outName === 'right' ? 'right' : 'left'}`;
    if (tpl === 'import-audio' && link.outName === 'body') return `${link.from}:body`;
    if (tpl === 'import-audio' && link.outName === 'loop-region') return `${link.from}:region`;
    if (tpl === 'sequencer') return `${link.from}:${link.outName || 'mix'}`;
    if (tpl === 'tracker') return `${link.from}:${/^lane\d$/.test(link.outName || '') ? link.outName : 'mix'}`;
    if (tpl === 'send' && link.outName === 'send') return `${link.from}:send`;
    return link.from;
  };
  const audioIn = (id) => links.filter((link) => link.to === id && link.type === 'audio' && !link.disabled && !link.expression);
  // a region (the seam of a loop) goes through an effect as the sound it is, and only a region merge turns it back into audio (issue 79)
  const regionIn = (id) => links.filter((link) => link.to === id && link.type === 'region' && !link.disabled && !link.expression);
  const BUFFER_KINDS = new Set(['source', 'local']);
  // a block the browser can make itself returns a function that adds it: it answers undefined when done, a text when something upstream is wrong, or null to use the built take
  const localItem = (node, planId = node.id) => {
    const id = node.id, params = node.params || {};
    if (node.tpl === 'silence') return () => { seen.add(id); items.push({ id, kind: 'local', tpl: 'silence', inputs: [] }); };
    if (node.tpl === 'click') return () => { seen.add(id); items.push({ id, kind: 'local', tpl: 'click', inputs: [] }); };
    if (node.tpl === 'import-audio' || node.tpl === 'ambience') {
      if (!String(params.file || '').replace(/^"|"$/g, '').trim()) return null;
      const port = node.tpl === 'import-audio' ? planId.split(':')[1] : '';   // the whole loop, its body or its seam: each is its own sound
      return () => { seen.add(planId); items.push({ id: planId, kind: 'local', tpl: node.tpl, inputs: [], ...(port ? { base: id, port } : {}) }); };
    }
    if (node.tpl === 'join' || node.tpl === 'crossfade' || node.tpl === 'splitter' || node.tpl === 'vocoder') {
      const links = audioIn(id).filter((l) => (node.tpl === 'splitter' ? (l.inName === 'in' || l.inName === 'audio') : node.tpl === 'crossfade' ? l.inName === 'a' || l.inName === 'b' : node.tpl === 'vocoder' ? l.inName === 'modulator' || l.inName === 'carrier' : /^(in|audio)\d+$/.test(l.inName)));
      if (!links.length) return null;
      if (links.some((l) => !byId.get(resolveLink(l).from))) return null;   // after an effect or a mixer its input is the sound of the chain up to there, rendered when it is needed
      return () => {
        const inputs = [];
        for (const l of links) {
          const problem = visit(sourceOf(l));
          if (problem) return problem;
          inputs.push({ from: sourceOf(l), lane: node.tpl === 'vocoder' ? (l.inName === 'carrier' ? 1 : 0) : node.tpl === 'crossfade' ? (l.inName === 'b' ? 1 : 0) : node.tpl === 'join' ? Number(/\d+/.exec(l.inName)[0]) - 1 : 0 });
        }
        seen.add(planId); items.push({ id: planId, base: id, kind: 'local', tpl: node.tpl, inputs, ...(node.tpl === 'splitter' ? { port: planId.split(':')[1] } : {}) });
      };
    }
    if (CLOCK_EFFECTS.has(node.tpl) && mapped && playsOnClockEffectChain(node, planId, links)) {
      // a synced tremolo or a fade block of a song with later tempos or meters: made here from the sound that comes into it, on the clock (tempo-map-play.mjs)
      const from = audioIn(id).filter((l) => l.inName === 'in');
      if (from.length !== 1 || !byId.get(resolveLink(from[0]).from)) return null;
      return () => {
        const problem = visit(sourceOf(from[0]));
        if (problem) return problem;
        seen.add(planId); items.push({ id: planId, base: id, kind: 'local', tpl: node.tpl, inputs: [{ from: sourceOf(from[0]), lane: 0 }] });
        return null;
      };
    }
    if (node.tpl === 'drums') {
      const kit = kitOf(params);
      if (kit !== 'legacy' && !isTableKit(kit)) return null;   // the old kit and the kits made of voices play here; a sample kit is the server's
      if (node.serverSections) return null;   // sections other than voice: the built take (live-local.js refuses them)
      return () => { seen.add(id); items.push({ id, kind: 'local', tpl: 'drums', inputs: [] }); };
    }
    if (node.tpl === 'sequencer') {
      if (!sequencerLocal(params)) return null;   // a sequence file, samples or other voices: the built take
      return () => { seen.add(planId); items.push({ id: planId, base: id, kind: 'local', tpl: 'sequencer', inputs: [], port: planId.split(':')[1] || 'mix' }); };
    }
    if (node.tpl === 'tracker') {
      // the notes input is played here when its clip can be read here; a module with plugins, or one that cannot be read, plays its built take (live-chain.js)
      const played = links.some((l) => l.to === id && l.type === 'midi' && l.inName === 'notes' && !l.disabled), chain = played ? midiChain(id, byId, links) : null;
      if (played && !chain) return null;
      // on the clock of a song with later tempos or meters: the notes as the clip has them, and nothing that steers the block; else its built take
      if (mapped && ((chain && (chain.fire || chain.transforms.length > 0)) || links.some((l) => l.to === id && l.type === 'control' && !l.disabled))) return null;
      const take = takeOf(id), port = planId.split(':')[1] || 'mix';
      return () => { seen.add(planId); items.push({ id: planId, base: id, kind: 'local', tpl: 'tracker', inputs: [], port, ...(chain ? { midi: chain } : {}), ...(take ? { take } : {}) }); };
    }
    // a sampler 2.0: the Fuse renderer is the 1.x voice with flat parameters (no play, slices or zones), so it plays its built take
    // on the clock of a song with later tempos the twin of the 2.0 reads its sections (clock-instruments.mjs)
    if (node.hasSections && node.tpl === 'sampler' && !(mapped && playsOnClockChain(node, id, links, byId))) return null;
    // a synth 2.0 (plan instrument-depth ID15): the twin of the 2.0 engine (clientside-synth2.mjs), the one the "Build and play preview" uses
    if (node.hasSections && node.tpl === 'synth') {
      const chain = playedChain(id, byId, links);
      if (!chain || params.enabled === 'off') return null;
      // its take, when there is one, plays where the twin refuses (synth2-take-fallback.mjs)
      const take = takeOf(id);
      return () => { seen.add(id); items.push({ id, kind: 'local', tpl: 'synth', inputs: [], midi: chain, voice: 'synth2', ...(take ? { take } : {}) }); };
    }
    if (node.tpl === 'gm') {
      // the browser twin of the SoundFont player (sf2-twin-*.mjs) on a subset of the font with this preset; its send and chorus outputs, a clip with
      // controller lanes (controls), an engine other than integer or a block with sections play the built take
      const chain = playedChain(id, byId, links), word = (v) => String(v ?? '').replace(/"/g, '').trim();
      if (!chain || node.hasSections || word(params.enabled) === 'off' || !['', 'integer'].includes(word(params.engine))) return null;
      if (links.some((l) => l.from === id && !l.disabled && (l.outName === 'send' || l.outName === 'chorus'))) return null;
      if (clipControllers(byId.get(chain.clip)?.params).length) return null;
      return () => { seen.add(id); items.push({ id, kind: 'local', tpl: 'gm', inputs: [], midi: chain, voice: 'sf2-twin' }); };
    }
    if (NOTE_INSTRUMENTS.has(node.tpl)) {
      const voice = selectPreviewVoice({ node }, {});
      const chain = playedChain(id, byId, links);
      if (!chain || !voice.local || voice.kind === 'fallback' || params.enabled === 'off') return null;   // humanize, a server SoundFont or a missing clip: the built take
      if (node.tpl === 'synth' && isAutomation(params.detune)) return null;   // a curve on the detune: the built take
      return () => { seen.add(id); items.push({ id, kind: 'local', tpl: node.tpl, inputs: [], midi: chain, voice: voice.kind }); };
    }
    if (node.tpl === 'midi') {
      // the direct audio of a midi file: the whole file through the pack General MIDI SoundFont in the browser (4.8); a project SoundFont or no file: the built take
      if (!String(params.file || '').replace(/^"|"$/g, '').trim() || audioIn(id).length) return null;
      return () => { seen.add(id); items.push({ id, kind: 'local', tpl: 'midi', inputs: [] }); };
    }
    if (node.tpl === 'sampler') {
      const chain = playedChain(id, byId, links);
      if (!chain || !String(params.file || '').replace(/^"|"$/g, '').trim()) return null;
      return () => { seen.add(id); items.push({ id, kind: 'local', tpl: 'sampler', inputs: [], midi: chain }); };
    }
    if (LOCAL_OPS.has(node.tpl)) {
      const link = audioIn(id).find((l) => l.inName === 'in');
      if (!link) return null;
      if (!byId.get(resolveLink(link).from)) return null;
      // an Autotune with a Melody input follows notes the Fuse chain does not resolve: it plays its built take (the song preview and the build follow the notes)
      if (node.tpl === 'autotune' && links.some((l) => l.to === id && l.type === 'midi' && l.inName === 'target' && !l.disabled)) return null;
      return () => {
        const problem = visit(sourceOf(link));
        if (problem) return problem;
        seen.add(id); items.push({ id, kind: 'local', tpl: node.tpl, inputs: [{ from: sourceOf(link), lane: 0 }] });
      };
    }
    return null;
  };
  const visit = (requested) => {
    const id = byId.get(baseId(requested))?.tpl === 'send' ? baseId(requested) : requested;   // both outputs of a send come from the one block
    // a send that plays its take is a source for each of its outputs; one that is summed live is there once
    if (seen.has(requested) || (seen.has(id) && items.some((item) => item.id === id && item.kind !== 'source'))) return null;
    if (visiting.has(id)) return 'The blocks are connected in a loop.';
    const node = byId.get(baseId(id));
    if (!node) return `Unknown block ${id}.`;
    // an effect with at/for after a mixer plays only its own bars from ample 3 (#2566): a live effect gets a gate on its input and output for those bars (live-chain.js)
    const span = songVersion !== undefined && effectWindowOf(node, byId, links, songVersion) ? effectWindowBars(node) : null;
    // a curve the live graph does not follow (it reads the value once, so a curve is its default there) has no live form: its built take plays
    // (the build follows the curve per sample); FOLLOWED_CURVES are the ones the graph plays itself
    const crushCurve = CHAIN_EFFECTS.has(node.tpl) && Object.entries(node.params || {})
      .some(([name, value]) => isAutomation(value) && !(FOLLOWED_CURVES[node.tpl] || []).includes(name));
    // a bus or mixer whose fader is moved by a control or an expression is not summed live: its built take plays. Its curves are played by the graph
    // the StereoEnsemble and the Freeverb, kCyberCity and AlienSpaceship rooms: a chorus and reverbs with their own worklet
    const chained = CHAIN_EFFECTS.has(node.tpl) || liveRePsycho(node) || node.tpl === 'chorus ensemble' || node.tpl === 'reverb freeverb'
      || node.tpl === 'reverb kcybercity' || node.tpl === 'reverb alien';
    const loose = onFirstFrames(baseId(id));
    const effect = chained && !crushCurve && !loose && (!mapped || onMap.has(baseId(id)));
    // in a song with later tempos a curve counts bars that are not all as long: the built take plays there, as for an effect with a curve
    const curved = SUM_TYPES.has(node.tpl) && (channelsMove(node.params) || isAutomation(node.params?.fader) || (node.tpl === 'bus' && isAutomation(node.params?.gain)));
    const sum = SUM_TYPES.has(node.tpl) && !loose && !movingMixFader(node, id, links) && !(mapped && curved);
    // a window on an effect the browser plays from its built take: that take holds only the window's bars and would loop from the start, not at its bar
    if (span && !effect) return `${baseId(id)} has at/for after a mixer: from ample 3 it plays only its own bars, which the browser preview plays only for an effect it runs live.`;
    if (!effect && !sum) {
      // a song with later tempos or meters: the synth and the bass the browser plays on the clock of the song (tempo-map-play.mjs) are made here; the rest plays its built take
      const onClock = mapped && (playsOnClockChain(node, id, links, byId) || playsOnClockSourceChain(node, id, links) || playsOnClockEffectChain(node, id, links)
        || playsOnClockFileChain(node, id, links));
      const local = loose || (mapped && !['splitter', 'tracker'].includes(node.tpl) && !onClock) ? null : localItem(node, id);
      if (local) {
        const problem = local();
        if (!problem && onClock) { const item = items.find((i) => i.id === id && i.kind === 'local'); if (item) item.onClock = true; }
        return problem || null;
      }
      if (node.tpl === 'import-audio' && id !== baseId(id)) return `${baseId(id)} has no file the browser can read, so the ${id.split(':')[1]} of its loop is not heard in the Fuse chain.`;
      const take = takeOf(baseId(id));
      if (!take) return `Build ${baseId(id)} first.`;   // the Fuse chain loops built takes and never builds by itself
      // a lane of a sequencer or a tracker is its own audio of the take (role lane2); the plain take is the mix of all lanes
      const lane = (node.tpl === 'sequencer' || node.tpl === 'tracker') && /^lane\d+$/.test(id.split(':')[1] || '') ? id.split(':')[1] : '';
      // each output of a send is a sound of its own in the take
      const own = node.tpl === 'send' ? requested : id, role = lane || (node.tpl !== 'send' ? '' : own.endsWith(':send') ? 'send' : 'through');
      seen.add(own); items.push({ id: own, kind: 'source', tpl: node.tpl, take, ...(role ? { role } : {}), inputs: [] });
      return null;
    }
    visiting.add(id);
    const regions = node.tpl === 'region-merge' ? regionIn(id) : effect && !audioIn(id).some((l) => l.inName === 'in') ? regionIn(id).map((l) => ({ ...l, inName: 'in' })) : [];
    const incoming = [...audioIn(id), ...regions], inputs = [];
    let key = null;
    for (const link of incoming) {
      // the sidechain of a compressor and the voice of a talkbox: the take is built into the chain like a source and only drives the block
      // a gate and a limiter listen to their key from ample 4 on (KeyInput)
      if ((node.tpl === 'compressor' && link.inName === 'key') || (link.inName === 'key' && keyed(node, songVersion)) || (node.tpl === 'talkbox' && link.inName === 'modulator')) {
        const problem = visit(sourceOf(link));
        if (problem) return problem;
        key = sourceOf(link); continue;
      }
      if (effect && link.inName !== (node.tpl === 'master' ? 'mix' : 'in')) { notes.push(`${id}: the ${link.inName} input is not heard in the Fuse chain`); continue; }
      if (sum && laneOf(link.inName) < 0) continue;
      const problem = visit(sourceOf(link));
      if (problem) return problem;
      inputs.push({ from: sourceOf(link), lane: effect ? 0 : laneOf(link.inName) });
    }
    // a fader steered by a control or an expression is the server's (Fader.cs reads ctl:fader); the live graph plays its written value
    if (node.tpl === 'volume' && (links.some((l) => l.to === id && l.type === 'control' && !l.disabled && l.inName === 'fader')
      || looksLikeExpression(bareExpression(node.params?.fader)))) notes.push(`${id}: the control on fader is not heard in the Fuse chain`);
    visiting.delete(id);
    if (!inputs.length) return `${id} has no sound coming in: connect a block to its audio input first.`;
    seen.add(id); items.push({ id, kind: effect ? 'effect' : 'sum', tpl: node.tpl, inputs, ...(key ? { key } : {}), ...(span ? { span } : {}) });
    return null;
  };
  // starting the chain at a Meter starts it at what the Meter is fed by
  if (PASS_THROUGH.has(byId.get(requested).tpl)) {
    const fed = links.find((l) => l.to === requested && l.type === 'audio' && !l.disabled && !l.expression && (l.inName === 'in' || l.inName === 'audio'));
    if (fed) target = sourceOf(fed);
  }
  const problem = visit(target);
  if (problem) return { ok: false, reason: problem };
  if (mapped && items.some((item) => item.kind === 'source')) notes.push('The song changes its tempo or its meter: instruments, patterns and synced effects play their built sound');
  return { ok: true, items, output: target, sources: items.filter((item) => item.kind === 'source' || item.kind === 'local').map((item) => item.id), notes };
}

/**
 * The effects and mixers whose sound a block of the plan works on: everything between it and the sources and local blocks before it, dependencies first, and the ids of those
 * sounds at the edge (`leaves`). A buffer block after an effect is made from the rendered sound of exactly these (issue 73).
 * @param {{ items: Array<object> }} plan
 * @param {Array<{ from: string }>} inputs the inputs of the block
 */
export function upstreamOf(plan, inputs) {
  const byId = new Map(plan.items.map((item) => [item.id, item]));
  const chain = [], seen = new Set(), leaves = [];
  const walk = (id) => {
    const item = byId.get(id) ?? byId.get(baseId(id));
    if (!item || item.kind === 'source' || item.kind === 'local') { if (!leaves.includes(id)) leaves.push(id); return; }
    if (seen.has(item.id)) return;
    seen.add(item.id);
    for (const link of item.inputs || []) walk(link.from);
    if (item.key) walk(item.key);
    chain.push(item);
  };
  for (const link of inputs) walk(link.from);
  return { chain, leaves };
}

/** The structure of a plan without the takes of its sources: two plans with the same shape are the same graph, only a rebuilt sound differs (issue 275). */
export const planShape = (plan) => JSON.stringify(plan.items.map((i) => [i.id, i.kind, i.tpl, i.role || '', i.inputs, i.midi || null, i.key || null]));

/** The sources whose take is another one in the new plan (same graph): their new sound can replace the old one without starting the chain again. */
export function changedSources(before, after) {
  if (planShape(before) !== planShape(after)) return null;
  const was = new Map(before.items.map((i) => [i.id, i.take]));
  return after.items.filter((i) => i.kind === 'source' && was.get(i.id) !== i.take);
}

/** The blocks of a plan that can be bypassed or tuned: every effect and sum, in order. */
export const tunable = (plan) => plan.items.filter((item) => item.kind !== 'source' && item.kind !== 'local');

/** Whether a solo bus silences the others: only a bus that is part of the audition (`planIds`: the ids of the plan) counts, so a solo elsewhere (another branch, downstream of the target, removed from the chain) never mutes it. */
export const soloInPlan = (nodes, planIds) => nodes.some((n) => n.tpl === 'bus' && n.params?.solo === 'on' && planIds.has(n.id));
