import { ReverbStream } from './reverb-stream.mjs';
import { floatAll } from './float-all.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { reverbWithSections } from './clientside-reverb-two.mjs';
import { roomParams } from './room-curves.mjs';

/** Bytes the reverb needs: the feed and the wet sum (8 bytes a sample each) and the output (4) per channel, and a little for the rings. */
export function reverbWorkingSetBytes(frames, channels) { return (frames * channels * 20) + 65536; }

/**
 * The room of the server, sample for sample (the core is reverb-stream.mjs, which the live AudioWorklet runs too): the input loses its lows (160 Hz), eight damped combs ring
 * in parallel and four all-passes smooth the tail; the dry sound stays and mix sets the level of the room. Integer arithmetic like the server.
 */
// a mono source gets a stereo room, as on the server (reverb 6): the right channel of the room is a little longer
const asStereo = (channels) => (channels.length === 1 ? [channels[0], channels[0]] : channels);

export function processReverbBuffer(inputChannels, written, sampleRate, signal, timing = null, options = {}) {
  if (written.$sections !== undefined || options.sections) return reverbWithSections(inputChannels, written, sampleRate, signal, timing, options);
  // a float take with curves ample-legacy-v0.3.0 plays the default size and decay, as ample 3 did (RoomCurves)
  const params = roomParams('reverb', written, floatAll());
  const frames = inputChannels[0]?.length || 0;
  // curves step 9: a size or a decay written as a curve (auto, lfo, env) follows it, with the song time ({ tempo, beatsPerBar, firstBar })
  const samplesPerBar = timing ? Math.round(sampleRate * 60 / (Number(timing.tempo) || 120) * (Number(timing.beatsPerBar) || 4)) : 0;
  const curveOf = (name, min, max) => (timing ? curvePerSample(params[name], samplesPerBar, sampleRate, Number(timing.firstBar) || 1, frames, min, max) : null);
  const sizes = curveOf('size', 1, 100), decays = curveOf('decay', 0, 95);
  return asStereo(inputChannels).map((input, channel) => {
    const stream = new ReverbStream(sampleRate, channel === 1 ? 1 : 0), output = new Float32Array(frames);
    stream.configure(params);
    const curved = !!(sizes || decays);
    if (curved) stream.useCurves(sizes, decays, params);
    for (let i = 0; i < frames; i++) {
      if ((i & 0x1FFF) === 0) signal?.throwIfAborted();
      output[i] = curved ? stream.processCurved(input[i]) : stream.process(input[i]);
    }
    return output;
  });
}

export async function processReverbChannels(inputChannels, params, sampleRate, signal, timing = null, options = {}) {
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-reverb-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local reverb preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      worker.onmessage = ({ data }) => data.error ? reject(new Error(data.error)) : resolve(data.channels.map((channel) => new Float32Array(channel)));
      worker.onerror = (event) => reject(new Error(event.message || 'The local reverb preview failed.'));
      const channels = asStereo(inputChannels).map((channel) => channel.slice());
      worker.postMessage({ channels: channels.map((channel) => channel.buffer), params, sampleRate, timing, options, floatAll: floatAll() }, channels.map((channel) => channel.buffer));
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}

