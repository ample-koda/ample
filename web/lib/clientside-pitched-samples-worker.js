import { preRollBar, cutRange } from './pre-roll.mjs';
import { splitAtBars } from './note-frames.mjs';
import { messageMath } from './sample-math.mjs';

const clipTo = (float) => (float ? (value) => value : (value) => Math.max(-1, Math.min(1, value)));   // ample 3: no clip

self.onmessage = ({ data }) => {
  try {
    // a note held over a bar line comes as the engine's midi block gives it: a piece per bar, each played as a note of its own (the engine reads no tie here); joined notes (ties join) already hold over the bar line and are not cut again
    const clip = clipTo(data.floatAll === true), M = messageMath(data.exact);   // the block's maths (#2515): the gain and the steps of the notes
    const { samples: raw, mode, gainDb, sampleRate, firstBar: rangeFirst, bars: rangeBars, samplesPerBar } = data, notes = data.joined ? data.notes : splitAtBars(data.notes, data.beatsPerBar ?? 4);
    const samples = raw.map((sample) => ({ pitch: sample.pitch, rate: sample.sourceRate / sampleRate, data: new Float32Array(sample.data) })).sort((a, b) => a.pitch - b.pitch);
    // a range starts early enough for the notes before it that still sound in it (pre-roll.mjs, #1813): a bass bar rings a bar, a note its length and a quarter second
    const from = preRollBar(notes, { firstBar: rangeFirst, samplesPerBar, tailFrames: (mode === 'bass' ? samplesPerBar : 0) + Math.ceil(sampleRate / 4) });
    // the working set (pitchedSampleWorkingSetBytes) of the render from `from` and the cut range, checked before the render (#2018 review)
    const sourceFrames = samples.reduce((sum, sample) => sum + sample.data.length, 0);
    const budget = { bytes: (frames) => frames * 8 + sourceFrames * 8, limit: 128 * 1024 * 1024, name: 'Pitched sample preview' };
    const output = cutRange(from, { firstBar: rangeFirst, bars: rangeBars, samplesPerBar, budget }, (first, count) => [renderBars(first, count)])[0];
    self.postMessage({ channel: output.buffer }, [output.buffer]);
    function renderBars(firstBar, bars) {
    const output = new Float32Array(bars * samplesPerBar), gain = M.exp10(Math.max(-24, Math.min(48, Number(gainDb) || 0)) / 20);
    const nearest = (pitch) => samples.reduce((best, sample) => Math.abs(sample.pitch - pitch) < Math.abs(best.pitch - pitch) ? sample : best);
    const play = (pitch, velocity, start, length, scale) => {
      const sample = nearest(pitch), step = sample.rate * M.exp2((pitch - sample.pitch) / 12), count = Math.min(Math.ceil(sample.data.length / step), length, output.length - Math.max(0, start));
      const amp = scale * gain * Math.max(0, Math.min(127, velocity)) / 96, fade = Math.min(Math.floor(sampleRate * 0.12), count);
      for (let i = 0; i < count; i++) {
        const pos = i * step, low = Math.floor(pos), high = Math.min(sample.data.length - 1, low + 1), mix = pos - low;
        const tail = fade > 0 && i > count - fade ? (count - i) / fade : 1, at = start + i;
        if (at >= 0) output[at] = clip(output[at] + ((sample.data[low] || 0) * (1 - mix) + (sample.data[high] || 0) * mix) * amp * tail);
      }
    };
    const inRange = notes.filter((note) => note.bar >= firstBar && note.bar < firstBar + bars);
    if (mode === 'bass') {
      const byBar = new Map();
      for (const note of inRange) if (!byBar.has(note.bar) || note.pitch < byBar.get(note.bar).pitch) byBar.set(note.bar, note);
      const beat = Math.floor(samplesPerBar / 4);
      for (const [bar, note] of byBar) for (let i = 0; i < 4; i++) play(note.pitch - 12, note.velocity, (bar - firstBar) * samplesPerBar + i * beat, beat + sampleRate / 8, 20000 / 32768);
    } else {
      for (const note of inRange) {
        const start = Math.floor((note.bar - firstBar + note.beat / 4) * samplesPerBar), length = Math.max(1, Math.floor(note.beats * samplesPerBar / 4)) + sampleRate / 4;
        play(note.pitch, note.velocity, start, length, 11000 / 32768);
      }
    }
    return output;
    }
  } catch (error) { self.postMessage({ error: error.message || 'Local sample preview failed.' }); }
};
