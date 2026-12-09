// The reverb 2.0 in the browser (twin of Effects.ReverbWithSections and ReverbTwo.Wet, plan instrument-depth M13): the combs and all-passes of the 1.x room with the feedback of
// every comb set from a decay time, a pre-delay, cuts, damping, diffusion, a type (room, hall, plate, chamber, spring), a colour, early reflections next to the late tail, a
// slow movement of the comb times, a width and a freeze. Deterministic. @ample:reverb-two
import { serverDb } from './server-int.mjs';
import { readReverb, sectionsOfText, roundHalfEven } from './effect-sections.mjs';
import { mixLane, freezeLane } from './clientside-delay-two.mjs';
import { nectarWet } from './clientside-reverb-nectar.mjs';

const COMBS = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], ALL_PASSES = [556, 441, 341, 225], SPRING_PASSES = [37, 53, 71, 97, 131, 173];
const SPREAD = 23, COLOUR_HZ = 2000, RIGHT_TAP_MS = 1.3;
// early reflections: the delay in ms at the size 50 and the gain of each tap (the right side is a little later)
const TAPS = [[7, 0.7], [13, -0.55], [19, 0.45], [27, -0.4], [36, 0.3], [47, -0.25]];
const SHAPES = { hall: [1.8, -0.05, 1, false], plate: [0.55, -0.2, 1.3, false], chamber: [1.25, 0.1, 1, false], spring: [0.35, 0, 1, true] };
const shape = (type) => SHAPES[type] ?? [1, 0, 1, false];
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const combLength = (index, rate, size, right, scale) => Math.max(1, Math.floor((COMBS[index] + (right ? SPREAD : 0)) * rate * (60 + size) * scale / (44100 * 110)));

function allPass(wet, ring, spread) {
  for (let i = 0, at = 0; i < wet.length; i++, at = at + 1 === ring.length ? 0 : at + 1) {
    const delayed = ring[at], into = wet[i] + spread * delayed;
    wet[i] = delayed - spread * into;
    ring[at] = into;
  }
}

/** The room's answer to one channel, without the dry sound. */
export function reverbWet(s, x, rate, size, right, freeze) {
  const length = x.length, pre = roundHalfEven(s.preDelayMs * rate / 1000), [lengthScale, dampAdd, diffusionScale, spring] = shape(s.type);
  const cutOf = (hz) => (hz > 0 ? 1 - Math.exp(-2 * Math.PI * Math.min(hz, rate * 0.49) / rate) : 0);
  const lowCut = cutOf(s.lowCutHz), highCut = cutOf(s.highCutHz), feed = new Float64Array(length), wet = new Float64Array(length);
  let low = 0, high = 0;
  for (let i = pre; i < length; i++) {
    let v = x[i - pre];
    if (lowCut > 0) { low += lowCut * (v - low); v -= low; }
    if (highCut > 0) { high += highCut * (v - high); v = high; }
    feed[i] = v * (1 - freeze(i));
  }
  const damping = 0.9 * clamp(s.damping + dampAdd, 0, 1), depth = s.modDepthMs > 0 && s.modRateHz > 0 ? s.modDepthMs * rate / 1000 : 0;
  for (let c = 0; c < COMBS.length; c++) {
    const ringLength = combLength(c, rate, size, right, lengthScale), ring = new Float64Array(ringLength + (depth > 0 ? Math.ceil(depth) + 2 : 0));
    const feedback = Math.pow(10, -3 * ringLength / (s.seconds * rate)), gain = Math.sqrt(0.5 * (1 - feedback * feedback) / COMBS.length);
    let store = 0;
    if (depth > 0) {
      for (let i = 0; i < length; i++) {
        const move = depth * (1 + Math.sin(2 * Math.PI * s.modRateHz * i / rate + c * 0.9)) / 2, at = i - (ringLength + move);
        let delayed = 0;
        if (at >= 0) {
          const whole = Math.floor(at), part = at - whole, a = ring[whole % ring.length];
          delayed = part === 0 ? a : a + (ring[(whole + 1) % ring.length] - a) * part;
        }
        const f = freeze(i), fb = feedback + (1 - feedback) * f, d = damping * (1 - f);
        store = delayed * (1 - d) + store * d;
        ring[i % ring.length] = feed[i] * gain + store * fb;
        wet[i] += delayed;
      }
      continue;
    }
    for (let i = 0, at = 0; i < length; i++, at = at + 1 === ring.length ? 0 : at + 1) {
      const delayed = ring[at], f = freeze(i), fb = feedback + (1 - feedback) * f, d = damping * (1 - f);
      store = delayed * (1 - d) + store * d;
      ring[at] = feed[i] * gain + store * fb;
      wet[i] += delayed;
    }
  }
  const spread = Math.min(0.95, 0.7 * s.diffusion * diffusionScale);
  for (let a = 0; a < ALL_PASSES.length; a++) allPass(wet, new Float64Array(Math.max(1, Math.trunc((ALL_PASSES[a] + (right ? SPREAD : 0)) * rate / 44100))), spread);
  // a spring rings through a chain of short all-passes: the highs arrive before the lows, which gives the chirp
  if (spring) for (let a = 0; a < SPRING_PASSES.length; a++) allPass(wet, new Float64Array(Math.max(1, Math.trunc((SPRING_PASSES[a] + (right ? 3 : 0)) * rate / 44100))), 0.6);
  if (s.colour !== 0) {
    let lp = 0;
    const coefficient = 1 - Math.exp(-2 * Math.PI * COLOUR_HZ / rate);
    for (let i = 0; i < length; i++) { lp += coefficient * (wet[i] - lp); wet[i] += s.colour * (wet[i] - lp); }
  }
  if (s.early === 0 && s.late === 1) return wet;
  const mixed = new Float64Array(length), scale = (60 + size) / 110;
  for (const [ms, tap] of TAPS) {
    const delay = Math.max(1, roundHalfEven((ms + (right ? RIGHT_TAP_MS : 0)) * scale * rate / 1000));
    for (let i = delay; i < length; i++) mixed[i] += feed[i - delay] * tap;
  }
  for (let i = 0; i < length; i++) mixed[i] = mixed[i] * s.early + wet[i] * s.late;
  return mixed;
}

/**
 * The reverb of a block with sections: [left, right] Float32Arrays (a mono source gets a stereo room). params: size, mix (and $sections as text unless options.sections);
 * options: { specs (the "sections" of the reverb template), sections, beatsPerBar }; timing: { tempo, beatsPerBar, firstBar } for a mix curve and a freeze curve.
 */
export function reverbWithSections(inputChannels, params, rate, signal, timing, options = {}) {
  const frames = inputChannels[0].length, left = inputChannels[0], stereo = inputChannels.length > 1;
  const sections = options.sections ?? sectionsOfText(params.$sections), s = readReverb('reverb', sections, options.specs);
  if (s.nectar) {
    // the measured reverb (room { model nectar }, twin of ReverbNectar): its own dry and wet levels, a side each
    const k = s.nectar, inRight = stereo ? inputChannels[1] : left;
    signal?.throwIfAborted();
    const wetL = nectarWet(k, left, rate, false), wetR = nectarWet(k, inRight, rate, true);
    const mixed = (dry, wet) => Float32Array.from(dry, (v, i) => clamp(v * k.dry + wet[i] * k.wet, -1, 1));
    return [mixed(left, wetL), mixed(inRight, wetR)];
  }
  if (/^\s*"?\s*(auto|lfo|env)\(/.test(String(params.size ?? ''))) throw new Error('reverb: size takes no curve in a reverb with sections');
  const beatsPerBar = Number(timing?.beatsPerBar) || options.beatsPerBar || 4, firstBar = Number(timing?.firstBar) || 1;
  const samplesPerBar = Math.floor(beatsPerBar * 60 * rate * 1000 / Math.round((Number(timing?.tempo) || 120) * 1000));
  const size = clamp(Math.round(serverDb(params.size ?? '50', 50) * 100), 100, 10000) / 100;
  const mix = mixLane(params.mix ?? '25', samplesPerBar, rate, firstBar, frames, 2500), freeze = freezeLane(s.freeze, samplesPerBar, rate, firstBar, frames);
  const dryRight = stereo ? inputChannels[1] : left;
  signal?.throwIfAborted();
  const wetLeft = reverbWet(s, left, rate, size, false, freeze), wetRight = reverbWet(s, dryRight, rate, size, true, freeze);
  if (s.width !== 1) {
    // the width of the room: the side signal of the wet sound, before it meets the dry one
    for (let i = 0; i < frames; i++) {
      const mid = (wetLeft[i] + wetRight[i]) / 2, side = (wetLeft[i] - wetRight[i]) / 2 * s.width;
      wetLeft[i] = mid + side; wetRight[i] = mid - side;
    }
  }
  const mixed = (dry, wet) => Float32Array.from(dry, (v, i) => clamp(v * s.dry + wet[i] * mix(i), -1, 1));
  return [mixed(left, wetLeft), mixed(dryRight, wetRight)];
}
