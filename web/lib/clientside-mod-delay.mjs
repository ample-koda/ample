import { pause } from './yield-slice.mjs';
import { floatAll } from './float-all.mjs';

/**
 * Shared implementation of AMPLE's triangle-modulated, linearly interpolated delay, with the geometry of the server (Effects.cs ModDelay): base and depth are whole samples
 * (depth 5 ms at 44.1 kHz is 220 samples, not 220.5: half a sample off made the chorus -18 dB from the render), the triangle is the integer one (0..32767), the delay is kept in
 * 1/256 sample and is never below 2 samples. The signal itself stays in floats.
 */
/** With `stereoQuarter` the second channel sweeps a quarter of a period ahead (the chorus, so a stereo sound gets width). */
export async function modDelayAudio(audio, { baseMs, depthMs, periodMs, feedback, mix, stereoQuarter = false, depthCurve = null, periodCurve = null, feedbackCurve = null }, signal) {
  const rate = audio.sampleRate, baseSamples = Math.trunc(baseMs * rate / 1000), depthSamples = Math.trunc(depthMs * rate / 1000), period = Math.max(2, Math.floor(periodMs * rate / 1000)), mixAmount = Math.max(0, Math.min(100, mix)) / 100;
  const feedbackAmount = Math.max(0, Math.min(90, feedback)) / 100, mixHundredths = Math.round(Math.max(0, Math.min(100, mix)) * 100), channels = [];
  for (const [channelIndex, input] of audio.channels.entries()) {
    const fl = floatAll(), output = new Float32Array(input.length), write = new (fl ? Float64Array : Float32Array)(input.length);
    const offset = stereoQuarter && channelIndex === 1 ? Math.floor(period / 4) : 0;
    // curves on depth (ms) and period (ms): the triangle then runs on a phase that adds up 1 / period per sample from the start of the render
    let cycles = stereoQuarter && channelIndex === 1 ? 0.25 : 0;
    for (let start = 0; start < input.length; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(input.length, start + 65536);
      for (let i = start; i < end; i++) {
        let triangle;
        if (periodCurve) {
          const frac = cycles - Math.floor(cycles);
          triangle = Math.trunc(frac < 0.5 ? frac * 2 * 32767 : (1 - frac) * 2 * 32767);
          cycles += 1 / Math.max(2, Math.floor(periodCurve[i] * rate / 1000));
        } else {
          const phase = (i + offset) % period, half = Math.max(1, Math.floor(period / 2));
          triangle = Math.trunc(phase < half ? phase * 32767 / half : (period - phase) * 32767 / half);
        }
        const depthNow = depthCurve ? Math.trunc(depthCurve[i] * rate / 1000) : depthSamples;
        const delayQ8 = Math.max(2 * 256, baseSamples * 256 + Math.floor((triangle - 16384) * depthNow * 256 / 16384));
        const positionQ8 = i * 256 - delayQ8;
        let delayed = 0;
        if (positionQ8 >= 0) {
          const index = Math.floor(positionQ8 / 256), fraction = (positionQ8 - index * 256) / 256, source = feedbackAmount > 0 || feedbackCurve ? write : input;
          // float mode: the build's integer fraction, (a * (256 - frac) + b * frac) / 256
          delayed = fl ? (source[index] * (256 - (positionQ8 - index * 256)) + source[Math.min(index + 1, i)] * (positionQ8 - index * 256)) / 256
            : source[index] * (1 - fraction) + source[Math.min(index + 1, i)] * fraction;
        }
        // a feedback curve (percent) per sample, in the hundredths of the fixed value (twin of ModDelay in Effects.cs)
        if (fl) {
          // float mode: delayed * feedback / 10000 and the mix in hundredths, as ModDelayD (nothing truncated)
          const feedbackHundredths = feedbackCurve ? Math.max(0, Math.min(9000, Math.round(feedbackCurve[i] * 100))) : Math.round(Math.max(0, Math.min(90, feedback)) * 100);
          write[i] = input[i] + delayed * feedbackHundredths / 10000;
          output[i] = input[i] * (10000 - mixHundredths) / 10000 + delayed * mixHundredths / 10000;
          continue;
        }
        write[i] = input[i] + delayed * (feedbackCurve ? Math.max(0, Math.min(9000, Math.round(feedbackCurve[i] * 100))) / 10000 : feedbackAmount);
        output[i] = input[i] * (1 - mixAmount) + delayed * mixAmount;
      }
      await pause();
    }
    channels.push(output);
  }
  return { sampleRate: rate, channels };
}
