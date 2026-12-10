// The transients of a recording for the slices of a sampler 2.0 (twin of SampleOnsets.Find in src/Ample.Audio/Engine/SampleOnsets.cs): windows of
// 5 ms, a window whose energy rises above the four before it (20 ms) by a factor set by the sensitivity and is no more than 40 dB under the loudest window
// starts a part; the strongest rises win, and two starts are never closer than the gap. Integers (BigInt for the comparison of two rises).

export const MAX_PARTS = 36;
// the windows a rise is measured against (20 ms): a low note whose cycle is shorter than that does not look like a hit
const BEHIND = 4;

/** The start of every part after the first, in samples, rising. mono: Int16Array of the played part; gap in samples; parts 2 to 36. */
export function sampleOnsets(mono, rate, sensitivity, gap, parts) {
  const hop = Math.max(1, Math.trunc(rate / 200)), windows = Math.trunc(mono.length / hop);
  const wanted = Math.max(1, Math.min(MAX_PARTS, parts)) - 1;
  if (windows < 2 || wanted === 0) return [];
  const energy = new Array(windows);
  let loudest = 0;
  for (let k = 0; k < windows; k++) {
    let sum = 0;
    for (let i = k * hop, end = i + hop; i < end; i++) sum += mono[i] * mono[i];
    energy[k] = sum;
    if (sum > loudest) loudest = sum;
  }
  const rise = 125 + Math.trunc(15 * (100 - Math.max(0, Math.min(100, sensitivity))) / 4);
  const quietest = Math.floor((loudest + 9999) / 10000), found = [];
  for (let k = 1; k < windows; k++) {
    let before = 0;
    for (let i = Math.max(0, k - BEHIND); i < k; i++) before = Math.max(before, energy[i]);
    if (energy[k] * 100 > before * rise && energy[k] >= quietest) found.push({ window: k, energy: energy[k], before: before + 1 });
  }
  found.sort((a, b) => {
    const left = BigInt(b.energy) * BigInt(a.before), right = BigInt(a.energy) * BigInt(b.before);
    return left > right ? 1 : left < right ? -1 : a.window - b.window;
  });
  const starts = [];
  for (const { window } of found) {
    const at = window * hop;
    if (at < gap) continue;
    if (starts.some((s) => Math.abs(s - at) < gap)) continue;
    starts.push(at);
    if (starts.length === wanted) break;
  }
  return starts.sort((a, b) => a - b);
}
