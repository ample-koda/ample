import { pause } from './yield-slice.mjs';
import { DistortionCore } from './distortion-core.mjs';
import { barBeats } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { mixPercent } from './clientside-control-curves.mjs';

/** Applies AMPLE's hard/soft transfer, tone low-pass and wet/dry blend with floating-point buffers (the core is shared with the live worklet). */
export async function distortionAudio(audio, params, signal, tempo = 120, firstBar = 1) {
  if (params.enabled === 'off') return audio;
  const rate = audio.sampleRate, length = audio.channels[0]?.length ?? 0, samplesPerBar = Math.floor(rate * (barBeats() * 60) / (Number(tempo) || 120));
  // a curve on drive (dB), level (dB), tone (Hz) or mix (percent, in whole bars as the server) follows every sample
  const curves = {
    drive: curvePerSample(params.drive, samplesPerBar, rate, firstBar, length, 0, 36),
    level: curvePerSample(params.level, samplesPerBar, rate, firstBar, length, -24, 12),
    tone: curvePerSample(params.tone, samplesPerBar, rate, firstBar, length, 500, 16000),   // curves step 8
    mix: mixPercent(params.mix, firstBar, samplesPerBar, rate, length),
  };
  const channels = [];
  for (const source of audio.channels) {
    const output = new Float32Array(source.length), core = new DistortionCore(audio.sampleRate, 1);
    core.configure(params);
    core.curves = curves.drive || curves.level || curves.tone || curves.mix ? curves : null;
    for (let start = 0; start < source.length; start += 65536) {
      signal?.throwIfAborted();
      core.process([source], [output], start, Math.min(source.length, start + 65536));
      await pause();
    }
    channels.push(output);
  }
  return { sampleRate: audio.sampleRate, channels };
}
