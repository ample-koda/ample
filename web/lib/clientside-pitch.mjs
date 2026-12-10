import { isAutomation } from './automation-model.mjs';
import { panPoints } from './live-pan-auto.mjs';
import { bendChannels } from './clientside-autotune.mjs';
import { absolute, parse } from './notes-model.mjs';
import { barBeats } from './meter.mjs';
import { pitchChannel } from './pitch-core.mjs';
import { hundredths } from './fixed-math.mjs';
import { repsychoChannels } from './mda-repsycho.mjs';
export function pitchWorkingSetBytes(frames, channels, method) { return frames * channels * (method === 'wsola' ? 20 : 16); }

/**
 * The move in semitones per sample of a pitch curve, as the engine reads it: semitones auto(bar:value, ...) (also in seconds), lfo, env, or the points of a control (a list of
 * { sample, value }); values in semitones, or percent of range when range is set.
 */
export function pitchCurve(text, rangeText, sampleRate, tempo, firstBar, length) {
  const samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round(tempo * 1000));
  const points = panPoints(text, samplesPerBar, sampleRate, true);
  if (!points) throw new Error('Only a pitch curve with points is previewed here.');
  // as Effects.cs: the range in hundredths of a semitone (1.5 is 150), each point in hundredths (rounded half away from zero), with a range a percent of it (truncated)
  const range = Math.min(4800, Math.max(0, hundredths(rangeText ?? '', 0)));
  const cents = points.map((p) => {
    // Point: decimal value * 100, half away from zero (the 1e-9 keeps 1.005 at 101 as the decimal text gives it)
    const value = Math.sign(p.value) * Math.floor(Math.abs(p.value) * 100 + 0.5 + 1e-9);
    return { at: p.sample, value: range > 0 ? Math.trunc(Math.max(-10000, Math.min(10000, value)) * range / 10000) : Math.max(-4800, Math.min(4800, value)) };
  });
  const curve = new Float64Array(length);
  let segment = 0;
  for (let i = 0; i < length; i++) {
    const absolute = (firstBar - 1) * samplesPerBar + i;
    while (segment + 1 < cents.length && absolute >= cents[segment + 1].at) segment++;
    if (absolute < cents[0].at || segment + 1 >= cents.length) { curve[i] = (absolute < cents[0].at ? cents[0].value : cents.at(-1).value) / 100; continue; }
    const a = cents[segment], b = cents[segment + 1];
    // Automation.CurveFrom: the start plus the truncated step (truncating the sum gave one less on a falling segment)
    curve[i] = (a.value + Math.trunc((b.value - a.value) * (absolute - a.at) / Math.max(1, b.at - a.at))) / 100;
  }
  return curve;
}

/** A float channel as the 16-bit values the worker reads. */
const pcm16 = (input) => {
  const pcm = new Int16Array(input.length);
  for (let i = 0; i < input.length; i++) pcm[i] = Math.round(Math.max(-1, Math.min(1, input[i])) * (input[i] < 0 ? 32768 : 32767));
  return pcm;
};

/** The fixed move without a worker (the conformance render): the same values and steps as the worker path of processPitchChannels. */
export function pitchChannelsHere(inputChannels, sampleRate, params) {
  if (String(params.method ?? '').trim() === 'repsycho') return repsychoChannels(inputChannels, params);   // the mda RePsycho!, bit for bit with the build
  const method = String(params.method || 'wsola').toLowerCase(), semitones = Number(params.semitones ?? '0');
  if (!Number.isFinite(semitones)) throw new Error('Pitch semitones must be a finite number.');
  return inputChannels.map((input) => pitchChannel(pcm16(input), Math.round(semitones * 100), sampleRate, method));
}

export async function processPitchChannels(inputChannels, sampleRate, params, signal, { tempo = 120, firstBar = 1 } = {}) {
  if (String(params.method ?? '').trim() === 'repsycho') return repsychoChannels(inputChannels, params);   // the mda RePsycho!, bit for bit with the build
  const method = String(params.method || 'wsola').toLowerCase();
  if (isAutomation(params.semitones) || Array.isArray(params.semitones)) {
    const curve = pitchCurve(params.semitones, params.range, sampleRate, tempo, firstBar, inputChannels[0].length);
    signal?.throwIfAborted();
    return bendChannels(inputChannels, sampleRate, (position) => curve[Math.min(curve.length - 1, Math.max(0, Math.round(position)))], method === 'voice');
  }
  if (method === 'voice') throw new Error('Voice pitch-period detection remains server-rendered for preview.');
  const semitones = Number(params.semitones ?? '0');
  if (!Number.isFinite(semitones)) throw new Error('Pitch semitones must be a finite number.');
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-pitch-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local pitch preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      worker.onmessage = ({ data }) => data.error ? reject(new Error(data.error)) : resolve(data.channels.map((channel) => new Float32Array(channel)));
      worker.onerror = (event) => reject(new Error(event.message || 'The local pitch preview failed.'));
      const channels = inputChannels.map(pcm16);
      worker.postMessage({ channels: channels.map((channel) => channel.buffer), cents: Math.round(semitones * 100), method, sampleRate }, channels.map((channel) => channel.buffer));
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}

/** The bend in semitones per sample of a midi-clip (its bend curve in percent of bend_range, 2 when empty, plus the ;bend= of single notes), or null when nothing bends. */
export function clipBendCurve(params, sampleRate, tempo, firstBar, length) {
  const clean = (v) => String(v ?? '').replace(/^"|"$/g, '').trim();
  const samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round(tempo * 1000));
  const curve = new Float64Array(length);
  let any = false;
  const bend = clean(params.bend);
  if (isAutomation(bend)) {
    const range = Math.min(48, Math.max(1, Number.parseInt(clean(params.bend_range), 10) || 2));
    const part = pitchCurve(bend, String(range), sampleRate, tempo, firstBar, length);
    for (let i = 0; i < length; i++) { curve[i] = part[i]; if (part[i]) any = true; }
  }
  const text = clean(params.notes);
  if (/;bend=-?[1-9]/.test(text)) {
    const ppq = Number(params.ppq) > 0 ? Number(params.ppq) : 1_000_000;
    for (const note of absolute(parse(text, ppq))) {
      if (!note.bend) continue;
      const from = Math.round(note.at / ppq * samplesPerBar / 4) - (firstBar - 1) * samplesPerBar, span = Math.max(1, Math.round(note.length / ppq * samplesPerBar / 4));
      for (let i = Math.max(0, from); i < Math.min(length, from + span); i++) curve[i] += Math.max(-2400, Math.min(2400, note.bend)) / 100 * (i - from) / span;
      any = true;
    }
  }
  return any ? curve : null;
}
