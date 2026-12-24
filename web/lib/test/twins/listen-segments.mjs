import { playSegments, silentWindows, takeTimeAt } from '../../listen-segments.mjs';

// a channel is written as runs: [frames, level] with the sign of the level turning every frame
const samples = (runs) => Float32Array.from(runs.flatMap(([frames, level]) => Array.from({ length: frames }, (_, i) => (i % 2 ? -level : level))));

export default {
  silentWindows: ({ channels, rate, ...options }) => silentWindows(channels.map(samples), rate, options),
  playSegments: ({ flags, windowSec, start, end, ...options }) => playSegments({ flags, windowSec }, { start, end }, options),
  takeTimeAt: ({ segments, time }) => takeTimeAt(segments, time),
};
