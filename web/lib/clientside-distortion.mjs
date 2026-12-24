import { pause } from './yield-slice.mjs';
import { DistortionCore } from './distortion-core.mjs';
import { barBeats } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { mixPercent } from './clientside-control-curves.mjs';
import { roomParams } from './room-curves.mjs';
import { floatAll } from './float-all.mjs';

/** blockVersion: the version the block is read as (blockVersion of drum-grid.mjs), needed when params write no oversample.
 * Applies AMPLE's hard/soft transfer, tone low-pass and wet/dry blend with floating-point buffers (the core is shared with the live worklet). */
export async function distortionAudio(audio, written, signal, tempo = 120, firstBar = 1, blockVersion = undefined) {
  if (written.enabled === 'off') return audio;
  // a float take with curves ample-legacy-v0.3.0 plays a mix curve at 100 %, as ample 3 did (RoomCurves)
  const params = roomParams('distortion', written, floatAll());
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
    const core = new DistortionCore(audio.sampleRate, 1);
    core.configure(params, blockVersion);   // the oversample of a block without the line follows its version
    core.curves = curves.drive || curves.level || curves.tone || curves.mix ? curves : null;
    // the 4x shaping is late by core.latency frames: feed that many zeros after the end and drop as many at the start (the build does the same)
    const late = core.latency, input = late ? new Float32Array(source.length + late) : source, output = new Float32Array(input.length);
    if (late) input.set(source);
    for (let start = 0; start < input.length; start += 65536) {
      signal?.throwIfAborted();
      core.process([input], [output], start, Math.min(input.length, start + 65536));
      await pause();
    }
    channels.push(late ? output.slice(late) : output);
  }
  return { sampleRate: audio.sampleRate, channels };
}
