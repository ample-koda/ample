import { pause } from './yield-slice.mjs';
import { BitcrusherCore } from './bitcrusher-core.mjs';
import { floatAll } from './float-all.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { barBeats } from './meter.mjs';
const number = (value, fallback, min, max) => {
  const parsed = Number.parseFloat(String(value ?? '').replace(/dBFS|dB|%/gi, '').trim());
  return Math.max(min, Math.min(max, Number.isFinite(parsed) ? parsed : fallback));
};

/** Applies AMPLE's bit-depth quantization and sample hold to decoded float buffers. */
export async function bitcrusherAudio(audio, params, signal, tempo = 120, firstBar = 1) {
  if (params.enabled === 'off') return audio;
  const probe = new BitcrusherCore(1);
  probe.configure(params);
  if (probe.passes) return audio;
  // a curve on bits or downsample (Effects.CrushCurved): a whole number per sample, rounded half up; the hold counter starts at the first sample
  const rate = audio.sampleRate, length = audio.channels[0]?.length ?? 0, samplesPerBar = Math.floor(rate * (barBeats() * 60) / (Number(tempo) || 120));
  const bitsCurve = curvePerSample(params.bits, samplesPerBar, rate, firstBar, length, 2, 16);
  const holdCurve = curvePerSample(params.downsample, samplesPerBar, rate, firstBar, length, 1, 64);
  if (bitsCurve || holdCurve) return { sampleRate: rate, channels: audio.channels.map((source) => crushCurved(source, probe, bitsCurve, holdCurve)) };
  const channels = [];
  for (const source of audio.channels) {
    // the core of the live worklet, one channel at a time from the first sample: the same arithmetic as while a knob moves
    const core = new BitcrusherCore(1), output = new Float32Array(source.length);
    core.configure(params);
    for (let start = 0; start < source.length; start += 65536) {
      signal?.throwIfAborted();
      core.process([source], [output], start, Math.min(source.length, start + 65536));
      await pause();
    }

    channels.push(output);
  }
  return { sampleRate: audio.sampleRate, channels };
}

function crushCurved(source, core, bitsCurve, holdCurve) {
  const out = new Float32Array(source.length), fixedBits = 16 - core.shift, mixQ = core.mixQ;
  let held = 0, count = 0;
  for (let i = 0; i < source.length; i++) {
    const dry = floatAll() ? source[i] * 32768 : Math.trunc(Math.max(-1, Math.min(1, source[i])) * 32768);
    const bits = bitsCurve ? Math.max(2, Math.min(16, Math.round(bitsCurve[Math.min(i, bitsCurve.length - 1)]))) : fixedBits;
    const hold = holdCurve ? Math.max(1, Math.min(64, Math.round(holdCurve[Math.min(i, holdCurve.length - 1)]))) : core.hold;
    if (count === 0) held = floatAll() ? Math.floor(dry / 2 ** (16 - bits)) * 2 ** (16 - bits) : (dry >> (16 - bits)) << (16 - bits);
    if (++count >= hold) count = 0;
    out[i] = floatAll() ? (dry * (10000 - mixQ) / 10000 + held * mixQ / 10000) / 32768
      : Math.max(-1, Math.min(1, (Math.trunc(dry * (10000 - mixQ) / 10000) + Math.trunc(held * mixQ / 10000)) / 32768));   // as BitcrusherCore
  }
  return out;
}
