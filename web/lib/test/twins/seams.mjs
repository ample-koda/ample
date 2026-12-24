import { regionChain } from '../../region-chain.mjs';
import { seamWindows, sumChannels } from '../../seam-windows.mjs';

// a channel as runs of one value: [[count, value], ...]
const channel = (runs) => Float32Array.from(runs.flatMap(([count, value]) => Array(count).fill(value)));

export default {
  windows: ({ channels, rate }) => seamWindows(channels.map(channel), rate),
  sum: ({ a, b }) => sumChannels(a.map((c) => Float32Array.from(c)), b.map((c) => Float32Array.from(c))).map((c) => [...c]),
  source: ({ blocks, block }) => regionChain(blocks.map((b) => ({ ...b, froms: b.froms ?? [] })), block, false).source,
};
