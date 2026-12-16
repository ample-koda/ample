// The live mixer of a mixer or bus block: one gain and one balance per input lane, a sum, and (bus) one gain, a mute and the song-wide solo. Persistent Web Audio nodes: a fader
// only sets AudioParams, so it is heard while it moves. The numbers are those of the server (Renderers.cs Mixer, PanTable): gains rounded to whole dB, pan l/c/r or -32..32 per input.
import { panGains } from './mix-laws.mjs';
import { serverDb } from './server-int.mjs';
import { faderGain } from './volume-auto.mjs';
import { floatAll } from './float-all.mjs';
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
  const anySolo = Array.from({ length: 16 }, (_, k) => on(solos, k)).some(Boolean);
  return Array.from({ length: lanes }, (_, k) => !on(mutes, k) && (!anySolo || on(solos, k)));
}

/** The lane settings of a mixer block's parameters: [{ gainDb, pan, audible }] for `lanes` lanes. */
export function laneSettings(params, lanes) {
  const gains = words(params.gains, '0'), pans = words(params.pan, 'c'), audible = audibleLanes(params, lanes);
  return Array.from({ length: lanes }, (_, k) => ({ gainDb: clamp(roundedDb(gains[k]) ?? 0, -60, 48), pan: panValue(pans[k]), audible: audible[k] }));
}

/** Whether a bus is silent: its own mute, or another bus has solo and this one has not. */
export const busMuted = (params, anySolo) => params.mute === 'on' || (anySolo && params.solo !== 'on');

/**
 * The send block (plan local-preview 2.6): two sums of the same inputs, `through` (plain sum) and `send` (each input at its own level, default -12 dB), as the offline sendAudioBuffers.
 * Returns { lanes, update(params), output (through), sendOutput, dispose }; update reads `levels`.
 */
export function sendGraph(context, lanes) {
  const through = mixerGraph(context, lanes), send = mixerGraph(context, lanes), inputs = Array.from({ length: lanes }, () => context.createGain());
  inputs.forEach((input, k) => { input.connect(through.lanes[k]); input.connect(send.lanes[k]); });
  const update = (params) => {
    const levels = words(params.levels, '-12 -12 -12 -12');
    through.update({ gains: '0', pan: 'c' });
    const level = (text) => { const v = Number.parseInt(String(text ?? '').replace(/dB/gi, ''), 10); return Number.isFinite(v) ? clamp(v, -60, 48) : -12; };   // as the offline send: whole dB, -12 when it is not a number
    send.update({ gains: Array.from({ length: lanes }, (_, k) => String(level(levels[k]))).join(' '), pan: 'c' });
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

export function mixerGraph(context, lanes, { bus = false } = {}) {
  const nodes = [], make = (node) => { nodes.push(node); return node; };
  const output = make(context.createGain()), master = make(context.createGain());
  master.connect(output);
  const smooth = (param, value) => { param.cancelScheduledValues(context.currentTime); param.setTargetAtTime(value, context.currentTime, .01); };
  const strips = Array.from({ length: lanes }, () => {
    const input = make(context.createGain()), gain = make(context.createGain()), splitter = make(context.createChannelSplitter(2)), merger = make(context.createChannelMerger(2));
    const left = make(context.createGain()), right = make(context.createGain());
    input.channelCount = 2; input.channelCountMode = 'explicit'; input.connect(gain).connect(splitter);   // a mono lane is spread over both sides first
    splitter.connect(left, 0); splitter.connect(right, 1); left.connect(merger, 0, 0); right.connect(merger, 0, 1); merger.connect(master);
    return { input, gain, left, right };
  });
  const setLane = (k, { gainDb, pan, audible = true }) => {
    const strip = strips[k]; if (!strip) return;
    const { left, right } = balanceGains(pan);
    smooth(strip.gain.gain, audible ? exp10(gainDb / 20) : 0); smooth(strip.left.gain, left); smooth(strip.right.gain, right);
  };
  const update = (params, { anySolo = false } = {}) => {
    laneSettings(params, lanes).forEach((lane, k) => setLane(k, lane));
    // the fader of the whole mix (Fader.cs): a fixed one scales the master; a moving one is never live (live-chain-model plays the take)
    let still = 32768;
    try { const f = faderGain(params.fader, params['fader-curve'], 1, context.sampleRate); if (typeof f === 'number') still = f; } catch { still = 32768; }
    if (bus) smooth(master.gain, busMuted(params, anySolo) ? 0 : exp10(clamp(Number.parseInt(params.gain, 10) || 0, -60, 48) / 20) * still / 32768);
    else smooth(master.gain, still / 32768);
  };
  return { lanes: strips.map((strip) => strip.input), update, setLane, output, dispose: () => nodes.forEach((node) => node.disconnect()) };
}
