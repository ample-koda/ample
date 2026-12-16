import { splitAtBars, tieContinues, tiesRestrike } from './note-frames.mjs';
import { preRollBar, cutRange } from './pre-roll.mjs';
import { mathOf } from './sample-math.mjs';

self.onmessage = ({ data }) => {
  try {
    const { channels: sampleBuffers, sourceRate, params, sampleRate, firstBar: rangeFirst, bars: rangeBars, samplesPerBar } = data;
    const float = data.floatAll === true;   // ample 3: the sum is not clipped to -1..1
    // a note over a bar line is cut into tied pieces as the engine's midi block gives it, so ties restrike strikes each piece (#1830)
    const notes = splitAtBars(data.notes, data.beatsPerBar ?? 4), samples = sampleBuffers.map((buffer) => new Float32Array(buffer));
    // a range starts at the earliest note still sounding in it (pre-roll.mjs, #1813): a one-shot plays its sample, slowed down at most 36 semitones
    const tailFrames = Math.ceil((samples[0]?.length ?? 0) * 8 * sampleRate / sourceRate);
    const from = params.enabled === 'off' ? rangeFirst : preRollBar(notes, { firstBar: rangeFirst, samplesPerBar, tailFrames });
    // the working set (samplerWorkingSetBytes) of the render from `from` and the cut range, checked before the render (#2018 review)
    const budget = { bytes: (frames) => frames * samples.length * 8 + (samples[0]?.length ?? 0) * samples.length * 12, limit: 128 * 1024 * 1024, name: 'Sampler preview' };
    const result = cutRange(from, { firstBar: rangeFirst, bars: rangeBars, samplesPerBar, budget }, renderBars);
    self.postMessage({ channels: result.map((channel) => channel.buffer) }, result.map((channel) => channel.buffer));
    function renderBars(firstBar, bars) {
    const outputFrames = bars * samplesPerBar, out = samples.map(() => new Float32Array(outputFrames));
    if (params.enabled === 'off') return out;
    const root = Math.max(0, Math.min(127, Number(params.root) || 60)), hold = params.mode === 'hold';
    const M = mathOf(params), gain = M.pow(10, Math.max(-36, Math.min(48, Number.parseFloat(params.gain) || 0)) / 20);   // the block's maths (#2515)
    const release = Math.max(1, Number.parseFloat(params.release) || 30) * sampleRate / 1000;
    // the notes that are struck: a piece marked tie continues the piece before it (the same pitch, ending where this one starts), so it is not struck again and
    // a held sample goes on for the length of all the pieces (the rule of OneShotSampler.HitsOf in the engine)
    const struck = [];
    for (const note of notes) {
      if (note.bar < firstBar || note.bar >= firstBar + bars) continue;
      const start = Math.floor((note.bar - firstBar + note.beat / 4) * samplesPerBar), noteLength = Math.max(1, Math.floor(note.beats * samplesPerBar / 4));
      const before = note.tie === true && !tiesRestrike(params) ? struck.findLastIndex((s) => s.pitch === note.pitch && tieContinues(s.end, start)) : -1;
      if (before >= 0) { struck[before].end = start + noteLength; struck[before].noteLength = struck[before].end - struck[before].start; continue; }
      struck.push({ start, pitch: note.pitch, velocity: note.velocity, end: start + noteLength, noteLength });
    }
    for (const note of struck) {
      const start = note.start, semitones = Math.max(-36, Math.min(36, note.pitch - root));
      const step = M.exp2(semitones / 12) * sourceRate / sampleRate, noteLength = note.noteLength;
      const length = hold ? Math.min(Math.ceil(samples[0].length / step), noteLength) : Math.ceil(samples[0].length / step), velocity = note.velocity / 127;
      for (let i = 0; i < length && start + i < outputFrames; i++) {
        const sourceAt = i * step, at = start + i, fade = hold && i > length - release ? Math.max(0, (length - i) / release) : 1;
        for (let channel = 0; channel < samples.length; channel++) {
          const source = samples[channel], low = Math.floor(sourceAt), high = Math.min(source.length - 1, low + 1), fraction = sourceAt - low;
          const sum = out[channel][at] + ((source[low] || 0) * (1 - fraction) + (source[high] || 0) * fraction) * gain * velocity * fade;
          out[channel][at] = float ? sum : Math.max(-1, Math.min(1, sum));
        }
      }
    }
    return out;
    }
  } catch (error) { self.postMessage({ error: error.message || 'Local sampler rendering failed.' }); }
};
