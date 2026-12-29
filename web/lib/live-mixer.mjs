// The live mixer of a mixer or bus block: one gain and one balance per input lane, a sum, and (bus) one gain, a mute and the song-wide solo. Persistent Web Audio nodes: a fader
// only sets AudioParams, so it is heard while it moves. The numbers are those of the server (Renderers.cs Mixer, PanTable): gains rounded to whole dB, pan l/c/r or -32..32 per input.
import { panGains } from './mix-laws.mjs';
import { serverDb } from './server-int.mjs';
import { faderGain } from './volume-auto.mjs';
import { floatAll } from './float-all.mjs';
import { LISTED_INPUTS, channelCurves, channelList, channelOwn, isChannelCurve, sendLevel, wholeCurve } from './mix-channels.mjs';
import { barBeats } from './meter.mjs';
import { exp10 } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)
const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
/** A whole number as the server reads it (int.TryParse): an optional sign and digits only. "-12.041", "6dB" or "x" are not numbers there, and the lane then gets 0. */
export const wholeNumber = (token) => (/^\s*[+-]?\d{1,9}\s*$/.test(String(token ?? '')) ? Number.parseInt(token, 10) : null);
/**
 * One level of the gains list of a mixer or bus as the server reads it (Effects.cs ReadRoundedDb, mixer v4): the leading number, with a decimal part rounded to the
 * nearest whole decibel (halves away from zero), so "-4.5" is -5, "-10.44" is -10 and "6dB" is 6; text that does not start with a number is null (the lane gets 0).
 */
export const roundedDb = (token) => serverDb(token, null);
const words = (value, fallback) => String(value ?? fallback).replace(/^"|"$/g, '').trim().split(/\s+/).filter(Boolean);

/** The pan of one lane as -32..32: l and left are -32, r and right 32, c, centre and center 0, or a number. */
export function panValue(token) {
  const text = String(token ?? 'c').toLowerCase();
  if (text === 'l' || text === 'left') return -32;
  if (text === 'r' || text === 'right') return 32;
  return clamp(serverDb(text, 0), -32, 32);
}

/**
 * Left and right scale of a lane for a pan, like the server's mixer (Renderers.cs, PanTable): the gain of the pan table divided by its centre gain and capped at 1,
 * so the far side gets quieter by the square-root law and the near side is left alone; the centre is exactly 1 on both sides.
 */
export function balanceGains(pan) {
  if (!pan) return { left: 1, right: 1 };
  return panGains(pan, true);
}

/** Which inputs of a mixer are heard, from its `mutes` and `solos` (one on/off per input, as the server: a mute wins over a solo, any solo silences the inputs without one). */
export function audibleLanes(params, lanes) {
  const on = (list, k) => String(list[k] ?? 'off').toLowerCase() === 'on';
  const mutes = words(params.mutes, 'off'), solos = words(params.solos, 'off');
  const anySolo = Array.from({ length: Math.max(LISTED_INPUTS, lanes) }, (_, k) => on(solos, k)).some(Boolean);   // as many as the mixer has: 16, or more
  return Array.from({ length: lanes }, (_, k) => !on(mutes, k) && (!anySolo || on(solos, k)));
}

/** The lane settings of a mixer block's parameters: [{ gainDb, pan, audible }] for `lanes` lanes. */
export function laneSettings(params, lanes) {
  // gain2 and pan2 go before the items of the lists; one that follows a curve gets its curve in mixerGraph
  const gains = channelList(params, 'gain'), pans = channelList(params, 'pan'), audible = audibleLanes(params, lanes);
  return Array.from({ length: lanes }, (_, k) => ({ gainDb: clamp(roundedDb(gains[k]) ?? 0, -60, 48), pan: panValue(pans[k]), audible: audible[k] }));
}

/** Whether a bus is silent: its own mute, or another bus has solo and this one has not. */
export const busMuted = (params, anySolo) => params.mute === 'on' || (anySolo && params.solo !== 'on');

/**
 * The send block (plan local-preview 2.6): two sums of the same inputs, `through` (plain sum) and `send` (each input at its own level, default -12 dB), as the offline sendAudioBuffers.
 * Returns { lanes, update(params), output (through), sendOutput, dispose }; update reads `levels`.
 */
export function sendGraph(context, lanes, options = {}) {
  // the level curves (level1 to level4) are the gains of the second sum, with the law of a send: -60 dB is nothing
  const curveOf = (params, k, timing, rate) => { const level = isChannelCurve(channelOwn(params, 'level', k + 1)) ? sendLevel(params, k + 1, timing, rate) : null;
    return level && { gain: level, left: null, right: null }; };
  const through = mixerGraph(context, lanes), send = mixerGraph(context, lanes, { ...options, bus: false, curveOf }), inputs = Array.from({ length: lanes }, () => context.createGain());
  inputs.forEach((input, k) => { input.connect(through.lanes[k]); input.connect(send.lanes[k]); });
  const update = (params) => {
    const levels = channelList(params, 'level');   // level2 goes before the item of the list
    through.update({ gains: '0', pan: 'c' });
    const level = (text) => { const v = Number.parseInt(String(text ?? '').replace(/dB/gi, ''), 10); return Number.isFinite(v) ? clamp(v, -60, 48) : -12; };   // as the offline send: whole dB, -12 when it is not a number
    const curves = Object.fromEntries(Object.entries(params).filter(([name, value]) => /^level\d$/.test(name) && isChannelCurve(value)));
    send.update({ gains: Array.from({ length: lanes }, (_, k) => String(level(levels[k]))).join(' '), pan: 'c', ...curves });
  };
  update({});
  return { lanes: inputs, update, output: through.output, sendOutput: send.output, dispose: () => { inputs.forEach((n) => n.disconnect()); through.dispose(); send.dispose(); } };
}

/**
 * Builds the mixer into the graph. Returns { lanes: [GainNode inputs], update(params, { anySolo }), setLane(k, { gainDb, pan }), output, dispose }.
 * setLane moves one lane right now (a fader being dragged); update takes all the parameters of the block (after a write to the song).
 */
/** The region merge (issue 79): the body of a loop and its processed seam add up, and the sum saturates at full scale like the 16 bit sum of the build. Lane 0 is the body, lane 1 the region. */
export function regionMergeGraph(context) {
  const nodes = [], make = (node) => { nodes.push(node); return node; };
  const output = make(context.createGain());
  // ample 3: a float sum passes full scale (the float take has no clamp); before it, the 16 bit sum saturates
  const saturate = floatAll() ? output : make(context.createWaveShaper());
  if (saturate !== output) { saturate.curve = Float32Array.of(-1, 1); saturate.connect(output); }   // a straight line between the full scales: what lies outside them stays on them
  const inputs = [0, 1].map(() => { const input = make(context.createGain()); input.channelCount = 2; input.channelCountMode = 'explicit'; input.connect(saturate); return input; });
  return { lanes: inputs, update() { /* nothing to set: a region merge has no knobs */ }, setLane() {}, output, dispose: () => nodes.forEach((node) => node.disconnect()) };
}

/**
 * options: bus; clock ({ position, loop, firstBar, tracked }), curveNode (lfoNode of studio/preview/audio.js: a looping buffer that follows the loop) and tempo let the curves of the block play as the
 * build has them, a value at every sample (gain2, pan2, the gain of a bus, the fader); without them a curve stands still. curveOf: the curves of one lane (a send has another law).
 */
export function mixerGraph(context, lanes, { bus = false, clock = null, curveNode = null, tempo = 120, curveOf = (params, k, timing, rate) => channelCurves(params, k + 1, timing, rate) } = {}) {
  const nodes = [], make = (node) => { nodes.push(node); return node; };
  const output = make(context.createGain()), master = make(context.createGain());
  master.connect(output);
  const smooth = (param, value) => { param.cancelScheduledValues(context.currentTime); param.setTargetAtTime(value, context.currentTime, .01); };
  const moving = clock && curveNode ? new Map() : null;   // the name of a param -> { node, on }: made when it is wanted
  /** Gives a param its curve (wave: a function that makes the Q15 function of the sample), or the number that holds. */
  const follow = (name, param, wave, key, still) => {
    let one = moving?.get(name);
    if (!wave || !moving) {
      if (one?.on) { one.node.clear(); one.on = false; }
      smooth(param, still);
      return;
    }
    if (!one) { one = { node: curveNode(context, clock), on: false }; one.node.connect(param); moving.set(name, one); }
    if (!one.on) { param.cancelScheduledValues(context.currentTime); param.setValueAtTime(0, context.currentTime); one.on = true; }   // the curve is added to the number of the param
    one.node.set({ key, wave: () => { const q15 = wave(); return (i) => q15(i) / 32768; } });
  };
  const strips = Array.from({ length: lanes }, () => {
    const input = make(context.createGain()), gain = make(context.createGain()), splitter = make(context.createChannelSplitter(2)), merger = make(context.createChannelMerger(2));
    const left = make(context.createGain()), right = make(context.createGain());
    input.channelCount = 2; input.channelCountMode = 'explicit'; input.connect(gain).connect(splitter);   // a mono lane is spread over both sides first
    splitter.connect(left, 0); splitter.connect(right, 1); left.connect(merger, 0, 0); right.connect(merger, 0, 1); merger.connect(master);
    return { input, gain, left, right };
  });
  const setLane = (k, { gainDb, pan, audible = true }, curves = null, key = '') => {
    const strip = strips[k]; if (!strip) return;
    const { left, right } = balanceGains(pan), made = curves?.();
    follow(`gain${k}`, strip.gain.gain, audible && made?.gain ? () => curves().gain : null, `${key}:gain`, audible ? exp10(gainDb / 20) : 0);
    follow(`left${k}`, strip.left.gain, made?.left ? () => curves().left : null, `${key}:left`, left);
    follow(`right${k}`, strip.right.gain, made?.right ? () => curves().right : null, `${key}:right`, right);
  };
  const update = (params, { anySolo = false } = {}) => {
    const rate = context.sampleRate, timing = { samplesPerBar: Math.floor(barBeats() * 60 * rate / Math.max(1, Number(tempo) || 120)), firstBar: clock?.firstBar?.() ?? 1 };
    const at = `${timing.firstBar}:${timing.samplesPerBar}:${rate}`;
    // a text the build refuses is no curve here either: the number of the list holds
    const tried = (read) => { try { return read(); } catch { return null; } };
    laneSettings(params, lanes).forEach((lane, k) => {
      const curves = moving ? () => tried(() => curveOf(params, k, timing, rate)) : null;
      setLane(k, lane, curves, `${params[`gain${k + 1}`] ?? params[`level${k + 1}`]}|${params[`pan${k + 1}`]}|${at}`);
    });
    // the fader of the whole mix (Fader.cs) and the gain of a bus: fixed ones scale the master, a curve on one of them carries both
    let still = 32768;
    try { const f = faderGain(params.fader, params['fader-curve'], 1, context.sampleRate); if (typeof f === 'number') still = f; } catch { still = 32768; }
    const silent = bus && busMuted(params, anySolo), whole = moving && !silent ? tried(() => wholeCurve(params, bus, timing, rate)) : null;
    const level = silent ? 0 : bus ? exp10(clamp(Number.parseInt(params.gain, 10) || 0, -60, 48) / 20) * still / 32768 : still / 32768;
    follow('whole', master.gain, whole && (() => wholeCurve(params, bus, timing, rate)), `${params.gain}|${params.fader}|${params['fader-curve']}|${at}`, level);
  };
  const dispose = () => { for (const { node } of moving?.values() ?? []) node.dispose(); nodes.forEach((node) => node.disconnect()); };
  return { lanes: strips.map((strip) => strip.input), update, setLane, output, dispose };
}
