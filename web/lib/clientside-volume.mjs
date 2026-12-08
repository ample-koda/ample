import { barBeats } from './meter.mjs';
import { serverDb } from './server-int.mjs';
import { gainQ15Wide, volumeCurve } from './volume-auto.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { gainFromCentiDb, hundredths } from './fixed-math.mjs';

const level = (text) => Math.max(-60, Math.min(48, serverDb(text, 0)));

/**
 * Applies the volume block of the server (VolumeRenderer.cs): the gain from the Q15 table, an automated gain (auto, lfo, env, fadein, fadeout) as the server's curve per sample
 * (volume-auto.mjs; `tempo` and `firstBar`, the first bar of the audio, place it in the song), the mono fold and the channel mutes.
 */
export function volumeAudio(audio, params, tempo = 120, firstBar = 1, floatTakes = false) {
  if (params.enabled === 'off') return audio;
  if (floatTakes && !volumeCurve(params.gain, 1, audio.sampleRate, firstBar) && !curvePerSample(params.left_gain, 1, audio.sampleRate, firstBar, 1, -60, 48)
    && !curvePerSample(params.right_gain, 1, audio.sampleRate, firstBar, 1, -60, 48)) return floatVolume(audio, params);
  const rate = audio.sampleRate, samplesPerBar = Math.floor(rate * (barBeats() * 60) / (Number(tempo) || 120));
  const curve = volumeCurve(params.gain, samplesPerBar, rate, firstBar);
  const left = audio.channels[0], right = audio.channels[1] || left, channels = [new Float32Array(left.length), new Float32Array(left.length)];
  const clip = floatTakes ? (x) => x : (x) => Math.max(-1, Math.min(1, x));
  const gain = curve ? 1 : gainQ15Wide(level(params.gain)) / 32768, leftBaseFixed = gainQ15Wide(level(params.left_gain)) / 32768, rightBaseFixed = gainQ15Wide(level(params.right_gain)) / 32768;
  // left_gain and right_gain can be curves too (dB per sample)
  const leftCurve = curvePerSample(params.left_gain, samplesPerBar, rate, firstBar, left.length, -60, 48);
  const rightCurve = curvePerSample(params.right_gain, samplesPerBar, rate, firstBar, left.length, -60, 48);
  for (let i = 0; i < left.length; i++) {
    const leftBase = leftCurve ? gainQ15Wide(Math.round(leftCurve[i] * 100) / 100) / 32768 : leftBaseFixed;
    const rightBase = rightCurve ? gainQ15Wide(Math.round(rightCurve[i] * 100) / 100) / 32768 : rightBaseFixed;
    const g = curve ? curve(i) : gain, l = params.mono === 'on' ? (left[i] + right[i]) / 2 : left[i], r = params.mono === 'on' ? (left[i] + right[i]) / 2 : right[i];
    // ample 1 clips each side at full scale (a 16-bit take); ample 2 keeps the float
    channels[0][i] = params.left === 'off' ? 0 : clip(l * g * leftBase);
    channels[1][i] = params.right === 'off' ? 0 : clip(r * g * rightBase);
  }
  return { sampleRate: rate, channels };
}

// ample 2 with fixed gains (VolumeRenderer, float take): the Q15 gain times the Q15 side gain as one integer, one multiplication per sample, no clip
function floatVolume(audio, params) {
  const q = (text) => gainFromCentiDb(Math.max(-6000, Math.min(4800, hundredths(text ?? '0', 0))));
  const gain = q(params.gain), leftGain = gain * q(params.left_gain), rightGain = gain * q(params.right_gain);
  const left = audio.channels[0], right = audio.channels[1] || left, n = left.length, out = [new Float32Array(n), new Float32Array(n)];
  for (let i = 0; i < n; i++) {
    let l = left[i], r = right[i];
    if (params.mono === 'on') l = r = (l + r) / 2;
    out[0][i] = params.left === 'off' ? 0 : l * leftGain / 1073741824;
    out[1][i] = params.right === 'off' ? 0 : r * rightGain / 1073741824;
  }
  return { sampleRate: audio.sampleRate, channels: out };
}
