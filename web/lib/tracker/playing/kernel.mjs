// The twin of src/Ample.Tracker/Playing/Kernel.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Tables.cpp and WindowedFIR.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { sin } from '../../deterministic-math.mjs';

// The weights that read a sample between its frames, made once.
export const Kernel = {
  // Places between two frames of the eight-point sinc.
  Phases: 4096,
};
// Four weights for each 1/256 of a frame, whole numbers of 1/16384.
Kernel.Cubic = kernelMakeCubic();
// Eight weights for each place, for a sample that is read at its own rate or slower.
Kernel.Sinc = kernelMakeSinc(9.6377, 0.97);
// The same for a sample that is read more than 1.1875 times as fast.
Kernel.SincDown = kernelMakeSinc(8.5, 0.5);
// The same for a sample that is read more than 1.5 times as fast.
Kernel.SincDownMore = kernelMakeSinc(7.0, 0.425);

export function kernelMakeCubic() {
  let table = new Float64Array(1024);
  for (let i = 0; i < 256; i++) {
    let t = i / 256.0, tt = t * t, ttt = tt * t;
    table[i * 4] = Math.trunc((-0.5 * t + tt - 0.5 * ttt) * 16384) / 16384;
    table[i * 4 + 1] = Math.trunc((1 - 2.5 * tt + 1.5 * ttt) * 16384) / 16384;
    table[i * 4 + 2] = Math.trunc((0.5 * t + 2 * tt - 1.5 * ttt) * 16384) / 16384;
    table[i * 4 + 3] = Math.trunc((-0.5 * tt + 0.5 * ttt) * 16384) / 16384;
  }

  return table;
}

export function kernelMakeSinc(beta, cutoff) {
  let table = new Float64Array(Kernel.Phases * 8);
  let all = kernelBessel(beta), wide = Math.PI * cutoff;
  for (let phase = 0; phase < Kernel.Phases; phase++) {
    for (let tap = 0; tap < 8; tap++) {
      let x = 3 - tap + phase / Kernel.Phases, turn = x * wide, value = 1;
      if (x !== 0) {
        value = sin(turn) * kernelBessel(beta * Math.sqrt(Math.max(0.0, 1 - x * x / 16))) / (all * turn);
      }
      table[phase * 8 + tap] = value * cutoff;
    }
  }

  return table;
}

// The modified Bessel function of order 0, by its series.
export function kernelBessel(y) {
  let sum = 1, term = 1, half = y * y / 4;
  for (let k = 1; k <= 40; k++) {
    term *= half / (k * k);
    sum += term;
  }

  return sum;
}
