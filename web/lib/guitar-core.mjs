// The browser guitar of a guitar block: the strokes of the strum pattern over the chords of the notes, played from note-named samples. Shared by the
// preview worker and the conformance render (dsp-song-render.mjs). Node-safe.
import { guitarVoice } from './clientside-guitar.mjs';
import { cutRange } from './pre-roll.mjs';
import { splitAtBars } from './note-frames.mjs';
import { mathOf } from './sample-math.mjs';

const STROKES = { D: [true, 32768], d: [true, 20000], U: [false, 26000], u: [false, 16000] };
const clip = (value) => Math.max(-1, Math.min(1, value));

/**
 * One channel of frames for the message the worker gets: { samples, notes, params, sampleRate, firstBar, bars, samplesPerBar, strums, activeBars, songBars, stepsPerBar,
 * beatsPerBar, stopsAtGaps, silent, endBar }. */
export function renderGuitarFrames(data) {
  // the worker has its own module state: the steps of a bar come in the message
  // a note held over a bar line comes as the engine's midi block gives it: a piece per bar, each played as a note of its own (the engine reads no tie here)
  const { samples: rawSamples, params, sampleRate, samplesPerBar, strums, stepsPerBar = 16 } = data, notes = splitAtBars(data.notes, data.beatsPerBar ?? 4);
  // the active bars are a set in bar order, as the engine's RenderRequest.ActiveBars (parts may overlap or come in any order)
  const { firstBar: rangeFirst, bars: rangeBars } = data, allBars = [...new Set(data.activeBars)].sort((a, b) => a - b);
  const samples = rawSamples.map((sample) => ({ pitch: sample.pitch, rate: sample.sourceRate / sampleRate, data: new Float32Array(sample.samples) })).sort((a, b) => a.pitch - b.pitch);
  const chordFor = (bar) => {
    const pitches = notes.filter((note) => note.bar === bar && !note.slide).map((note) => note.pitch);
    return guitarVoice(pitches, params.voicing || 'open') || [];
  };
  // the stagger in whole frames, as the engine counts it (Fine.Samples: hundredths of a millisecond times the rate, truncated); a fractional frame index wrote nothing
  const stepLength = Math.floor(samplesPerBar / stepsPerBar), stagger = Math.floor(Math.round(Math.max(0, Math.min(80, Number(params.stagger) || 0) * 100)) * sampleRate / 100000);
  // the block's maths (#2515): under exact the engine's pow and exp2, the same on every browser (the build's guitar is fixed point)
  const M = mathOf(params), gain = M.pow(10, Math.max(-24, Math.min(48, Number(params.gain) || 0)) / 20);
  const nearest = (pitch) => samples.reduce((best, sample) => Math.abs(sample.pitch - pitch) < Math.abs(best.pitch - pitch) ? sample : best);
  // the strokes of the bars, at their frame from bar 1
  const strokesOf = (bars) => {
    const events = [];
    for (const bar of bars) {
      const chord = chordFor(bar);
      if (!chord.length) continue;
      const pattern = strums[(bar - 1) % strums.length];
      for (let index = 0; index < 16; index++) {
        const stroke = pattern[index % pattern.length], at = (bar - 1) * samplesPerBar + index * stepLength;
        if (stroke === 'x') events.push({ bar, at, chord: [], mute: true });
        else if (STROKES[stroke]) events.push({ bar, at, chord, down: STROKES[stroke][0], velocity: STROKES[stroke][1] });
      }
    }
    return events;
  };
  // the strokes of the song (the take is the whole song: a stroke rings until the next one, also past the end of a range; the last one rings until the song's end
  // and an eighth of a second more, so the take cuts it there, as SampledInstruments.Guitar does)
  // endBar: the last bar of the last clip of the guitar; its take ends there, however long the song is
  const songFrames = (data.endBar || Math.max(data.songBars || 0, rangeFirst + rangeBars - 1, ...allBars)) * samplesPerBar, all = strokesOf(allBars);
  // stopsAtGaps (GapNotes, ample 4): before a gap between the clips a stroke rings until the bar line of its clip, not until the next stroke behind the gap
  // silent (NoteGaps.SilentBars): the bars in a gap of the clip that gives the chords; the stroke stops there too
  const lastBar = allBars.at(-1), placed = new Set(allBars), silent = new Set(data.silent || []);
  const untilOf = (index) => {
    const next = all[index + 1]?.at ?? songFrames;
    if (!data.stopsAtGaps && !silent.size) return next;
    for (let bar = all[index].bar + 1; bar <= lastBar && (bar - 1) * samplesPerBar < next; bar++) {
      if (silent.has(bar) || (data.stopsAtGaps && !placed.has(bar))) return (bar - 1) * samplesPerBar;
    }
    return next;
  };
  // the length of a string of a stroke: until the next stroke and an eighth of a second more (whole frames, as the build counts); it plays at most its sample
  const noteFrames = (start, until) => Math.max(1, until - start + Math.floor(sampleRate / 8));
  const playedFrames = (pitch, start, until) => {
    const sample = nearest(pitch), step = sample.rate * M.exp2((pitch - sample.pitch) / 12);
    return Math.min(Math.ceil(sample.data.length / step), noteFrames(start, until));
  };
  // a range starts at the bar of the earliest stroke whose strings still sound at its start (pre-roll.mjs, #1813); a strummed bar is not a played stroke (an empty
  // pattern bar lets the stroke before it ring on), so the strokes themselves are followed (#2018 review)
  const rangeStart = (rangeFirst - 1) * samplesPerBar;
  let from = rangeFirst;
  all.forEach((event, index) => {
    if (event.mute || event.bar >= from) return;
    const until = untilOf(index);
    const order = event.down ? event.chord : [...event.chord].reverse();
    if (order.some((pitch, voice) => { const start = event.at + voice * stagger; return start + playedFrames(pitch, start, until) > rangeStart; })) from = event.bar;
  });
  // the working set (guitarWorkingSetBytes) of the render from `from` and the cut range, checked before the render (#2018 review)
  const sampleFrames = samples.reduce((sum, sample) => sum + sample.data.length, 0);
  const budget = { bytes: (frames) => frames * 8 + sampleFrames * 8, limit: 128 * 1024 * 1024, name: 'The local guitar preview' };
  const output = cutRange(from, { firstBar: rangeFirst, bars: rangeBars, samplesPerBar, budget }, (first, count) => [renderBars(first, count)])[0];
  return output;
  function renderBars(firstBar, bars) {
  const output = new Float32Array(bars * samplesPerBar), shift = (firstBar - 1) * samplesPerBar, end = Math.min(shift + output.length, data.endBar ? songFrames : Infinity);
  // a string is played over its whole length on the song's frames (its fade where the take fades it) and only the part inside this render is written
  const renderNote = (pitch, velocity, start, until) => {
    const sample = nearest(pitch), step = sample.rate * M.exp2((pitch - sample.pitch) / 12), amplitude = 0.44 * gain * velocity / 32768;
    const count = playedFrames(pitch, start, until), fade = Math.min(Math.floor(sampleRate * 12 / 100), noteFrames(start, until));   // MixHit: the fade of the note length
    for (let index = Math.max(0, shift - start); index < count && start + index < end; index++) {
      const sourceAt = index * step, low = Math.floor(sourceAt), high = Math.min(sample.data.length - 1, low + 1), fraction = sourceAt - low;
      const tail = fade > 0 && index > count - fade ? (count - index) / fade : 1, at = start + index - shift;
      output[at] = clip(output[at] + ((sample.data[low] || 0) * (1 - fraction) + (sample.data[high] || 0) * fraction) * amplitude * tail);
    }
  };
  for (let index = 0; index < all.length; index++) {
    const event = all[index];
    if (event.mute || event.bar < firstBar || event.at >= end) continue;
    const until = untilOf(index), order = event.down ? event.chord : [...event.chord].reverse();
    order.forEach((pitch, voice) => renderNote(pitch, event.velocity, event.at + voice * stagger, until));
  }
  return output;
  }
}
