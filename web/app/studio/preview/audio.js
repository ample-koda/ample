import { getToken } from '../../api.js';
import { blockMode } from '../../../lib/take-precision.mjs';
import { floatAll } from '../../../lib/float-all.mjs';
import { filterLaw, cutoffHz } from '../../../lib/live-filter-law.mjs';
import { filterModel, filterModelSpec } from '../../../lib/filter-model-core.mjs';
import { exp10, log10 } from '../../../lib/engine-math.mjs';   // the maths of the build in every song version (these blocks have no math word)
import { serverDb } from '../../../lib/server-int.mjs';
import { faderGain, gainQ15Wide, volumeCurve } from '../../../lib/volume-auto.mjs';
import { panPoints, panCurve } from '../../../lib/live-pan-auto.mjs';
import { gateLevel } from '../../../lib/trance-gate.mjs';
import { barBeats } from '../../../lib/meter.mjs';
import { syncSamples } from '../../../lib/clientside-delay.mjs';
import { tempoMap } from '../../../lib/audio-clock.mjs';
import { createClockGate, duckStepEvents, gateStepEvents } from '../../../lib/live-clock-gate.mjs';
import { takeCache } from '../../../lib/take-cache.mjs';
import { whyNot } from '../../../lib/caps.mjs';
import { panGains, linearMix, additiveMix, softShape } from '../../../lib/mix-laws.mjs';
import { triangleWave, phaserWave, filterWave, tremoloWave, autopanWave, fillWave } from '../../../lib/live-lfo.mjs';
import { syncedPeriod } from '../../../lib/clientside-tremolo.mjs';
import { curvePerSample } from '../../../lib/curve-reader.mjs';
import { BUILD_RATE, buildImpulseScale } from '../../../lib/clientside-convolution.mjs';
import { LEGACY_OVERSAMPLE, OVERSAMPLE_LATENCY, legacyOversample } from '../../../lib/distortion-core.mjs';
import { masterHoldsTruePeak } from '../../../lib/clientside-mix.mjs';
import { mathOf } from '../../../lib/sample-math.mjs';

const effectTypes = new Set(['eq', 'peq', 'filter', 'compressor', 'duck', 'distortion', 'delay', 'reverb', 'volume', 'chorus', 'tremolo']);   // the offline approximate render (effectGraph); the live graph below knows more types
const FILTER_CYCLES = { '1/1': 1, '1/2': 2, '1/4': 4, '1/8': 8, '1/16': 16, '1/32': 32, '1/4t': 6, '1/8t': 12, '1/16t': 24 };   // oscillator cycles per bar of the filter LFO (as clientside-filter.mjs)
/** Where the playing take is, for the step-pattern effects (the player's media element). */
const playerClock = () => { const state = window.AMPLE_PLAYER?.state?.() || {}; return { position: state.time || 0, duration: state.duration || 0, playing: Boolean(state.playing) }; };

const CHORUS_BASE_MS = 20;   // same fixed base delay as the server's ModDelay(x, rate, 20, depth, period, 0, mix)
// a level the effect uses in whole decibels (eq bands, compressor threshold and makeup, duck depth): rounded, as the server reads it
const dbOf = (params, name, fallback) => serverDb(params?.[name], fallback);
const number = (params, name, fallback) => {
  if (/^\s*(auto|lfo|env|fadein|fadeout)\(/.test(String(params[name] ?? ''))) return fallback;   // an expression is not a number: stripping its letters made auto(0s:0, 238s:0) read as 2380 (+48 dB)
  const value = Number.parseFloat(String(params[name] ?? '').replace(/[^+\-\d.e]/gi, ''));
  return Number.isFinite(value) ? value : fallback;
};
const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
/** One band of the parametric EQ as a Web Audio biquad; a band at 0 dB (not a notch) is a flat all-pass, so it changes nothing. */
const peqBand = (params, n) => {
  const type = params[`band${n}_type`] || (n === 1 ? 'lowshelf' : n === 6 ? 'highshelf' : 'peak'), gain = clamp(number(params, `band${n}_gain`, 0), -24, 24);
  const hz = clamp(number(params, `band${n}_hz`, [80, 250, 800, 2500, 6000, 12000][n - 1]), 20, 20000), q = clamp(number(params, `band${n}_q`, 1), 0.1, 18);
  if (String(params[`band${n}_enabled`] ?? 'on').trim() === 'off') return { type: 'allpass', hz, q, gain: 0 };
  // Web Audio takes the Q of a low-pass or high-pass in dB, not as a plain factor: convert so Q means the same as on the server
  if (type === 'lowcut' || type === 'highcut') return { type: type === 'lowcut' ? 'highpass' : 'lowpass', hz, q: 20 * log10(q), gain: 0 };
  if (type !== 'notch' && gain === 0) return { type: 'allpass', hz, q, gain: 0 };
  return { type: type === 'peak' ? 'peaking' : type, hz, q, gain: type === 'notch' ? 0 : gain };
};

/** Whether a block of this version leaves its 16-bit steps out (ample 3, FloatMode.All; a block with takes 16 keeps them). */
const floatAllOf = (version, params) => Number.isInteger(version) && version >= 3 && blockMode('all', params?.takes) === 'all';
/**
 * The AudioWorkletNode of a graph of one block: it hands the worklet the float flag in its processorOptions (the worklet sets it before each block of samples,
 * so the cores leave their 16-bit steps out). Undefined where there are no worklets.
 */
const floatingNode = (version, params) => {
  const Base = globalThis.AudioWorkletNode;
  if (!Base) return undefined;
  const flag = floatAllOf(version, params);
  return class extends Base {
    constructor(context, name, options = {}) { super(context, name, { ...options, processorOptions: { ...options.processorOptions, floatAll: flag } }); }
  };
};

// AudioWorklet blocks (the exact reverb): the module is loaded once per audio context; a graph built before it is ready falls back to the Web Audio nodes.
const worklets = new WeakMap();
const WORKLET_NAMES = ['reverb', 'freeverb', 'kcybercity', 'alien', 'dynamics', 'distortion', 'lufs', 'bitcrusher', 'filter-pair', 'filter-model', 'fx', 'basskit', 'orbitkick', 'nectar',
  'galactic', 'mda-leslie', 'mda-loudness', 'mda-subsynth', 'tape', 'ensemble', 'talkbox'];
const WORKLET_MODULES = WORKLET_NAMES.map((name) => new URL(`../../../lib/${name}-worklet.mjs`, import.meta.url).href);
/** Loads the worklets of the live effects into an audio context (resolves true when they are ready; callers await it before building a chain). */
export function prepareWorklets(context) {
  if (!context?.audioWorklet) return Promise.resolve(false);
  if (!worklets.has(context)) {
    const entry = { ready: false };
    // a module that fails to load (an import that does not exist in the worklet scope) leaves its processor unregistered: say which one, once
    const load = (url) => context.audioWorklet.addModule(url).catch((error) => { console.warn(`worklet module ${url} did not load:`, error?.message ?? error); throw error; });
    entry.promise = Promise.all(WORKLET_MODULES.map(load)).then(() => { entry.ready = true; return true; }).catch(() => false);
    worklets.set(context, entry);
  }
  return worklets.get(context).promise;
}
const workletReady = (context) => worklets.get(context)?.ready === true;
const WORKLET_FX = new Set(['flanger', 'phaser', 'eq', 'peq']);   // the live blocks that run their offline core in an AudioWorklet (fx-worklet.mjs)
const WORKLET_DYNAMICS = new Set(['gate', 'limiter', 'deesser']);
/** The limiter parameters of the master block, as the build preview (clientside-mix.mjs masterAudioBuffer) gives them: the ceiling is the `limiter` value in whole dB, never below -12. */
export const masterLimiter = (params) => { const v = Number.parseInt(String(params.limiter ?? '').replace(/dB/gi, '').trim(), 10); return { ceiling: `${Math.max(-12, Number.isFinite(v) ? Math.max(-60, Math.min(48, v)) : -1)} dB`, release: '100', lookahead: '5' }; };

/**
 * An LFO for a live graph. Without a clock it is an OscillatorNode (free-running, as before). With a clock { position(), loop(), tracked } it is a looping buffer of the exact wave of the
 * render (live-lfo.mjs) that starts at the loop position, so the sweep has the phase it has in the render and restarts with the loop. set({ hz, type, key, wave }): hz and the oscillator type
 * serve the free-running one; key names the wave (nothing is rebuilt while it is the same) and wave() makes the value function of the sample index.
 */
export function lfoNode(context, clock) {
  const out = context.createGain();
  let osc = null, buffered = null, key = '';
  if (!clock) { osc = context.createOscillator(); osc.connect(out); osc.start(); }
  const stopBuffered = () => { if (!buffered) return; clock.tracked?.delete(buffered); try { buffered.stop(); } catch { /* not started */ } buffered.disconnect(); buffered = null; };
  return {
    out,
    connect: (destination) => out.connect(destination),
    /** Stops the wave (the output is silent again) and forgets its key, so the next set() builds it anew. */
    clear() { stopBuffered(); key = ''; },
    set({ hz, type, key: next, wave }) {
      if (osc) { osc.type = type; osc.frequency.cancelScheduledValues(context.currentTime); osc.frequency.setTargetAtTime(hz, context.currentTime, .01); return; }
      if (next === key) return;
      key = next;
      const loop = Math.max(.05, clock.loop() || 1), length = Math.max(2, Math.round(loop * context.sampleRate));
      const buffer = context.createBuffer(1, length, context.sampleRate);
      fillWave(buffer.getChannelData(0), wave());
      stopBuffered();
      buffered = context.createBufferSource(); buffered.buffer = buffer; buffered.loop = true; buffered.connect(out);
      buffered.start(context.currentTime, ((clock.position() % buffer.duration) + buffer.duration) % buffer.duration);
      clock.tracked?.add(buffered);
    },
    dispose() { try { osc?.stop(); } catch { /* not started */ } stopBuffered(); out.disconnect(); },
  };
}

/** The echo time in seconds as the server has it: the whole milliseconds of the parameter (455 ms, not 455.7) in whole samples (455 ms at 44.1 kHz is 20065, not 20065.5: half a sample made a 455 ms echo -28.6 dB from the render), or the note value of the sync. */
export const delaySeconds = (params, rate, tempo) => (syncSamples(params, rate, tempo) || Math.max(1, Math.trunc(clamp(serverDb(params.time, 250), 1, 2000) * rate / 1000))) / rate;

// Persistent nodes: changing a knob never replaces or restarts the playing sample. `clock` ({ position(), loop(), tracked }) lets the LFOs follow the loop of the chain (see lfoNode).
// `version`: the version the block is read as (blockVersion of drum-grid.mjs); a distortion without an oversample line follows it (legacyOversample).
export function liveEffectGraph(context, source, output, type, initial, tempo, impulse, clock = null, version = undefined) {
  const AudioWorkletNode = floatingNode(version, initial);
  const nodes = [], node = (value) => { nodes.push(value); return value; };
  const dry = node(context.createGain()), wet = node(context.createGain()), input = node(context.createGain());
  source.connect(dry).connect(output); source.connect(input); wet.connect(output);
  // the first value of a knob is its value at once: smoothing it from the default (a depth of 1 = 1 s of chorus sweep, 600 cents of filter wobble) made the start of every graph wrong for ~50 ms
  const first = new WeakSet();
  const set = (param, value) => { if (!first.has(param)) { first.add(param); param.value = value; return; } param.cancelScheduledValues(context.currentTime); param.setTargetAtTime(value, context.currentTime, .01); };
  // latency in seconds (a limiter looks ahead)
  let suspendHook = null, updateEffect, updateMix = () => {}, replaceImpulse = null, oscillators = [], latency = 0, keyInput = null, setKey = null, loudness = null;
  let setVoiceGain = null;   // a talkbox: the level of its whole voice
  const disposers = [];
  if (type === 'volume') {
    const splitter = node(context.createChannelSplitter(2)), merger = node(context.createChannelMerger(2));
    input.channelCount = 2; input.channelCountMode = 'explicit'; input.connect(splitter);
    const paths = Array.from({ length: 4 }, () => node(context.createGain()));
    paths.forEach((gain, index) => { splitter.connect(gain, Math.floor(index / 2)); gain.connect(merger, 0, index % 2); });
    // an automated gain (auto, lfo, env, fadein, fadeout) is the server's curve per sample of the take (volume-auto.mjs), played from a looping buffer that follows the loop into a gain stage after the channel paths
    const stage = node(context.createGain()), curve = clock ? lfoNode(context, clock) : null;
    merger.connect(stage).connect(wet);
    if (curve) { curve.connect(stage.gain); disposers.push(curve.dispose); }
    let automated = false;
    updateEffect = (params) => {
      const rate = context.sampleRate, samplesPerBar = Math.floor(barBeats() * 60 * rate / Math.max(1, Number(tempo) || 120)), firstBar = clock?.firstBar?.() ?? 1, text = String(params.gain ?? '').trim();
      const automation = curve && volumeCurve(text, samplesPerBar, rate, firstBar);
      // the fader (Fader.cs): fixed, it scales the gain; moving (or with an automated gain), it rides in the curve, in Q15 as the server
      const faderText = String(params.fader ?? '').trim(), faderCurve = String(params['fader-curve'] ?? '').trim();
      let fader = null;
      try { fader = faderGain(faderText, faderCurve, samplesPerBar, rate, firstBar); } catch { fader = null; }
      const moving = typeof fader === 'function', still = typeof fader === 'number' ? fader : 32768;
      const wave = () => {
        const a = volumeCurve(text, samplesPerBar, rate, firstBar), m = faderGain(faderText, faderCurve, samplesPerBar, rate, firstBar);
        const q = (i) => (typeof m === 'function' ? m(i) : still);
        return a ? (i) => Math.trunc(Math.round(a(i) * 32768) * q(i) / 32768) / 32768 : (i) => q(i) / 32768;
      };
      if (automation || (curve && moving)) {
        set(stage.gain, 0); automated = true;
        curve.set({ key: `vol:${text}:${faderText}:${faderCurve}:${firstBar}:${samplesPerBar}:${rate}`, wave });
      }
      else { if (automated) { curve.clear(); automated = false; } set(stage.gain, 1); }
      // the gain in whole dB from the table of the server (-12.041 is -12); the written value of an automation is not a number: the curve above carries it
      // gain_precise (set by the preview of a curve being drawn, automation-preview.js) reads the decimal dB, the server's whole dB would step
      const level0 = params.gain_precise === 'on' ? exp10(clamp(number(params, 'gain', 0), -60, 48) / 20) : gainQ15Wide(clamp(serverDb(params.gain, 0), -60, 48)) / 32768;
      const gain = automation ? 1 : level0 * (automated ? 1 : still / 32768), mono = params.mono === 'on';
      paths.forEach((path, index) => { const sourceChannel = Math.floor(index / 2), outputChannel = index % 2, channel = outputChannel ? 'right' : 'left';
        set(path.gain, params[channel] === 'off' ? 0 : gain * gainQ15Wide(clamp(serverDb(params[`${channel}_gain`], 0), -60,
        48)) / 32768 * (mono ? .5 : sourceChannel === outputChannel ? 1 : 0));
        });
    };
  } else if (WORKLET_FX.has(type) && workletReady(context)) {
    // the exact flanger, phaser, EQ and parametric EQ: the cores of the offline renders (fx-core.mjs) in an AudioWorklet; the sweep of the flanger and phaser comes in on input 1, the mix stays in the graph
    const stage = node(new AudioWorkletNode(context, 'ample-fx', { numberOfInputs: 2, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { kind: type, params: initial } }));
    input.connect(stage, 0, 0); stage.connect(wet);
    const sweep = type === 'flanger' || type === 'phaser' ? lfoNode(context, clock) : null;
    if (sweep) { sweep.out.connect(stage, 0, 1); disposers.push(sweep.dispose); }
    updateEffect = (params) => {
      stage.port.postMessage({ params });
      if (!sweep) return;
      const periodMs = clamp(number(params, 'period', type === 'flanger' ? 2000 : 2500), 100, 10000), periodSamples = Math.max(2, Math.floor(periodMs * context.sampleRate / 1000));
      sweep.set(type === 'flanger'
        ? { hz: 1000 / periodMs, type: 'triangle', key: `tri:${periodSamples}`, wave: () => triangleWave(periodSamples) }
        : { hz: 1000 / periodMs, type: 'triangle', key: `phaser:${periodSamples}`, wave: () => phaserWave(periodSamples) });
    };
    if (sweep) updateMix = (params) => { const amount = clamp(number(params, 'mix', 50), 0, 100) / 100; set(dry.gain, 1 - amount); set(wet.gain, amount); };
  } else if (type === 'eq') {
    const low = node(context.createBiquadFilter()), mid = node(context.createBiquadFilter()), high = node(context.createBiquadFilter());
    low.type = 'lowshelf'; mid.type = 'peaking'; mid.Q.value = .8; high.type = 'highshelf'; input.connect(low).connect(mid).connect(high).connect(wet);
    updateEffect = (params) => {
      const [lowHz, highHz] = [number(params, 'low_hz', 250), number(params, 'high_hz', 3000)].sort((x, y) => x - y);   // in order, as the server (eq 3)
      set(low.frequency, lowHz); set(high.frequency, highHz); set(mid.frequency, Math.sqrt(lowHz * highHz));
      set(low.gain, dbOf(params, 'low', 0)); set(mid.gain, dbOf(params, 'mid', 0)); set(high.gain, dbOf(params, 'high', 0));
    };
  } else if (type === 'peq') {
    const stages = Array.from({ length: 6 }, () => node(context.createBiquadFilter()));
    stages.reduce((from, stage) => from.connect(stage), input).connect(wet);
    updateEffect = (params) => stages.forEach((stage, index) => { const band = peqBand(params, index + 1); stage.type = band.type; set(stage.frequency, band.hz); set(stage.Q, band.q); set(stage.gain, band.gain); });
  } else if (type === 'filter') {
    // four filters in a row: slope 24 is two of them, 36 three, 48 all four; an unused one is a flat peaking filter at 0 dB (no change)
    const stages = Array.from({ length: 4 }, () => node(context.createBiquadFilter()));
    const biquads = node(context.createGain()), pairGain = node(context.createGain());
    stages.reduce((from, stage) => from.connect(stage), input).connect(biquads).connect(wet);
    // the plain filter (no resonance, 12 dB, low or high pass) is the server's pair of one-poles: a worklet runs it (a biquad is a sample late at the top, -28 dB from the render)
    // it starts with the values of the block: a message can reach it after the first buffers, which then had a cutoff of 1000 Hz and no wobble
    const wobble = (params) => (FILTER_CYCLES[params.lfo_rate ?? params.lfo_sync] || 0) * barBeats() / 4;
    const wobbleDepth = (params) => (wobble(params) ? clamp(number(params, 'lfo_depth', 0), 0, 8) : 0);
    const pairParams = (params) => ({ cutoff: cutoffHz(params.cutoff), highpass: filterLaw(params).kind === 'highpass', depth: wobbleDepth(params) });
    const pairOptions = {
      numberOfInputs: 2, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit',
      processorOptions: { params: pairParams(initial) },
    };
    const pair = workletReady(context) ? node(new AudioWorkletNode(context, 'ample-filter-pair', pairOptions)) : null;
    if (pair) input.connect(pair, 0, 0), pair.connect(pairGain).connect(wet);
    // the cutoff wobble: cutoff * 2^(depth * wave), wave 0..1, as cents on every stage (an oscillator of -1..1 times depth*600 cents on top of depth*600 cents)
    const lfo = lfoNode(context, clock), lfoGain = node(context.createGain());
    lfo.connect(lfoGain); stages.forEach((stage) => lfoGain.connect(stage.detune)); disposers.push(lfo.dispose);
    if (pair) lfo.out.connect(pair, 0, 1);
    // a written model (filter 2.0) is another filter: the filters of the build in a worklet of their own, made when a model is written first
    const modelGain = node(context.createGain());
    modelGain.connect(wet);
    let modelNode = null;
    const modelSpec = (params) => ({ ...filterModelSpec(params), depth: wobbleDepth(params) });
    const makeModel = (params) => {
      if (!workletReady(context)) throw new Error(`The live filter with a model: ${whyNot('worklet') || 'the audio worklets are not ready yet, try again in a moment.'}`);
      const options = {
        numberOfInputs: 2, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { spec: modelSpec(params) },
      };
      modelNode = node(new AudioWorkletNode(context, 'ample-filter-model', options));
      input.connect(modelNode, 0, 0); lfo.out.connect(modelNode, 0, 1); modelNode.connect(modelGain);
    };
    updateEffect = (params) => {
      const model = filterModel(params) !== '';
      if (model && modelNode) modelNode.port.postMessage({ spec: modelSpec(params) });
      else if (model) makeModel(params);
      set(modelGain.gain, model ? 1 : 0);
      const law = filterLaw(params), { kind, passes, scale, q } = law;   // the server's pair of one-poles or state-variable filter (live-filter-law.mjs)
      const cycles = wobble(params), depth = wobbleDepth(params);
      const shape = params.lfo_shape === 'saw' ? 'saw' : ['triangle', 'square'].includes(params.lfo_shape) ? params.lfo_shape : 'sine', bpm = Math.max(1, Number(tempo) || 120), barSamples = Math.floor(barBeats() * 60 * context.sampleRate / bpm);
      lfo.set({ hz: Math.max(.01, cycles * bpm / (barBeats() * 60)), type: shape === 'saw' ? 'sawtooth' : shape, key: `filter:${shape}:${cycles}:${barSamples}`, wave: () => filterWave(shape, cycles, barSamples) });
      set(lfoGain.gain, depth * 600);
      const useWorklet = Boolean(pair) && law.pair;
      set(biquads.gain, useWorklet || model ? 0 : 1); set(pairGain.gain, useWorklet && !model ? 1 : 0);
      if (useWorklet) pair.port.postMessage({ params: pairParams(params) });
      // an unused stage is a peaking filter at 0 dB (exactly flat, no phase shift); an allpass with the (dB or zero) Q of the used stages is not: Chrome turns an allpass with Q <= 0 into a polarity flip
      stages.forEach((stage, index) => { const used = index < passes; stage.type = used ? kind : 'peaking'; set(stage.frequency, cutoffHz(params.cutoff) * scale); set(stage.Q, used ? q : 1); set(stage.gain, 0); set(stage.detune, depth * 600); });
    };
  } else if (type === 'compressor' && workletReady(context)) {
    // the compressor of the render (CompressorCore) in an AudioWorklet; its second input is the sidechain key (the chain connects a take to keyInput and calls setKey(true))
    const options = { numberOfInputs: 2, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { kind: 'compressor', params: initial } };
    const compressor = node(new AudioWorkletNode(context, 'ample-dynamics', options)), key = node(context.createGain());
    input.connect(compressor).connect(wet); key.connect(compressor, 0, 1);
    keyInput = key; setKey = (on) => compressor.port.postMessage({ key: Boolean(on) });
    updateEffect = (params) => compressor.port.postMessage({ params });
  } else if (type === 'talkbox' && workletReady(context)) {
    // the talkbox (talkbox-stream.mjs) in an AudioWorklet: input 0 is the carrier, input 1 the voice (the chain connects the modulator to keyInput and calls
    // setKey(true)); setVoiceGain(gain) gives it the level of the whole voice measured on the modulator's take, without it the level is estimated
    const options = { numberOfInputs: 2, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: initial, voiceGain: 'estimate' } };
    const box = node(new AudioWorkletNode(context, 'ample-talkbox', options)), key = node(context.createGain());
    input.connect(box).connect(wet); key.connect(box, 0, 1);
    keyInput = key; setKey = (on) => box.port.postMessage({ key: Boolean(on) });
    setVoiceGain = (gain) => box.port.postMessage({ voiceGain: gain === undefined ? 'estimate' : gain });
    updateEffect = (params) => box.port.postMessage({ params });
  } else if (type === 'compressor') {
    const compressor = node(context.createDynamicsCompressor()), makeup = node(context.createGain()); input.connect(compressor).connect(makeup).connect(wet);
    updateEffect = (params) => {
      set(compressor.threshold, dbOf(params, 'threshold', -18)); set(compressor.ratio, clamp(number(params, 'ratio', 4), 1, 20));
      set(compressor.attack, number(params, 'attack', 10) / 1000); set(compressor.release, number(params, 'release', 120) / 1000); set(makeup.gain, exp10(dbOf(params, 'makeup', 0) / 20));
    };
  } else if (type === 'duck') {
    // the dips are queued on the audio clock a few hundred ms ahead (live-clock-gate.mjs), so the pumping does not jitter when the page is busy
    const gain = node(context.createGain()); input.connect(gain).connect(wet);
    let params = initial;
    const gate = createClockGate(context, gain.gain, {
      clock: playerClock, stepSeconds: () => 60 / Math.max(1, Number(tempo) || 120) / 4, map: tempoMap([{ beat: 0, bpm: Math.max(1, Number(tempo) || 120) }]), stepBeats: .25,
      stepEvents: (k, step) => duckStepEvents(params.pattern, k, step, dbOf(params, 'depth', 10), number(params, 'release', 160) / 1000),
    });
    updateEffect = (values) => { params = values; gate.reset(); gate.tick(); };
    disposers.push(gate.dispose);
  } else if (type === 'tremolo') {
    // shape gate: the gain follows the step pattern from the playhead, queued on the audio clock; the other shapes are an LFO on the gain
    // autopan: a gain per side, each the build's curve of that side (law, depth) from a looping buffer on the song's clock; a stereo input is narrowed first (width)
    const pan = initial.mode === 'autopan';
    const gain = node(context.createGain()), lfo = lfoNode(context, clock), lfoGain = node(context.createGain());
    lfo.connect(lfoGain); lfoGain.connect(gain.gain); disposers.push(lfo.dispose);
    const gateGain = node(context.createGain());   // the gate has its own gain so the LFO and the step pattern never fight over one param
    input.connect(gateGain).connect(gain);
    let sides = null, narrow = null;
    if (pan) {
      const splitter = node(context.createChannelSplitter(2)), merger = node(context.createChannelMerger(2));
      gain.channelCount = 2; gain.channelCountMode = 'explicit'; gain.connect(splitter);
      narrow = Array.from({ length: 4 }, () => node(context.createGain()));   // L' = aL + bR, R' = bL + aR with a = 1/2 + w/2, b = 1/2 - w/2
      sides = [0, 1].map(() => ({ gain: node(context.createGain()), lfo: clock ? lfoNode(context, clock) : null, swing: node(context.createGain()) }));
      narrow.forEach((g, k) => { splitter.connect(g, Math.floor(k / 2)); g.connect(sides[k % 2].gain); });
      sides.forEach((side, k) => {
        side.gain.connect(merger, 0, k);
        if (side.lfo) { side.lfo.connect(side.gain.gain); disposers.push(side.lfo.dispose); } else { lfo.connect(side.swing); side.swing.connect(side.gain.gain); }
      });
      merger.connect(wet);
    } else gain.connect(wet);
    let params = initial;
    const gate = createClockGate(context, gateGain.gain, {
      clock: () => (params.shape === 'gate' ? playerClock() : { playing: false }),
      stepSeconds: () => 60 / Math.max(1, Number(tempo) || 120) * 4 / liveStepDivision(params),   // a step of 1/8 is an eighth note in any meter
      map: tempoMap([{ beat: 0, bpm: Math.max(1, Number(tempo) || 120) }]), stepBeats: () => 4 / liveStepDivision(params),
      stepEvents: (k, step) => gateStepEvents(params.pattern, k, step, clamp(number(params, 'depth', 50), 0, 100) / 100),
    });
    updateEffect = (values) => {
      params = values;
      const isGate = values.shape === 'gate', depth = clamp(number(values, 'depth', 50), 0, 100) / 100, division = liveStepDivision(values);
      const hz = syncedPeriod(values.sync, 1) !== null ? division * Math.max(1, Number(tempo) || 120) / (4 * 60) : clamp(number(values, 'rate', 4), .05, 40);
      const shape = ['square', 'triangle', 'saw-up', 'saw-down'].includes(values.shape) ? values.shape : 'sine', phase = number(values, 'phase', 0);
      const type = shape.startsWith('saw') ? 'sawtooth' : shape;   // without the clock: an oscillator (saw-down plays as a rising saw there)
      const rate = context.sampleRate, samplesPerBar = Math.floor(barBeats() * 60 * rate / Math.max(1, Number(tempo) || 120));
      const origin = ((clock?.firstBar?.() ?? 1) - 1) * samplesPerBar, wave = tremoloWave(shape, hz, rate, phase, origin);
      if (pan) {
        const equalPower = values.law === 'equal-power', width = clamp(number(values, 'width', 100), 0, 100) / 100;
        narrow.forEach((g, k) => set(g.gain, Math.floor(k / 2) === k % 2 ? .5 + width / 2 : .5 - width / 2));
        set(gain.gain, 1); set(lfoGain.gain, 0);
        lfo.set({ hz, type, key: `trem:${shape}:${hz}:${phase}:${origin}`, wave: () => wave });
        sides.forEach((side, k) => {
          if (side.lfo) { set(side.gain.gain, 0); side.lfo.set({ key: `pan:${k}:${shape}:${hz}:${phase}:${origin}:${depth}:${equalPower}`, wave: () => autopanWave(k, wave, depth, equalPower) }); }
          else { set(side.gain.gain, 1 - depth / 2); set(side.swing.gain, k === 0 ? depth / 2 : -depth / 2); }   // linear law only without the clock
        });
        return;
      }
      lfo.set({ hz, type, key: `trem:${shape}:${hz}:${phase}:${origin}`, wave: () => wave });
      set(lfoGain.gain, isGate ? 0 : depth / 2);
      set(gain.gain, isGate ? 1 : 1 - depth / 2);
      gate.reset(); if (isGate) gate.tick(); else { gateGain.gain.cancelScheduledValues(context.currentTime); gateGain.gain.setValueAtTime(1, context.currentTime); }
    };
    disposers.push(gate.dispose);
  } else if (type === 'pan') {
    // the balance law of the offline preview (clientside-pan.mjs): the far side gets quieter, the near side is left alone
    const splitter = node(context.createChannelSplitter(2)), merger = node(context.createChannelMerger(2)), left = node(context.createGain()), right = node(context.createGain());
    input.channelCount = 2; input.channelCountMode = 'explicit'; input.connect(splitter);
    splitter.connect(left, 0); splitter.connect(right, 1); left.connect(merger, 0, 0); right.connect(merger, 0, 1); merger.connect(wet);
    // an automated pan (auto, lfo, env) is the server's curve: the gain of each side per sample of the take, joined by straight lines in the gain (live-pan-auto.mjs), played from a looping buffer that follows the loop
    const sides = clock ? [lfoNode(context, clock), lfoNode(context, clock)] : null;
    if (sides) { sides[0].connect(left.gain); sides[1].connect(right.gain); sides.forEach((side) => disposers.push(side.dispose)); }
    let automated = false;
    updateEffect = (params) => {
      const rate = context.sampleRate, samplesPerBar = Math.floor(barBeats() * 60 * rate / Math.max(1, Number(tempo) || 120)), points = sides ? panPoints(params.pan, samplesPerBar, rate) : null;
      if (points) {
        const firstBar = clock.firstBar?.() ?? 1, key = `pan:${params.pan}:${firstBar}:${samplesPerBar}:${rate}`;
        set(left.gain, 0); set(right.gain, 0); automated = true;
        sides[0].set({ key: key + ':left', wave: () => panCurve(points, firstBar, samplesPerBar, 'left') });
        sides[1].set({ key: key + ':right', wave: () => panCurve(points, firstBar, samplesPerBar, 'right') });
        return;
      }
      if (automated) { sides.forEach((side) => side.clear()); automated = false; }
      const gains = panGains(clamp(Math.trunc(number(params, 'pan', 0)), -32, 32), true);
      set(left.gain, gains.left); set(right.gain, gains.right);
    };
  } else if (type === 'width') {
    // mid/side as a 2x2 matrix: L' = aL + bR, R' = bL + aR with a = 1/2 + w/200 and b = 1/2 - w/200 (100 keeps the image, 0 is mono, 200 doubles the side)
    const splitter = node(context.createChannelSplitter(2)), merger = node(context.createChannelMerger(2));
    input.channelCount = 2; input.channelCountMode = 'explicit'; input.connect(splitter);
    const paths = Array.from({ length: 4 }, () => node(context.createGain()));
    paths.forEach((gain, index) => { splitter.connect(gain, Math.floor(index / 2)); gain.connect(merger, 0, index % 2); });
    updateEffect = (params) => {
      const width = clamp(Math.trunc(number(params, 'width', 100)), 0, 200), a = .5 + width / 200, b = .5 - width / 200;
      paths.forEach((gain, index) => set(gain.gain, Math.floor(index / 2) === index % 2 ? a : b));
    };
    merger.connect(wet);
  } else if (type === 'phaser') {
    // all-pass stages swept by a triangle: two first-order stages of the server make one biquad all-pass (Q 0.5); the sweep curve is the server's coefficient law as a frequency
    const count = 4, stages = Array.from({ length: count }, () => node(context.createBiquadFilter())), lfo = lfoNode(context, clock), shaper = node(context.createWaveShaper());
    const rate = context.sampleRate, curve = new Float32Array(1025);
    for (let index = 0; index < curve.length; index++) { const coefficient = (3277 + (index / 1024) * 26000) / 32768; curve[index] = 2 * Math.atan((1 + coefficient) / (1 - coefficient)) / (2 * Math.PI) * rate; }
    lfo.connect(shaper);   // the LFO's -1..1 is the shaper's input range, so index 0..1024 is the triangle position 0..1
    shaper.curve = curve; disposers.push(lfo.dispose);
    stages.forEach((stage) => { stage.type = 'allpass'; stage.Q.value = .5; stage.frequency.value = 0; shaper.connect(stage.frequency); });
    let used = 0;
    updateEffect = (params) => {
      const next = Math.ceil(clamp(Math.trunc(number(params, 'stages', 4)), 2, 8) / 2);
      if (next !== used) {   // only the stages in use are in the chain (an unused all-pass would still shift phase)
        input.disconnect(); stages.forEach((stage) => stage.disconnect());
        input.connect(stages[0]); stages.slice(0, next - 1).forEach((stage, index) => stage.connect(stages[index + 1])); stages[next - 1].connect(wet); used = next;
      }
      const periodMs = clamp(number(params, 'period', 2500), 100, 10000), periodSamples = Math.max(2, Math.floor(periodMs * rate / 1000));
      lfo.set({ hz: 1000 / periodMs, type: 'triangle', key: `phaser:${periodSamples}`, wave: () => phaserWave(periodSamples) });
    };
    updateMix = (params) => { const amount = clamp(number(params, 'mix', 50), 0, 100) / 100; set(dry.gain, 1 - amount); set(wet.gain, amount); };
  } else if (type === 'flanger') {
    // a short delay (3 ms base, depth 1 to 3 ms swept by a triangle) with feedback; a loop in Web Audio cannot be shorter than 128 samples, so the sweep's lowest part is a little shorter-clamped than offline
    const delay = node(context.createDelay(.02)), feedback = node(context.createGain()), lfo = lfoNode(context, clock), lfoGain = node(context.createGain());
    lfo.connect(lfoGain); lfoGain.connect(delay.delayTime); disposers.push(lfo.dispose);
    delay.delayTime.value = .003; input.connect(delay).connect(wet); delay.connect(feedback).connect(delay);
    updateEffect = (params) => {
      const periodMs = clamp(number(params, 'period', 2000), 100, 10000), periodSamples = Math.max(2, Math.floor(periodMs * context.sampleRate / 1000));
      set(lfoGain.gain, clamp(number(params, 'depth', 2), 1, 3) / 1000);
      lfo.set({ hz: 1000 / periodMs, type: 'triangle', key: `tri:${periodSamples}`, wave: () => triangleWave(periodSamples) });
      set(feedback.gain, clamp(number(params, 'feedback', 50), 0, 90) / 100);
    };
    updateMix = (params) => { const amount = clamp(number(params, 'mix', 50), 0, 100) / 100; set(dry.gain, 1 - amount); set(wet.gain, amount); };
  } else if (type === 'basskit' && workletReady(context)) {
    // the exact basskit: the core of the offline render (basskit-core.mjs, the engine's bass enhancer) in an AudioWorklet; a knob keeps the state
    const stage = node(new AudioWorkletNode(context, 'ample-basskit', {
      numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: initial },
    }));
    input.connect(stage).connect(wet);
    updateEffect = (params) => stage.port.postMessage({ params });
    set(dry.gain, 0);
  } else if (type === 'orbitkick' && workletReady(context)) {
    // the exact orbitkick: the core of the offline render (orbitkick-core.mjs, the engine's kick synth) in an AudioWorklet; a knob keeps the state
    const stage = node(new AudioWorkletNode(context, 'ample-orbitkick', {
      numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: initial, float: floatAll() },
    }));
    input.connect(stage).connect(wet);
    updateEffect = (params) => stage.port.postMessage({ params });
    set(dry.gain, 0);
  } else if (type === 'galactic' && workletReady(context)) {
    // the exact galactic: the core of the offline render (galactic-core.mjs, the engine's reverb sample for sample) in an AudioWorklet, the mix inside; a knob keeps the lines (the tail rings on)
    const stage = node(new AudioWorkletNode(context, 'ample-galactic', {
      numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: initial },
    }));
    input.connect(stage).connect(wet);
    updateEffect = (params) => stage.port.postMessage({ params });
  } else if (type === 'tape' && workletReady(context)) {
    // the exact tape: ToTape9 and TapeDust of the offline render (tape-core.mjs) in an AudioWorklet; a knob keeps the flutter, the head bump and the grain
    const stage = node(new AudioWorkletNode(context, 'ample-tape', {
      numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: initial },
    }));
    input.connect(stage).connect(wet);
    updateEffect = (params) => stage.port.postMessage({ params });
  } else if (type === 'bitcrusher' && workletReady(context)) {
    // the exact bitcrusher: the core of the offline render (bitcrusher-core.mjs), one held value per channel, the mix inside (issue 74)
    const stage = node(new AudioWorkletNode(context, 'ample-bitcrusher', { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: initial } }));
    input.connect(stage).connect(wet);
    updateEffect = (params) => stage.port.postMessage({ params });
    set(dry.gain, 0);
  } else if (type === 'bitcrusher') {
    // without the worklet: the bit depth only, as a quantizing curve (no sample hold); the worklet is the exact one
    const shaper = node(context.createWaveShaper());
    input.connect(shaper).connect(wet);
    let curveBits = 0;
    updateEffect = (params) => {
      const bits = Math.round(clamp(number(params, 'bits', 8), 2, 16));
      if (bits !== curveBits) {
        curveBits = bits;
        const levels = 2 ** bits, curve = new Float32Array(4097);
        for (let i = 0; i < curve.length; i++) curve[i] = Math.max(-1, Math.min(1, Math.floor(((i / 2048) - 1) * (levels / 2)) / (levels / 2)));
        shaper.curve = curve;
      }

      set(dry.gain, 1 - clamp(number(params, 'mix', 100), 0, 100) / 100);
      set(wet.gain, clamp(number(params, 'mix', 100), 0, 100) / 100);
    };
  } else if (type === 'distortion' && workletReady(context)) {
    // the exact distortion: the core of the offline render (distortion-core.mjs), shaping and mix inside, so the dry and wet paths stay together;
    // the 4x shaping of ample 3 makes the whole block 24 frames late (declared as latency, as the limiter's look-ahead)
    // the oversample word is resolved here (the block's word, else its version) and sent written; the latency follows a switch (the core starts fresh)
    const resolved = (params) => ({ ...params, oversample: legacyOversample(params.oversample, version) ? LEGACY_OVERSAMPLE : '4x' });
    const latencyOf = (params) => (params.enabled !== 'off' && !legacyOversample(params.oversample, version) ? OVERSAMPLE_LATENCY / context.sampleRate : 0);
    const stage = node(new AudioWorkletNode(context, 'ample-distortion', {
      numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: resolved(initial) },
    }));
    input.connect(stage).connect(wet);
    latency = latencyOf(initial);
    updateEffect = (params) => { latency = latencyOf(params); stage.port.postMessage({ params: resolved(params) }); };
  } else if (type === 'distortion') {
    const shaper = node(context.createWaveShaper()), tone = node(context.createBiquadFilter()), level = node(context.createGain());
    shaper.oversample = '4x'; tone.type = 'lowpass'; input.connect(shaper).connect(tone).connect(level).connect(wet);
    let shapeKey = '';
    updateEffect = (params) => {
      const key = `${params.drive}:${params.mode}`;
      if (key !== shapeKey) { shaper.curve = distortionCurve(number(params, 'drive', 12), params.mode, 2049); shapeKey = key; }
      set(tone.frequency, number(params, 'tone', 8000)); set(level.gain, exp10(number(params, 'level', 0) / 20));
    };
    updateMix = (params) => { const gains = linearMix(number(params, 'mix', 100)); set(dry.gain, gains.dry); set(wet.gain, gains.wet); };   // the server blends dry*(1-m) + wet*m
  } else if (type === 'delay') {
    // echo[n] = x[n-L] + feedback * echo[n-L] like the server: the first echo is one delay line, the repeats go round a second one, shorter by the render quantum that Web Audio adds inside a loop
    const delay = node(context.createDelay(2)), loop = node(context.createDelay(2)), echo = node(context.createGain()), feedback = node(context.createGain()), quantum = 128 / context.sampleRate;
    input.connect(delay).connect(echo).connect(wet); echo.connect(feedback).connect(loop).connect(echo);
    updateEffect = (params) => { const time = delaySeconds(params, context.sampleRate, tempo);
      set(delay.delayTime, time); set(loop.delayTime, Math.max(quantum, time - quantum));
      set(feedback.gain, clamp(serverDb(params.feedback, 35), 0, 90) / 100);
      };
    updateMix = (params) => { const gains = additiveMix(clamp(serverDb(params.mix, 30), 0, 100));
      set(dry.gain, gains.dry); set(wet.gain, gains.wet); };   // the server adds the echo to the untouched dry sound
  } else if (type === 'master') {
    // the end of the song: the limiter of the render (LimiterCore, ceiling as the master of the build uses it), then a loudness meter (BS.1770, lufs-core.mjs); the target is a reference
    if (masterHoldsTruePeak(initial)) throw new Error('The live master of the browser does not hold true peaks (true-peak on). Build the song to hear it, or play it in Studio.');
    if (!workletReady(context)) throw new Error(`The live master: ${whyNot('worklet') || 'the audio worklets are not ready yet, try again in a moment.'}`);
    const options = { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit' };
    const limiter = node(new AudioWorkletNode(context, 'ample-dynamics', { ...options, processorOptions: { kind: 'limiter', params: masterLimiter(initial) } }));
    const meter = node(new AudioWorkletNode(context, 'ample-lufs', options)), silent = node(context.createGain());
    input.connect(limiter).connect(meter).connect(wet); meter.connect(silent); silent.gain.value = 0; silent.connect(context.destination);   // a worklet without a path to the destination may not be run
    const last = { momentary: -Infinity, shortTerm: -Infinity, integrated: -Infinity };
    meter.port.onmessage = ({ data }) => Object.assign(last, data);
    loudness = { read: () => ({ ...last }), reset: () => { meter.port.postMessage({ reset: true }); Object.assign(last, { momentary: -Infinity, shortTerm: -Infinity, integrated: -Infinity }); } };
    updateEffect = (params) => limiter.port.postMessage({ params: masterLimiter(params) });
    latency = Math.max(1, Math.trunc(5 * context.sampleRate / 1000)) / context.sampleRate;
  } else if (WORKLET_DYNAMICS.has(type) || (type === 'pitch' && String(initial.method ?? '').trim() === 'repsycho')) {
    // gate, limiter and de-esser run on the cores of the offline renders (dynamics-core.mjs) in an AudioWorklet; the limiter delays the sound by its look-ahead.
    // The pitch block with method repsycho (the mda RePsycho!) runs its exact twin there too (kind repsycho).
    if (!workletReady(context)) throw new Error(`The live ${type}: ${whyNot('worklet') || 'the audio worklets are not ready yet, try again in a moment.'}`);
    const kind = type === 'pitch' ? 'repsycho' : type;
    const keyable = type === 'gate' || type === 'limiter', shape = { numberOfInputs: keyable ? 2 : 1, numberOfOutputs: 1, outputChannelCount: [2] };
    const options = { ...shape, channelCount: 2, channelCountMode: 'explicit', processorOptions: { kind, params: initial } };
    const dynamics = node(new AudioWorkletNode(context, 'ample-dynamics', options));
    input.connect(dynamics).connect(wet);
    if (keyable) {   // the key of a gate and a limiter, as of the compressor above
      const key = node(context.createGain()); key.connect(dynamics, 0, 1);
      keyInput = key; setKey = (on) => dynamics.port.postMessage({ key: Boolean(on) });
    }
    updateEffect = (params) => dynamics.port.postMessage({ params });
    if (type === 'limiter') latency = Math.max(1, Math.trunc(clamp(number(initial, 'lookahead', 5), 1, 20) * context.sampleRate / 1000)) / context.sampleRate;
  } else if (type === 'reverb nectar' && workletReady(context)) {
    // the measured room (room { model nectar }): the rooms of the offline render (nectar-stage.mjs) in an AudioWorklet, the dry and wet levels inside; the lines move on the song clock
    // from the start of the loop (free-running from there: a movement of 0 is the build's sample for sample)
    const barFrames = Math.floor(4 * 60 * context.sampleRate * 1000 / Math.round((Number(tempo) || 120) * 1000)), origin = ((clock?.firstBar?.() ?? 1) - 1) * barFrames;
    const room = node(new AudioWorkletNode(context, 'ample-nectar', {
      numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { nectar: initial.$nectar, origin },
    }));
    input.connect(room).connect(wet);
    updateEffect = (params) => room.port.postMessage({ nectar: params.$nectar });
    set(dry.gain, 0);
  } else if (type === 'chorus ensemble') {
    // the Airwindows StereoEnsemble (voices { model stereo-ensemble }): the core of the offline render in a worklet; it mixes its own dry sound
    if (!workletReady(context)) throw new Error(`The live StereoEnsemble: ${whyNot('worklet') || 'the audio worklets are not ready yet, try again in a moment.'}`);
    const values = (params) => params.$ensemble || { depth: 0.5, level: 1 };
    const shape = { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit' };
    const stage = node(new AudioWorkletNode(context, 'ample-ensemble', { ...shape, processorOptions: { ensemble: values(initial) } }));
    input.connect(stage).connect(wet);
    updateEffect = (params) => stage.port.postMessage({ ensemble: values(params) });
    set(dry.gain, 0);
  } else if (type === 'reverb alien') {
    // the Airwindows kAlienSpaceship (room { model alien-spaceship }): the plugin's loop in a worklet, as the offline render; the plugin mixes its own dry sound
    if (!workletReady(context)) throw new Error(`The live AlienSpaceship room: ${whyNot('worklet') || 'the audio worklets are not ready yet, try again in a moment.'}`);
    const knobs = (params) => params.$freeverb?.alien || { regen: 0.5, derez: 0.5, filter: 0.5, early: 0.5, position: 0.5, wet: 0.5 };
    const shape = { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit' };
    const room = node(new AudioWorkletNode(context, 'ample-alien', { ...shape, processorOptions: { knobs: knobs(initial) } }));
    input.connect(room).connect(wet);
    updateEffect = (params) => room.port.postMessage({ knobs: knobs(params) });
    set(dry.gain, 0);
    let suspendTimer = 0;
    suspendHook = (off) => {
      clearTimeout(suspendTimer);
      if (off) suspendTimer = setTimeout(() => room.port.postMessage({ suspended: true }), 150);
      else room.port.postMessage({ suspended: false });
    };
    disposers.push(() => clearTimeout(suspendTimer));
  } else if (type === 'reverb freeverb' || type === 'reverb kcybercity') {
    const city = type === 'reverb kcybercity';   // Airwindows kCyberCity (room { model kcybercity }): the same worklet shape, its own frame model
    // Jezar's Freeverb (room { model freeverb }): the frame model of the offline render in a worklet; the original mixes its own dry sound
    if (!workletReady(context)) throw new Error(`The live ${city ? 'kCyberCity' : 'Freeverb'} room: ${whyNot('worklet') || 'the audio worklets are not ready yet, try again in a moment.'}`);
    const cityKnobs = (params) => params.$kcybercity || { regen: 0.5, position: 1, dryWet: 0.5 };
    const values = (params) => (city ? cityKnobs(params) : params.$freeverb) || { knobs: { roomSize: 0.5, damping: 0.5, width: 1, wet: 0.333, dry: 0.5 }, freeze: 0 };
    const shape = { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit' };
    const room = node(new AudioWorkletNode(context, city ? 'ample-kcybercity' : 'ample-freeverb', { ...shape, processorOptions: values(initial) }));
    input.connect(room).connect(wet);
    updateEffect = (params) => room.port.postMessage(values(params));
    set(dry.gain, 0);
    let suspendTimer = 0;
    suspendHook = (off) => {
      clearTimeout(suspendTimer);
      if (off) suspendTimer = setTimeout(() => room.port.postMessage({ suspended: true }), 150);
      else room.port.postMessage({ suspended: false });
    };
    disposers.push(() => clearTimeout(suspendTimer));
  } else if (type === 'reverb' && workletReady(context)) {
    // the exact room: the integer recurrence of the server (reverb-stream.mjs), also run by the offline render; the dry sound and the mix are inside it
    const room = node(new AudioWorkletNode(context, 'ample-reverb', { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { size: initial.size, decay: initial.decay, mix: initial.mix } }));
    input.connect(room).connect(wet);
    updateEffect = (params) => room.port.postMessage({ size: params.size, decay: params.decay, mix: params.mix });
    let suspendTimer = 0;   // after the wet fade is over a bypassed room stops computing; switching it on wakes it at once
    suspendHook = (off) => {
      clearTimeout(suspendTimer);
      if (off) suspendTimer = setTimeout(() => room.port.postMessage({ suspended: true }), 150);
      else room.port.postMessage({ suspended: false });
    };
    disposers.push(() => clearTimeout(suspendTimer));
  } else if (type === 'reverb') {
    updateEffect = connectReverb(context, input, wet, node);
    updateMix = (params) => { set(dry.gain, 1); set(wet.gain, clamp(number(params, 'mix', 25), 0, 100) / 100); };   // as on the server: the dry sound stays, mix is the level of the room
  } else if (type === 'chorus') {
    // a delay line modulated by a triangle LFO, matching the server's fixed 20 ms base delay with depth/period swept on top (no feedback, unlike flanger)
    // like the server on a stereo sound: the right channel sweeps a quarter of a period ahead of the left (width); one delay line per channel
    const splitter = node(context.createChannelSplitter(2)), merger = node(context.createChannelMerger(2));
    input.channelCount = 2; input.channelCountMode = 'explicit'; input.connect(splitter);
    const lanes = [0, 1].map((channel) => {
      const delay = node(context.createDelay(.05)), lfo = lfoNode(context, clock), lfoGain = node(context.createGain());
      lfo.connect(lfoGain); lfoGain.connect(delay.delayTime); disposers.push(lfo.dispose);
      splitter.connect(delay, channel); delay.connect(merger, 0, channel);
      return { delay, lfo, lfoGain, channel };
    });
    merger.connect(wet);
    updateEffect = (params) => {
      const periodMs = clamp(serverDb(params.period, 1500), 100, 10000), periodSamples = Math.max(2, Math.floor(periodMs * context.sampleRate / 1000));
      for (const { delay, lfo, lfoGain, channel } of lanes) {
        delay.delayTime.value = Math.trunc(CHORUS_BASE_MS * context.sampleRate / 1000) / context.sampleRate;   // the base is fixed (whole samples, as on the server): no smoothing, or the first 100 ms would sweep in from 0
        const depthMs = clamp(serverDb(params.depth, 5), 1, 15);
        set(lfoGain.gain, Math.trunc(depthMs * context.sampleRate / 1000) / context.sampleRate);   // the depth in whole samples (5 ms at 44.1 kHz is 220), as ModDelay on the server
        const offset = channel ? Math.floor(periodSamples / 4) : 0;
        lfo.set({ hz: 1000 / periodMs, type: 'triangle', key: `tri:${periodSamples}:${offset}`, wave: () => triangleWave(periodSamples, offset) });
      }
    };
    updateMix = (params) => { const gains = linearMix(clamp(serverDb(params.mix, 50), 0, 100)); set(dry.gain, gains.dry); set(wet.gain, gains.wet); };
  } else if (type === 'convolution') {
    if (!impulse) throw new Error('Choose an impulse response before previewing convolution.');
    // two convolvers behind a gain pair: a new impulse (length, normalize, another file) is loaded into the idle one and crossfaded in over about 30 ms,
    // so swapping the buffer of a convolver that is playing (which clicks) never happens. The old one is cleared after the fade.
    const predelay = node(context.createDelay(.5)), level = node(context.createGain());
    const convolvers = [0, 1].map(() => { const c = node(context.createConvolver()); c.normalize = false; return c; });
    const fades = [0, 1].map(() => node(context.createGain()));
    input.connect(predelay);
    convolvers.forEach((c, i) => { predelay.connect(c); c.connect(fades[i]).connect(level); });
    level.connect(wet); fades[0].gain.value = 1; fades[1].gain.value = 0;
    let impulseKey = '', built = false, currentImpulse = impulse, active = 0, lastSwap = -1, pending = null, clearTimer = null;
    const fade = (param, value) => { param.cancelScheduledValues(context.currentTime); param.setTargetAtTime(value, context.currentTime, .008); };
    const swapImpulse = (params) => {
      const idle = 1 - active, old = active;
      convolvers[idle].buffer = convolutionImpulse(context, currentImpulse, params);
      fade(fades[idle].gain, 1); fade(fades[old].gain, 0); active = idle; lastSwap = context.currentTime;
      clearTimeout(clearTimer); clearTimer = setTimeout(() => { if (active !== old) convolvers[old].buffer = null; }, 400);
    };
    disposers.push(() => { clearTimeout(clearTimer); clearTimeout(pending); });
    // a curve on mix (percent) or level (dB) is the render's value per sample (ExtraConvolution.cs), played from looping buffers into the gains (as the volume)
    const curves = clock ? { dry: lfoNode(context, clock), wet: lfoNode(context, clock), level: lfoNode(context, clock) } : null;
    if (curves) { curves.dry.connect(dry.gain); curves.wet.connect(wet.gain); curves.level.connect(level.gain); disposers.push(...Object.values(curves).map((c) => c.dispose)); }
    const curveOf = (text, min, max) => {
      const rate = context.sampleRate, samplesPerBar = Math.floor(barBeats() * 60 * rate / Math.max(1, Number(tempo) || 120)), firstBar = clock?.firstBar?.() ?? 1;
      const length = Math.max(2, Math.round(Math.max(.05, clock?.loop() || 1) * rate));
      const values = curves && curvePerSample(text, samplesPerBar, rate, firstBar, length, min, max);
      return values && { key: `${text}:${firstBar}:${samplesPerBar}:${rate}:${length}`, at: (i) => values[Math.min(i, values.length - 1)] };
    };
    updateEffect = (params) => {
      const key = `${params.length}:${params.normalize}`;
      if (key !== impulseKey) {
        const first = !built;
        impulseKey = key; built = true;
        if (first) convolvers[0].buffer = convolutionImpulse(context, currentImpulse, params);
        else if (context.currentTime - lastSwap < .06 && typeof context.startRendering !== 'function') { clearTimeout(pending); pending = setTimeout(() => swapImpulse(params), 70); }   // a fast drag: only the last value is loaded, after the fade in flight has finished
        else swapImpulse(params);
      }
      set(predelay.delayTime, clamp(number(params, 'predelay', 0) / 1000, 0, .5));
      // the level in the block's maths, as Dsp.DbToLinear of the build (#2515); the version is the one the block is read as, as for the distortion
      const levelCurve = curveOf(params.level, -24, 12), M = mathOf(params, version), levelKey = `level:${M.exact ? 'exact' : 'platform'}:`;
      if (levelCurve) { set(level.gain, 0); curves.level.set({ key: levelKey + levelCurve.key, wave: () => (i) => M.exp10(levelCurve.at(i) / 20) }); }
      else { curves?.level.clear(); set(level.gain, M.exp10(number(params, 'level', 0) / 20)); }
    };
    replaceImpulse = (next, params) => { currentImpulse = next; impulseKey = ''; updateEffect(params); };
    updateMix = (params) => {
      const mixCurve = params.enabled === 'off' ? null : curveOf(params.mix, 0, 100);
      if (mixCurve) {
        set(dry.gain, 0); set(wet.gain, 0);
        curves.dry.set({ key: 'dry:' + mixCurve.key, wave: () => (i) => 1 - mixCurve.at(i) / 100 });
        curves.wet.set({ key: 'wet:' + mixCurve.key, wave: () => (i) => mixCurve.at(i) / 100 });
        return;
      }
      curves?.dry.clear(); curves?.wet.clear();
      const amount = clamp(number(params, 'mix', 30), 0, 100) / 100; set(dry.gain, 1 - amount); set(wet.gain, amount);
    };
  } else if (type === 'mda-leslie' && workletReady(context)) {
    // the mda Leslie of the build (mda-leslie-core.mjs) in an AudioWorklet: a turned knob keeps the rotors where they are; without the worklet it passes the sound
    const options = { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: initial } };
    const stage = node(new AudioWorkletNode(context, 'ample-mda-leslie', options));
    input.connect(stage).connect(wet);
    updateEffect = (params) => stage.port.postMessage({ params });
  } else if (type === 'mda-loudness' && workletReady(context)) {
    // the mda Loudness of the build (mda-loudness-core.mjs) in an AudioWorklet: a turned knob keeps the filter memories; without the worklet it passes the sound
    const options = { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: initial, float: floatAll() } };
    const stage = node(new AudioWorkletNode(context, 'ample-mda-loudness', options));
    input.connect(stage).connect(wet);
    updateEffect = (params) => stage.port.postMessage({ params });
  } else if (type === 'mda-subsynth' && workletReady(context)) {
    // the mda SubSynth of the build (mda-subsynth-core.mjs) in an AudioWorklet: a turned knob keeps the filter memories; without the worklet it passes the sound
    const options = { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: initial } };
    const stage = node(new AudioWorkletNode(context, 'ample-mda-subsynth', options));
    input.connect(stage).connect(wet);
    updateEffect = (params) => stage.port.postMessage({ params });
  } else { input.connect(wet); updateEffect = () => {}; }
  const update = (params) => {
    updateEffect(params); set(dry.gain, 0); set(wet.gain, 1); updateMix(params);
    if (params.enabled === 'off') { set(dry.gain, 1); set(wet.gain, 0); }
    suspendHook?.(params.enabled === 'off');
  };
  // start on the values the first update aims at, so the dry sound is not doubled for the first 50 ms while the smoothing settles
  dry.gain.value = initial.enabled === 'off' ? 1 : 0; wet.gain.value = initial.enabled === 'off' ? 0 : 1;
  update(initial);
  // oscillators must be stopped, not just disconnected, or they keep running silently on the shared meter context across every later preview
  const dispose = () => {
    disposers.forEach((value) => value());
    oscillators.forEach((value) => value.stop());
    nodes.forEach((value) => value.disconnect());
  };
  return { update, replaceImpulse, suspends: Boolean(suspendHook), keyInput, setKey, setVoiceGain, loudness, get latency() { return latency; }, dispose };
}

/** Steps (or cycles) per whole note (four beats) of the tremolo, in any meter: the sync value (1/8 is 8, 1/8d 16/3, 1/8t 12), 16 when sync is off (a gate step is a sixteenth then). */
export function liveStepDivision(params) {
  const wholeNotes = syncedPeriod(params.sync, 1);
  return wholeNotes === null ? 16 : 1 / wholeNotes;
}

export function convolutionImpulse(context, input, params) {
  const channels = input.numberOfChannels, ratio = input.sampleRate / context.sampleRate;
  const length = Math.max(1, Math.min(Math.floor(clamp(number(params, 'length', 3), .05, 20) * context.sampleRate), Math.ceil(input.length / ratio)));
  const output = context.createBuffer(1, length, context.sampleRate), samples = output.getChannelData(0);
  const data = Array.from({ length: channels }, (_, index) => input.getChannelData(index));
  let energy = 0;
  for (let index = 0; index < length; index++) {
    const position = index * ratio, first = Math.min(input.length - 1, Math.floor(position)), next = Math.min(input.length - 1, first + 1), fraction = position - first;
    for (const channel of data) samples[index] += (channel[first] * (1 - fraction) + channel[next] * fraction) / channels;
    energy += samples[index] * samples[index];
  }
  // the impulse at the build's rate (decodeImpulseBlob) gives the build's wet level at the rate of this context; without it: unit energy here
  const build = params.normalize !== 'off' && input.buildChannels ? buildImpulseScale(input.buildChannels, { length: String(number(params, 'length', 3)) }, context.sampleRate) : null;
  if (build !== null) for (let index = 0; index < length; index++) samples[index] *= build;
  else if (params.normalize !== 'off' && energy > 0) {
    const scale = 1 / Math.sqrt(energy);
    for (let index = 0; index < length; index++) samples[index] *= scale;
  }
  return output;
}

export function distortionCurve(driveDb, mode, length) {
  const curve = new Float32Array(length), drive = exp10(clamp(driveDb, 0, 36) / 20);
  for (let index = 0; index < length; index++) {
    const input = (index * 2) / (length - 1) - 1, driven = input * drive;
    curve[index] = mode === 'hard' ? clamp(driven, -1, 1) : softShape(driven);
  }
  return curve;
}

export function duckAutomationEvents(pattern, depthDb, releaseMs, duration, tempo) {
  const stepDuration = 60 / Math.max(1, tempo) / 4, floor = exp10(-clamp(depthDb, 0, 40) / 20), events = [];
  const steps = String(pattern || 'x...x...x...x...').padEnd(16, '.').slice(0, 16);
  for (let start = 0; start < duration; start += stepDuration) {
    if (steps[Math.floor(start / stepDuration) % 16] !== 'x') continue;
    const release = Math.min(releaseMs / 1000, duration - start);
    events.push({ start, end: start + release, floor });
  }
  return events;
}

// the room of the server (Effects.cs Reverb): the lows out first, eight damped combs, four all-passes (Freeverb lengths; the right channel a little longer)
const REVERB_COMBS = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], REVERB_ALLPASSES = [556, 441, 341, 225], REVERB_SPREAD = 23;
function connectReverb(context, input, output, node) {
  const splitter = node(context.createChannelSplitter(2)), merger = node(context.createChannelMerger(2)), rate = context.sampleRate;
  const lowCut = node(context.createBiquadFilter());
  lowCut.type = 'highpass'; lowCut.frequency.value = 160; lowCut.Q.value = .5;
  input.channelCount = 2; input.channelCountMode = 'explicit'; input.connect(lowCut).connect(splitter);
  const combs = [], allpasses = [], feeds = [];
  for (let channel = 0; channel < 2; channel++) {
    const sum = node(context.createGain()), feed = node(context.createGain()), spread = channel ? REVERB_SPREAD : 0;
    splitter.connect(feed, channel); feeds.push(feed);
    for (const base of REVERB_COMBS) {
      // the damping (the highs die sooner than the lows) is a gentle low pass inside the loop
      const delay = node(context.createDelay(1)), damp = node(context.createBiquadFilter()), feedback = node(context.createGain());
      damp.type = 'lowpass'; damp.frequency.value = Math.min(rate * .19, rate / 2 - 1); damp.Q.value = .5;
      feed.connect(delay); delay.connect(damp).connect(feedback).connect(delay); delay.connect(sum);
      combs.push({ delay, feedback, samples: base + spread });
    }
    let signal = sum;
    for (const base of REVERB_ALLPASSES) {
      // out = delayed - in; the line takes in + delayed / 2
      const delay = node(context.createDelay(1)), invert = node(context.createGain()), half = node(context.createGain()), stage = node(context.createGain());
      invert.gain.value = -1; half.gain.value = .5;
      signal.connect(invert).connect(stage); signal.connect(delay); delay.connect(stage); delay.connect(half).connect(delay);
      allpasses.push({ delay, samples: base + spread }); signal = stage;
    }
    signal.connect(merger, 0, channel);
  }
  merger.connect(output);
  return (params) => {
    const size = clamp(number(params, 'size', 50), 1, 100), decay = clamp(number(params, 'decay', 60), 0, 95);
    const g = .7 + .28 * decay / 95, level = Math.sqrt(.5 * (1 - g * g) / REVERB_COMBS.length);
    for (const feed of feeds) feed.gain.value = level;
    for (const comb of combs) {
      comb.delay.delayTime.value = Math.max(1, Math.floor(comb.samples * rate / 44100 * (60 + size) / 110)) / rate;
      comb.feedback.gain.value = g;
    }
    for (const allpass of allpasses) allpass.delay.delayTime.value = Math.max(1, Math.floor(allpass.samples * rate / 44100)) / rate;
  };
}

/** The blend follows the server law of the block: 'linear' (dry*(1-m) + wet*m) or 'additive' (the dry sound stays, the effect is added: delay). */
function wetDry(context, input, effect, output, mix, law = 'linear') {
  const dry = context.createGain(), wet = context.createGain(), gains = (law === 'additive' ? additiveMix : linearMix)(mix);
  dry.gain.value = gains.dry;
  wet.gain.value = gains.wet;
  input.connect(dry).connect(output);
  effect.connect(wet).connect(output);   // `effect` is the exit of the processed path; the raw input must not reach it (it would be heard in the wet part as well)
}

// `version`: the version the block is read as; the exact distortion needs it when the block has no oversample line (else the approximate one plays)
export function effectGraph(context, source, output, type, params, tempo, duration, version = undefined) {
  const AudioWorkletNode = floatingNode(version, params);
  if (!effectTypes.has(type) || params.enabled === 'off') { source.connect(output); return; }
  if (type === 'volume') { liveEffectGraph(context, source, output, type, params, tempo); return; }
  if (type === 'eq') {
    const low = context.createBiquadFilter(), mid = context.createBiquadFilter(), high = context.createBiquadFilter();
    const [lowHz, highHz] = [number(params, 'low_hz', 250), number(params, 'high_hz', 3000)].sort((x, y) => x - y);   // in order, as the server (eq 3)
    low.type = 'lowshelf'; low.frequency.value = lowHz; low.gain.value = dbOf(params, 'low', 0);
    mid.type = 'peaking'; mid.frequency.value = Math.sqrt(lowHz * highHz); mid.Q.value = .8; mid.gain.value = dbOf(params, 'mid', 0);
    high.type = 'highshelf'; high.frequency.value = highHz; high.gain.value = dbOf(params, 'high', 0);
    source.connect(low).connect(mid).connect(high).connect(output); return;
  }
  if (type === 'peq') {
    let chain = source;
    for (let n = 1; n <= 6; n++) {
      const band = peqBand(params, n), stage = context.createBiquadFilter();
      stage.type = band.type; stage.frequency.value = band.hz; stage.Q.value = band.q; stage.gain.value = band.gain;
      chain.connect(stage); chain = stage;
    }
    chain.connect(output); return;
  }
  if (type === 'filter' && filterModel(params)) { liveEffectGraph(context, source, output, type, params, tempo); return; }
  if (type === 'filter') {
    const { kind, passes, scale, q } = filterLaw(params);
    let chain = source;
    for (let pass = 0; pass < passes; pass++) {
      const filter = context.createBiquadFilter(); filter.type = kind; filter.frequency.value = number(params, 'cutoff', 1000) * scale; filter.Q.value = q;
      chain.connect(filter); chain = filter;
    }
    chain.connect(output); return;
  }
  if (type === 'compressor') {
    const compressor = context.createDynamicsCompressor(), makeup = context.createGain();
    compressor.threshold.value = dbOf(params, 'threshold', -18); compressor.ratio.value = clamp(number(params, 'ratio', 4), 1, 20);
    compressor.attack.value = number(params, 'attack', 10) / 1000; compressor.release.value = number(params, 'release', 120) / 1000;
    makeup.gain.value = exp10(dbOf(params, 'makeup', 0) / 20); source.connect(compressor).connect(makeup).connect(output); return;
  }
  if (type === 'duck') {
    const gain = context.createGain(); source.connect(gain).connect(output);
    for (const event of duckAutomationEvents(params.pattern, dbOf(params, 'depth', 10), number(params, 'release', 160), duration, tempo)) {
      gain.gain.setValueAtTime(event.floor, event.start); gain.gain.linearRampToValueAtTime(1, event.end);
    }
    return;
  }
  const oversampleKnown = Number.isInteger(version) || String(params.oversample ?? '').trim() !== '';
  if (type === 'distortion' && workletReady(context) && oversampleKnown) {   // the same core as the live graph and the offline JS render
    // the oversample word is resolved here as in the live graph: the core never guesses a version (#2486)
    const resolved = { ...params, oversample: legacyOversample(params.oversample, version) ? LEGACY_OVERSAMPLE : '4x' };
    const options = { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { params: resolved } };
    const stage = new AudioWorkletNode(context, 'ample-distortion', options);
    source.connect(stage).connect(output); return;
  }
  if (type === 'distortion') {
    const shaper = context.createWaveShaper(), tone = context.createBiquadFilter(), level = context.createGain();
    shaper.curve = distortionCurve(number(params, 'drive', 12), params.mode, 2049); shaper.oversample = '4x';
    tone.type = 'lowpass'; tone.frequency.value = number(params, 'tone', 8000); level.gain.value = exp10(number(params, 'level', 0) / 20);
    const effect = context.createGain(); source.connect(shaper).connect(tone).connect(level).connect(effect);
    wetDry(context, source, effect, output, number(params, 'mix', 100)); return;
  }
  if (type === 'delay') {
    // echo[n] = x[n-L] + feedback * echo[n-L] like the server: the first echo is one delay line, the repeats go round a second one. A delay inside a loop costs one render quantum (128 frames) extra, which the loop's delay takes off again.
    const delay = context.createDelay(2), loop = context.createDelay(2), feedback = context.createGain(), effect = context.createGain();
    const time = clamp(syncSamples(params, context.sampleRate, tempo) / context.sampleRate || number(params, 'time', 250) / 1000, .001, 2), quantum = 128 / context.sampleRate;
    delay.delayTime.value = time;
    loop.delayTime.value = Math.max(quantum, time - quantum);
    feedback.gain.value = clamp(serverDb(params.feedback, 35), 0, 90) / 100;
    source.connect(delay).connect(effect); effect.connect(feedback).connect(loop).connect(effect);
    wetDry(context, source, effect, output, clamp(serverDb(params.mix, 30), 0, 100), 'additive'); return;
  }
  if (type === 'chorus') {
    const delay = context.createDelay(.05), lfo = context.createOscillator(), lfoGain = context.createGain(), effect = context.createGain();
    lfo.type = 'triangle'; lfo.frequency.value = 1000 / clamp(number(params, 'period', 1500), 100, 10000);
    lfoGain.gain.value = clamp(number(params, 'depth', 5), 1, 15) / 1000;
    delay.delayTime.value = CHORUS_BASE_MS / 1000;
    lfo.connect(lfoGain).connect(delay.delayTime); lfo.start();
    source.connect(delay).connect(effect);
    wetDry(context, source, effect, output, number(params, 'mix', 50)); return;
  }
  const effect = context.createGain(), level = context.createGain(), update = connectReverb(context, source, effect, (value) => value);
  update(params); level.gain.value = clamp(number(params, 'mix', 25), 0, 100) / 100;
  source.connect(output); effect.connect(level).connect(output);   // as on the server: the dry sound stays, mix is the level of the room
}

export function encodeWav(buffer) {
  const channels = Math.min(2, buffer.numberOfChannels), sampleRate = buffer.sampleRate, frames = buffer.length;
  const bytes = new ArrayBuffer(44 + frames * channels * 2), view = new DataView(bytes);
  const write = (offset, text) => [...text].forEach((character, index) => view.setUint8(offset + index, character.charCodeAt(0)));
  write(0, 'RIFF'); view.setUint32(4, bytes.byteLength - 8, true); write(8, 'WAVE'); write(12, 'fmt '); view.setUint32(16, 16, true);
  view.setUint16(20, 1, true); view.setUint16(22, channels, true); view.setUint32(24, sampleRate, true);
  view.setUint32(28, sampleRate * channels * 2, true); view.setUint16(32, channels * 2, true); view.setUint16(34, 16, true); write(36, 'data'); view.setUint32(40, frames * channels * 2, true);
  const data = Array.from({ length: channels }, (_, channel) => buffer.getChannelData(channel));
  let offset = 44;
  for (let frame = 0; frame < frames; frame++) for (let channel = 0; channel < channels; channel++) {
    const value = clamp(data[channel][frame], -1, 1); view.setInt16(offset, value < 0 ? value * 32768 : value * 32767, true); offset += 2;
  }
  return new Blob([bytes], { type: 'audio/wav' });
}

async function loadInput(takeId, source) {
  return takeCache.getDecoded(takeId, async () => {
    const blob = await source();
    const Audio = window.AudioContext || window.webkitAudioContext;
    if (!Audio) throw new Error('Local audio preview is unavailable in this browser.');
    const context = new Audio();
    try { return await context.decodeAudioData(await blob.arrayBuffer()); } finally { await context.close(); }
  });
}

export const decodedInput = loadInput;

/** An impulse response for the live graph: decoded at the rate of the page, with its channels at the build's rate as `buildChannels` (see convolutionImpulse). */
export async function decodeImpulseBlob(blob) {
  const buffer = await decodePreviewBlob(blob);
  try {
    const decoded = await new OfflineAudioContext(1, 1, BUILD_RATE).decodeAudioData(await blob.arrayBuffer());
    buffer.buildChannels = Array.from({ length: decoded.numberOfChannels }, (_, c) => decoded.getChannelData(c));
  } catch { /* no decoder at that rate: unit energy at the page's rate */ }
  return buffer;
}

export async function decodePreviewBlob(blob) {
  if (!(blob instanceof Blob) || blob.size === 0) throw new Error('The renderer returned no preview audio.');
  const Audio = window.AudioContext || window.webkitAudioContext;
  if (!Audio) throw new Error('Audio analysis is unavailable in this browser.');
  const context = new Audio();
  try { return await context.decodeAudioData(await blob.arrayBuffer()); } finally { await context.close(); }
}

export async function renderApproximatePreview({ takeId, type, params, tempo, source }) {
  const input = await loadInput(takeId, source), Offline = window.OfflineAudioContext || window.webkitOfflineAudioContext;
  if (!Offline) throw new Error('Local audio preview is unavailable in this browser.');
  const duration = Math.min(30, input.duration), frames = Math.max(1, Math.floor(duration * input.sampleRate));
  const context = new Offline(input.numberOfChannels, frames, input.sampleRate), buffer = context.createBuffer(input.numberOfChannels, frames, input.sampleRate);
  for (let channel = 0; channel < input.numberOfChannels; channel++) buffer.copyToChannel(input.getChannelData(channel).subarray(0, frames), channel);
  const sourceNode = context.createBufferSource(), output = context.createGain(); sourceNode.buffer = buffer; output.connect(context.destination);
  effectGraph(context, sourceNode, output, type, params, Number(tempo) || 120, duration); sourceNode.start(0);
  return encodeWav(await context.startRendering());
}

export async function fetchTakeAudio(takeId, role = '') {
  if (!takeId) throw new Error('Build and select the upstream input before previewing this effect.');
  const response = await fetch(`/api/takes/${encodeURIComponent(takeId)}/download?format=wav${role ? `&role=${encodeURIComponent(role)}` : ''}`, { headers: { 'X-Ample-Token': getToken() } });
  if (!response.ok) throw new Error(`Could not read the selected input take (${response.status}).`);
  const blob = await response.blob();
  if (!(blob instanceof Blob) || blob.size === 0) throw new Error('The selected input take has no preview audio.');
  return blob;
}
