// The part of a take that the live window covers, in a song with later tempos or meters: the take starts at the bar of its block (origin, seconds of the song), the window at its own
// bar (window, end). The same cut as the built takes get in live-chain.js (mappedWindow), for a sound the browser makes itself. Node-safe.

/** audio: { sampleRate, channels }; seconds of the song. Returns the part of the take in the window; what lies before the block is silence. */
export function cutToWindow(audio, { origin, window, end }) {
  const rate = audio.sampleRate, length0 = audio.channels[0].length;
  const from = Math.round((window - origin) * rate);   // below 0: the block starts after the window does
  const length = Math.max(1, Math.min(Math.round((end - window) * rate), length0 - from));
  if (from === 0 && length >= length0) return audio;
  return { sampleRate: rate, channels: audio.channels.map((channel) => {
    const out = new Float32Array(length), part = channel.subarray(Math.max(0, from), Math.max(0, from + length));
    if (part.length) out.set(part, Math.max(0, -from));
    return out;
  }) };
}
