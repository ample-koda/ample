import { pause } from './yield-slice.mjs';
import { panGains } from './mix-laws.mjs';
import { panPoints, panCurve } from './live-pan-auto.mjs';
import { barBeats } from './meter.mjs';
import { RoundPanEngine, knobsOfText, toSample } from './mda-roundpan-core.mjs';
import { floatAll } from './float-all.mjs';

/**
 * Applies the pan of the server: a table of gains, stereo balanced and mono spread to stereo. A pan written as auto(...), lfo(...) or env(...) is the server's curve (live-pan-auto.mjs):
 * the gains of the points joined by straight lines, counted from the start of the song (`firstBar` is the first bar of the audio).
 */
export async function panAudio(audio, params, signal, tempo = 120, firstBar = 1) {
  if (params.enabled === 'off') return audio;
  if (String(params.model ?? '').trim().replace(/^"|"$/g, '') === 'mda-roundpan') return roundPanAudio(audio, params, signal);
  const rate = audio.sampleRate, samplesPerBar = Math.floor(rate * (barBeats() * 60) / (Number(tempo) || 120)), points = panPoints(params.pan, samplesPerBar, rate, true);
  if (points) {
    const stereo = audio.channels.length > 1, from = stereo ? audio.channels.slice(0, 2) : [audio.channels[0], audio.channels[0]], curves = ['left', 'right'].map((side) => panCurve(points, Math.max(1, firstBar), samplesPerBar, side, stereo)), result = [];
    for (let channel = 0; channel < 2; channel++) {
      const source = from[channel], output = new Float32Array(source.length), curve = curves[channel];
      for (let start = 0; start < source.length; start += 65536) {
        signal?.throwIfAborted();
        const end = Math.min(source.length, start + 65536);
        for (let i = start; i < end; i++) output[i] = source[i] * curve(i);
        await pause();
      }
      result.push(output);
    }
    return { sampleRate: rate, channels: result };
  }
  const pan = Math.max(-32, Math.min(32, Number.parseFloat(params.pan) || 0));
  const { left: leftScale, right: rightScale } = panGains(pan, audio.channels.length > 1);   // the table of the server (PanTable)
  const channels = audio.channels.length > 1 ? audio.channels.slice(0, 2) : [audio.channels[0], audio.channels[0]], result = [];
  for (let channel = 0; channel < 2; channel++) {
    const source = channels[channel], output = new Float32Array(source.length), scale = channel ? rightScale : leftScale;
    for (let start = 0; start < source.length; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(source.length, start + 65536);
      for (let i = start; i < end; i++) output[i] = source[i] * scale;
      await pause();
    }
    result.push(output);
  }
  return { sampleRate: audio.sampleRate, channels: result };
}

/**
 * The mda RoundPan (model mda-roundpan): the same engine as the build (mda-roundpan-core.mjs), in chunks, with the output as 16-bit samples
 * (times 32768, rounded and clipped as the build writes them). A mono input is played on both channels.
 */
async function roundPanAudio(audio, params, signal) {
  const engine = new RoundPanEngine(audio.sampleRate, knobsOfText(params));
  const stereo = audio.channels.length > 1, left = audio.channels[0], right = stereo ? audio.channels[1] : left;
  const outL = new Float32Array(left.length), outR = new Float32Array(left.length);
  for (let start = 0; start < left.length; start += 65536) {
    signal?.throwIfAborted();
    const end = Math.min(left.length, start + 65536);
    engine.process(left.subarray(start, end), right.subarray(start, end), outL.subarray(start, end), outR.subarray(start, end), end - start);
    if (!floatAll()) for (let i = start; i < end; i++) { outL[i] = toSample(outL[i]) / 32768; outR[i] = toSample(outR[i]) / 32768; }
    await pause();
  }
  return { sampleRate: audio.sampleRate, channels: [outL, outR] };
}
