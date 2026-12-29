// The physical block (STK) in a song with later tempos or meters, on the clock: the span of the block as ONE bar, the notes placed on the frames of the song (RenderClock.Prepare), the
// same player as the build (stk/stk-models.mjs). Node-safe.
import { synthOneVoices } from './synth-one.mjs';
import { blockText, withTuning, PHYSICAL_DEFAULTS } from './physical-stream.mjs';
import { playerOf } from './physical-song.mjs';
import { instrumentFloatSample } from './instrument-float.mjs';
import { tieFramesOf } from './note-frames.mjs';

/**
 * The take of a physical block: { sampleRate, channels: [left, right] } over `samplesPerBar` frames (the span), or null when the block is off.
 * job: { params, notes (placed on the span), rate, samplesPerBar, beatsPerBar, seed, version (the version of the block: tuning) }.
 */
export function physicalOnClock({ params, notes, rate, samplesPerBar, beatsPerBar, seed, version = 4, float = false }) {
  const text = blockText(withTuning(params, version), PHYSICAL_DEFAULTS);
  const tieFrames = tieFramesOf(params), length = samplesPerBar;
  const { voices } = synthOneVoices(notes, { firstBar: 1, barCount: 1, samplesPerBar, beatsPerBar, rate, ...(Number.isInteger(tieFrames) ? { tieFrames } : {}) });
  const played = voices.map((n) => ({ start: n.start, held: n.held, pitch: n.pitch + (n.fine / 100.0), velocity: n.velocity }));
  const player = playerOf(text, played, { rate, samplesPerBar, length, seed: BigInt(seed) });
  if (!player) return null;
  const left = new Float32Array(length);
  // ample 3 (float): the player's own value, (float)(x / 32768), nothing rounded or clipped (PhysicalRenderer.cs: InstrumentFloat.Sample(take.Next(), 1.0))
  if (float) for (let i = 0; i < length; i++) { player.run(); left[i] = instrumentFloatSample(player.out, 1); }
  else for (let i = 0; i < length; i++) left[i] = player.nextSample() / 32768;
  return { sampleRate: rate, channels: [left, Float32Array.from(left)] };
}
