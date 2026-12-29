import { pause } from './yield-slice.mjs';
import { barBeats } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { curveAt } from './clientside-control-curves.mjs';
import { readWidth, sectionsOfText } from './effect-sections.mjs';
import { floatAll } from './float-all.mjs';
import { exp } from './engine-math.mjs';   // EngineMath of the build (WidthTwo.cs) in every song version (no math word)

/** Applies AMPLE's mid/side width matrix to stereo input; mono remains unchanged. */
export async function widthAudio(audio, params, signal, tempo = 120, firstBar = 1, options = {}) {
  if (params.enabled === 'off' || audio.channels.length < 2) return audio;
  if (params.$sections !== undefined || options.sections) return widthWithSections(audio, params, signal, tempo, firstBar, options);
  const points = Array.isArray(params.width) ? params.width : null, parsed = points ? 100 : Number.parseFloat(params.width), width = Math.max(0, Math.min(200, Number.isFinite(parsed) ? parsed : 100));
  const samplesPerBar = Math.floor(audio.sampleRate * (barBeats() * 60) / (Number(tempo) || 120));
  // a control on the width comes as points (WidthControl)
  const curve = points ? curveAt(points, firstBar, samplesPerBar, audio.channels[0].length, (v) => Math.max(0, Math.min(200, v)))
    : curvePerSample(params.width, samplesPerBar, audio.sampleRate, firstBar, audio.channels[0].length, 0, 200);   // a curve on the width: percent per sample
  // ample 3 (float-all): the build's order of Effects.WidthD (the side times the width in hundredths over 20000, or the curve in percent over 200);
  // a 16-bit song keeps the order it always had (side times the percent over 200), so its bytes do not move
  const fl = floatAll(), hundredths = Math.round(width * 100);
  const left = new Float32Array(audio.channels[0].length), right = new Float32Array(audio.channels[1].length);
  for (let start = 0; start < left.length; start += 65536) {
    signal?.throwIfAborted();
    const end = Math.min(left.length, start + 65536);
    for (let i = start; i < end; i++) {
      const mid = (audio.channels[0][i] + audio.channels[1][i]) / 2;
      const side = !fl ? (audio.channels[0][i] - audio.channels[1][i]) * (curve ? curve[i] : width) / 200
        : curve ? (audio.channels[0][i] - audio.channels[1][i]) * curve[i] / 200 : (audio.channels[0][i] - audio.channels[1][i]) * hundredths / 20000;
      left[i] = mid + side; right[i] = mid - side;
    }
    await pause();
  }
  return { sampleRate: audio.sampleRate, channels: [left, right] };
}

/**
 * Width 2.0 (twin of Effects.WidthWithSections): the image section gives the width up to 1000, the levels of the mid and the side signal, and a frequency below which the side
 * signal is taken out (two one-pole low-passes of it are subtracted). options: { specs (the "sections" of the width template), sections (read sections, else params.$sections as text) }.
 */
async function widthWithSections(audio, params, signal, tempo, firstBar, options) {
  const rate = audio.sampleRate, frames = audio.channels[0].length, patch = readWidth('width', options.sections ?? sectionsOfText(params.$sections), options.specs);
  const text = patch.widthText.replace(/^"|"$/g, '').trim();
  const samplesPerBar = Math.floor(rate * (barBeats() * 60) / (Number(tempo) || 120));
  const curve = curvePerSample(text, samplesPerBar, rate, firstBar, frames, 0, 1000);
  let fixed = 100;
  if (!curve) {
    const number = text.replace(/%$/, '').trim();
    fixed = /^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/.test(number) ? Number(number) : NaN;
    if (!(fixed >= 0 && fixed <= 1000)) throw new Error(`width: image: width ${text} is a number from 0 to 1000 or a curve`);
  }
  const cut = patch.monoBelowHz > 0 ? 1 - exp(-2 * Math.PI * Math.min(patch.monoBelowHz, rate * 0.49) / rate) : 0;
  let low1 = 0, low2 = 0;
  const left = new Float32Array(frames), right = new Float32Array(frames), [a, b] = audio.channels;
  for (let start = 0; start < frames; start += 65536) {
    signal?.throwIfAborted();
    const end = Math.min(frames, start + 65536);
    for (let i = start; i < end; i++) {
      let mid = (a[i] + b[i]) / 2, side = (a[i] - b[i]) / 2;
      if (cut > 0) { low1 += cut * (side - low1); low2 += cut * (low1 - low2); side -= low2; }
      side = side * (curve ? curve[Math.min(i, curve.length - 1)] : fixed) / 100 * patch.side;
      mid *= patch.mid;
      left[i] = Math.max(-1, Math.min(1, mid + side)); right[i] = Math.max(-1, Math.min(1, mid - side));   // the build ends in 16 bits
    }
    await pause();
  }
  return { sampleRate: rate, channels: [left, right] };
}
