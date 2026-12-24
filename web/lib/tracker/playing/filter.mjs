// The twin of src/Ample.Tracker/Playing/Filter.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Snd_flt.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { exp10, exp2 } from '../../deterministic-math.mjs';

// The numbers of the resonant filter, made once: a cutoff is a whole number of steps, so two tables give every frequency.
export const Filter = {
  // Steps of an octave with the range of IT.
  Steps: 12288,
  // Steps of an octave with the extended range of OpenMPT.
  WideSteps: 10240,
};
// 110 x 2^(0.25 + n / 128) for n up to 7 octaves.
Filter.Coarse = filterMakeCoarse();
// 2^(n / 12288), 96 values.
Filter.Fine = filterMakeFine(96, Filter.Steps);
// 2^(n / 10240), 80 values.
Filter.WideFine = filterMakeFine(80, Filter.WideSteps);
// 10^(-0.009375 n): the damping of a resonance.
Filter.Damping = filterMakeDamping();

// The frequency of a cutoff (0 to 127) with an envelope (-256 to 256), at most half the rate.
export function filterFrequency(cutoff, envelope, wide, rate) {
  let step = cutoff * (envelope + 256), size = wide ? 80 : 96;
  let hertz = Filter.Coarse[Math.trunc(step / size)] * (wide ? Filter.WideFine[step % size] : Filter.Fine[step % size]);
  return Math.min(Math.min(20000.0, Math.max(120.0, hertz)), rate * 0.5);
}

export function filterMakeCoarse() {
  let table = new Float64Array(896);
  for (let i = 0; i < 896; i++) table[i] = 110 * exp2(0.25 + i / 128.0);
  return table;
}

export function filterMakeFine(count, octave) {
  let table = new Float64Array(count);
  for (let i = 0; i < count; i++) table[i] = exp2(i / octave);
  return table;
}

export function filterMakeDamping() {
  let table = new Float64Array(128);
  for (let i = 0; i < 128; i++) table[i] = exp10(-0.009375 * i);
  return table;
}
