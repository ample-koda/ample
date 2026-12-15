// The LFO waves of the server's modulation effects, sample for sample, as value functions of the sample index counted from the start of the take (local-preview follow-up F4).
// The live graph plays them from a looping buffer that starts with the loop, so the sweep of a chorus, flanger, phaser, tremolo or filter LFO has the phase it has in the render
// (an OscillatorNode starts wherever the graph was built). Values are -1..1, the same signal the oscillator had.
import { tremoloShape, panGainsOf } from './clientside-tremolo.mjs';
import { cos } from './engine-math.mjs';   // EngineMath.Cos of the build's filter LFO (Effects.cs) in every song version (no math word)

/**
 * The integer triangle of ModDelay (chorus, flanger) exactly as the server reads it: t = 0..32767 rising over half a period, the delay moves by (t - 16384) / 16384 of the depth
 * (so the top is 0.99994, not 1). Period in whole samples; starts at -1.
 */
export function triangleWave(periodSamples, offset = 0) {
  const period = Math.max(2, Math.floor(periodSamples)), half = Math.max(1, Math.floor(period / 2));
  return (i) => { const phase = (i + offset) % period, t = Math.trunc(phase < half ? phase * 32767 / half : (period - phase) * 32767 / half); return (t - 16384) / 16384; };
}

/** The phaser's integer triangle (0..32767 truncated), as -1..1. */
export function phaserWave(periodSamples) {
  const period = Math.max(2, Math.floor(periodSamples)), half = Math.max(1, Math.floor(period / 2));
  return (i) => { const phase = i % period, t = Math.trunc(phase < half ? phase * 32767 / half : (period - phase) * 32767 / half); return t / 32767 * 2 - 1; };
}

/** The filter LFO: `cycles` per bar of `barSamples`, shape sine (starts low), triangle, saw or square (0..1 in the render, -1..1 here). */
export function filterWave(shape, cycles, barSamples) {
  return (i) => {
    const phase = (((i / barSamples * cycles) % 1) + 1) % 1;
    const wave = shape === 'triangle' ? (phase < .5 ? phase * 2 : 2 - phase * 2) : shape === 'saw' ? phase : shape === 'square' ? (phase < .5 ? 0 : 1) : .5 - .5 * cos(2 * Math.PI * phase);
    return wave * 2 - 1;
  };
}

/**
 * The tremolo LFO: hz, shape sine, triangle (starts at +1), square, saw-up or saw-down, phase in degrees; `origin` is the song sample of the first sample of the
 * take (the wave follows the song, so a range has the phase of the whole song).
 */
export function tremoloWave(shape, hz, rate, phaseDegrees = 0, origin = 0) {
  const phase = phaseDegrees / 360;
  return (i) => {
    const t = (origin + i) * hz / rate + phase;
    return tremoloShape(shape, t - Math.floor(t));
  };
}

/** The gain of one side of the autopan along the tremolo wave (side 0 left, 1 right), linear or equal-power, as the build (TremoloMath.PanGains). */
export function autopanWave(side, wave, depth, equalPower) {
  return (i) => panGainsOf(depth, wave(i), equalPower)[side];
}

/** Fills a mono buffer of `length` samples with a wave (value function of the sample index). */
export function fillWave(target, wave) {
  for (let i = 0; i < target.length; i++) target[i] = wave(i);
  return target;
}
