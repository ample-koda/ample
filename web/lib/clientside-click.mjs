/**
 * The `click` block in the browser: the same integer square bursts as the server's ExtraClick.cs, one per beat (two or four with per_beat),
 * a louder, higher one on the first beat of every bar (accent), 25 ms long at most with a linear fade. The server writes 16-bit samples; here they are divided by 32768.
 */

import { barBeats } from './meter.mjs';
import { floatAll } from './float-all.mjs';

const burst = (samples, start, sampleRate, accent, step) => {
  const length = Math.min(Math.max(1, Math.trunc(sampleRate * 25 / 1000)), step);
  const period = Math.max(2, Math.trunc(sampleRate / (accent ? 1500 : 1000)));
  const peak = accent ? 16000 : 9000;
  for (let k = 0; k < length && start + k < samples.length; k++) {
    // ample 3: the burst falls linearly with no integer step (ClickTake.FloatAt)
    const amplitude = floatAll() ? peak * (length - k) / length : Math.trunc(peak * (length - k) / length);
    samples[start + k] = Math.fround(((Math.trunc(k / Math.trunc(period / 2))) % 2 === 0 ? amplitude : -amplitude) / 32768);
  }
};

/**
 * The clicks of a block on the clock of a song with later tempos or meters (ClickTake with a span): one at every beat the clock has, as many in a bar as its meter has
 * (the last one of a 7/8 bar is cut at the bar line), and every burst as long as the shortest gap between two clicks allows (25 ms at most). `clock` runs from the first bar.
 */
export function clickOnClock(params, clock, bars, sampleRate) {
  const text = (name) => String(params[name] ?? '').trim().replace(/^"+|"+$/g, '');
  const accent = text('accent').toLowerCase() !== 'off';
  const written = text('per_beat'), requested = /^\s*[+-]?\d+\s*$/.test(written) ? Number(written) : 1;
  const perBeat = [1, 2, 4].includes(requested) ? requested : 1;
  const samples = new Float32Array(Math.max(0, clock.frames(1, bars))), at = [], loud = [];
  for (let bar = 1; bar <= bars; bar++) {
    for (let j = 0; j < Math.ceil(clock.beatsInBar(bar) * perBeat - 1e-9); j++) { at.push(clock.frameOf(bar, Math.trunc(j * 1_000_000 / perBeat))); loud.push(accent && j === 0); }
  }
  let length = Math.max(1, Math.trunc(sampleRate * 25 / 1000));
  for (let i = 1; i < at.length; i++) length = Math.min(length, Math.max(1, at[i] - at[i - 1]));
  at.forEach((start, i) => burst(samples, start, sampleRate, loud[i], length));
  return samples;
}

/** The clicks of a block over `bars` bars (what the server renders for one placement), as a mono Float32Array. */
export function clickBars(params, bars, samplesPerBar, sampleRate) {
  // ControlBlocks.Text: trimmed, quotes off; per_beat is a whole number (int.TryParse), so "4x" is not 4
  const text = (name) => String(params[name] ?? '').trim().replace(/^"+|"+$/g, '');
  const accent = text('accent').toLowerCase() !== 'off';
  const written = text('per_beat'), requested = /^\s*[+-]?\d+\s*$/.test(written) ? Number(written) : 1;
  const perBeat = [1, 2, 4].includes(requested) ? requested : 1;
  const samples = new Float32Array(Math.max(0, bars * samplesPerBar));
  const perBar = barBeats() * perBeat, inBar = Math.ceil(perBar);   // clicks in a bar: 4 in 4/4, 3 in 3/4, 3.5 in 7/8
  const step = Math.max(1, Math.trunc(samplesPerBar / perBar));
  for (let bar = 0; bar < bars; bar++) for (let j = 0; j < inBar; j++) burst(samples, bar * samplesPerBar + Math.trunc(j * samplesPerBar / perBar), sampleRate, accent && j === 0, step);
  return samples;
}

/**
 * Places the clicks on the song timeline for a preview range: silence outside the block's parts, the clicks of every part inside.
 * @param {{at:number,length:number}[]} parts the placements of the block (first bar and length in bars)
 */
export function clickAudio(params, parts, samplesPerBar, sampleRate, firstBar, bars) {
  const out = new Float32Array(Math.max(0, bars * samplesPerBar));
  if (String(params.enabled ?? 'on') === 'off') return { sampleRate, channels: [out] };
  for (const part of parts) {
    const from = Math.max(firstBar, part.at), to = Math.min(firstBar + bars, part.at + part.length);
    if (to <= from) continue;
    out.set(clickBars(params, part.length, samplesPerBar, sampleRate).subarray((from - part.at) * samplesPerBar, (to - part.at) * samplesPerBar), (from - firstBar) * samplesPerBar);
  }
  return { sampleRate, channels: [out] };
}
