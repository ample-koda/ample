// #1813: a range render of every browser instrument twin is the same bars of its render from bar 1 (the build makes an instrument's take from bar 1 and cuts the
// range from it). Each case has a note before the range that still sounds in it.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { preRollBar } from '../pre-roll.mjs';
import { renderSynthNotes } from '../synth-core.mjs';
import { renderLlamaRange } from '../clientside-delay-llama.mjs';
import { renderSampler2Channels } from '../clientside-sampler-two.mjs';
import { sequencePlanFirst, sequencePreviewPlan, renderSequenceChannels } from '../clientside-sequencer.mjs';

const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-pitched-samples-worker.js');
const pitchedWorker = self.onmessage;
await import('../clientside-guitar-worker.js');
const guitarWorker = self.onmessage;
await import('../clientside-bass-worker.js');
const bassWorker = self.onmessage;

const rate = 8000, samplesPerBar = 16000;
/** The largest difference between a range render and the same bars of the render from bar 1 (each a list of channels). */
const worst = (whole, range, firstBar) => {
  let most = 0;
  whole.forEach((channel, c) => {
    assert.equal(range[c].length, channel.length - (firstBar - 1) * samplesPerBar, 'the range has its own length');
    for (let i = 0; i < range[c].length; i++) most = Math.max(most, Math.abs(range[c][i] - channel[i + (firstBar - 1) * samplesPerBar]));
  });
  return most;
};
const loud = (channel) => channel.subarray(0, 800).some((v) => Math.abs(v) > 1e-4);
const sample = Float32Array.from({ length: 12000 }, (_, i) => Math.sin(i * 0.05) * 0.5 * (1 - i / 12000));

test('the pre-roll goes back to a note that still sounds at the range start, and on to the notes that sound with it', () => {
  const notes = [{ bar: 1, beat: 0, beats: 1, pitch: 60 }, { bar: 2, beat: 3, beats: 2, pitch: 62 }, { bar: 1, beat: 3, beats: 2, pitch: 64 }];
  assert.equal(preRollBar(notes, { firstBar: 3, samplesPerBar, tailFrames: 0 }), 2);
  assert.equal(preRollBar(notes, { firstBar: 3, samplesPerBar, tailFrames: 8001 }), 1);
  assert.equal(preRollBar([{ bar: 1, beat: 0, beats: 1, pitch: 60 }], { firstBar: 3, samplesPerBar, tailFrames: 100 }), 3);
});

test('plain synth: a release over the range start', () => {
  const params = { wave: 'saw', attack: '5', decay: '100', sustain: '60', release: '600', cutoff: '3000', gain: '0' };
  const notes = [{ bar: 1, beat: 3, beats: 0.75, pitch: 57, velocity: 100, pan: 0 }, { bar: 2, beat: 1, beats: 1, pitch: 64, velocity: 90, pan: 20 }];
  const whole = renderSynthNotes(notes, params, rate, 1, 3, samplesPerBar), range = renderSynthNotes(notes, params, rate, 2, 2, samplesPerBar);
  assert.ok(loud(range[0]), 'the release is heard');
  assert.equal(worst(whole, range, 2), 0);
});

test('sequencer lanes: a note held over the range start (the plan starts before the range)', async () => {
  const text = 'sequencer 1\nchannel lead notes wave=square\npattern a bars=2\n  lead 1:2:6:69:96\nplaylist\n  clip a track=1 at=1 for=4\n';
  const render = async (firstBar, bars) => {
    const planFirst = sequencePlanFirst(text, firstBar, samplesPerBar, rate, 4), plan = sequencePreviewPlan(text, 'lane1=lead', planFirst, bars + firstBar - planFirst, 4);
    const out = await renderSequenceChannels(plan, { gain: '0' }, rate, firstBar, bars, samplesPerBar, new AbortController().signal);
    return out.mix.channels;
  };
  const whole = await render(1, 3), range = await render(2, 2);
  assert.ok(loud(range[0]));
  assert.equal(worst(whole, range, 2), 0);
});

test('pitched sample set: a note and a bass bar over the range start', () => {
  for (const mode of ['piano', 'bass']) {
    const render = (firstBar, bars) => {
      pitchedWorker({ data: { exact: true, samples: [{ pitch: 60, sourceRate: rate, data: sample.slice().buffer }], notes: [{ bar: 1, beat: 3, beats: 1, pitch: 60, velocity: 96 }],
        mode, gainDb: 0, sampleRate: rate, firstBar, bars, samplesPerBar } });
      return [new Float32Array(self.message.channel)];
    };
    const whole = render(1, 3), range = render(2, 2);
    assert.ok(loud(range[0]), mode);
    assert.equal(worst(whole, range, 2), 0, mode);
  }
});

test('guitar: the last strum before the range rings into it', () => {
  const samples = [40, 47, 52, 55, 59, 64].map((pitch) => ({ pitch, sourceRate: rate, samples: sample.slice().buffer }));
  const render = (firstBar, bars) => {
    guitarWorker({ data: { samples, notes: [{ bar: 1, beat: 0, pitch: 60 }, { bar: 1, beat: 0, pitch: 64 }, { bar: 1, beat: 0, pitch: 67 }], params: { voicing: 'open', stagger: 10, gain: 0 },
      sampleRate: rate, firstBar, bars, samplesPerBar, strums: ['D.......D...D.uD'], activeBars: [1, 2, 3], stepsPerBar: 16 } });
    return [new Float32Array(self.message.channels[0])];
  };
  const whole = render(1, 3), range = render(2, 2);
  assert.ok(loud(range[0]));
  assert.equal(worst(whole, range, 2), 0);
});

test('bass: the tone of a range keeps the phase of the song', () => {
  const render = (firstBar, bars) => {
    bassWorker({ data: { notes: [1, 2, 3].map((bar) => ({ bar, beat: 0, beats: 4, pitch: 45, velocity: 100 })), sampleRate: rate, firstBar, bars, samplesPerBar } });
    return [new Float32Array(self.message.channel)];
  };
  assert.equal(worst(render(1, 3), render(2, 2), 2), 0);
});

test('delay llama: a sung line that goes on over the range start', () => {
  const notes = [{ bar: 1, beat: 2, beats: 2, pitch: 60, velocity: 100 }, { bar: 2, beat: 0, beats: 1.5, pitch: 64, velocity: 100 }, { bar: 3, beat: 0, beats: 1, pitch: 67, velocity: 90 }];
  const params = { release: '400 ms', echo: '30', vowel: 'auto(1:0, 3:100)' };
  const whole = renderLlamaRange(notes, params, rate, 1, 3, samplesPerBar, 1, Infinity, 3), range = renderLlamaRange(notes, params, rate, 2, 2, samplesPerBar, 1, Infinity, 3);
  assert.ok(loud(range.left));
  assert.equal(worst([whole.left, whole.right], [range.left, range.right], 2), 0);
});

test('sampler 2.0: a one-shot struck before the range plays on in it', () => {
  const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;
  const wav = (values) => {
    const bytes = new Uint8Array(44 + values.length * 2), view = new DataView(bytes.buffer), put = (at, t) => [...t].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
    put(0, 'RIFF'); view.setUint32(4, 36 + values.length * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
    view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, values.length * 2, true);
    values.forEach((v, i) => view.setInt16(44 + i * 2, Math.round(v * 20000), true));
    return bytes;
  };
  const lines = ['sampler fx {', '  file hit.wav', '  root 60', '  amp { attack 1 ms  release 200 ms }', '}'];
  const notes = [{ bar: 1, beat: 3, beats: 0.5, pitch: 60, velocity: 100 }, { bar: 2, beat: 2, beats: 1, pitch: 62, velocity: 90 }];
  const render = (firstBar, bars) => {
    const out = renderSampler2Channels({ lines, header: 0, block: 'fx', specs, notes, files: { 'hit.wav': wav([...sample]) }, rate, firstBar, bars, samplesPerBar, beatsPerBar: 4 });
    return [out.left, out.right];
  };
  const whole = render(1, 3), range = render(2, 2);
  assert.ok(loud(range[0]));
  assert.equal(worst(whole, range, 2), 0);
});
