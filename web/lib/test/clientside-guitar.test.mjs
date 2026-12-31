import test from 'node:test';
import assert from 'node:assert/strict';
import { guitarSampleNotes, guitarVoice } from '../clientside-guitar.mjs';
import { sameSamples } from './sample-compare.mjs';

const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-guitar-worker.js');

test('guitar sample set accepts unique note names and rejects layers', () => {
  assert.deepEqual([...guitarSampleNotes([{ name: 'e2.wav' }, { name: 'a2.wav' }]).keys()], [40, 45]);
  assert.equal(guitarSampleNotes([{ name: 'e2.wav' }, { name: 'e2_v2.wav' }]), null);
  assert.equal(guitarSampleNotes([{ name: 'e2.wav' }, { name: 'E2.wav' }]), null);
});

test('guitar voicings match the supported open, triad and power shapes', () => {
  assert.deepEqual(guitarVoice([60, 64, 67], 'power'), [48, 55, 60]);
  assert.deepEqual(guitarVoice([60, 64, 67], 'triad'), [48, 52, 55]);
  assert.deepEqual(guitarVoice([60, 64, 67], 'open'), [48, 55, 60, 64, 67]);
});

test('guitar worker renders bounded sample audio for a plain downstroke', () => {
  const sample = new Float32Array(8000).fill(0.1), samples = [40, 47, 52, 56, 59].map((pitch) => ({ pitch, sourceRate: 8000, samples: sample.buffer.slice(0) }));
  self.onmessage({ data: { samples, notes: [{ bar: 1, beat: 0, pitch: 60 }], params: { voicing: 'open', stagger: 0, gain: 0 }, sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000, strums: ['D'], activeBars: [1] } });
  const audio = new Float32Array(self.message.channels[0]);
  assert.equal(audio.length, 8000);
  assert.ok(Math.max(...audio.slice(0, 100)) > 0);
});

test('the guitar core is the worker, and a power chord rings and fades as worked out by hand', async () => {
  const { renderGuitarFrames } = await import('../guitar-core.mjs');
  const { guitarJob } = await import('../clientside-guitar.mjs');
  // one recorded note (pitch 48, a steady 0.5 at 8 kHz); a power chord on C plays 48, 55 and 60 from it, all at once (stagger 0)
  const job = guitarJob({ voicing: 'power', stagger: '0', strum: 'D', steps: '1', gain: '0 dB' });
  assert.deepEqual(job.strums, ['D']);
  assert.equal(job.stepsPerBar, 1);
  const data = () => ({ samples: [{ pitch: 48, sourceRate: 8000, samples: new Float32Array(8000).fill(0.5).buffer }], notes: [{ bar: 1, beat: 0, beats: 4, pitch: 60 }],
    params: job.params, sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000, strums: job.strums, activeBars: [1], songBars: 1, stepsPerBar: 1, beatsPerBar: 4 });
  const core = renderGuitarFrames(data());
  self.onmessage({ data: data() });
  const worker = new Float32Array(self.message.channels[0]);
  assert.equal(core.length, worker.length);
  assert.ok(core.every((v, i) => v === worker[i]));
  // a downstroke has velocity 32768, so each string is 0.5 * 0.44 = 0.22 high; at frame 100 all three ring: 0.66
  assert.ok(Math.abs(core[100] - 0.66) < 1e-6, String(core[100]));
  // pitch 60 reads the note twice as fast: 4000 frames, the last 960 (0.12 s) fade; at frame 3500 it is at (4000 - 3500) / 960 of its height,
  // pitch 55 (5340 frames, its fade from 4380) and pitch 48 (8000 frames) are at full height
  assert.ok(Math.abs(core[3500] - (0.44 + 0.22 * 500 / 960)) < 1e-6, String(core[3500]));
});

test('the guitar reads a gain the way the song writes it', async () => {
  const { guitarJob } = await import('../clientside-guitar.mjs');
  assert.equal(guitarJob({ gain: '-6 dB' }).params.gain, -6);
  assert.equal(guitarJob({ gain: '3' }).params.gain, 3);
});

test('a guitar without steps strums four steps per beat', async () => {
  const { guitarJob } = await import('../clientside-guitar.mjs');
  assert.equal(guitarJob({}).stepsPerBar, 16);
  assert.equal(guitarJob({ steps: '8' }).stepsPerBar, 8);
  assert.equal(guitarJob({ steps: '200' }).stepsPerBar, 64);
});

test('the last stroke rings to the end of the take as the build lets it (no fade at the song end)', async () => {
  const { renderGuitarFrames } = await import('../guitar-core.mjs');
  const { guitarJob } = await import('../clientside-guitar.mjs');
  const job = guitarJob({ voicing: 'power', stagger: '0', strum: 'D', steps: '1' });
  // a 2 s recording: the stroke's length is the song (8000) and an eighth of a second (1000), so 48 and 55 play 9000 frames and fade from 8040;
  // 60 reads its recording twice as fast, 8000 frames, and fades from 7040: at frame 7900 it is at 100 / 960 of its height
  const core = renderGuitarFrames({ samples: [{ pitch: 48, sourceRate: 8000, samples: new Float32Array(16000).fill(0.5).buffer }], notes: [{ bar: 1, beat: 0, beats: 4, pitch: 60 }],
    params: job.params, sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000, strums: job.strums, activeBars: [1], songBars: 1, stepsPerBar: 1, beatsPerBar: 4 });
  assert.ok(Math.abs(core[7900] - (0.44 + 0.22 * 100 / 960)) < 1e-6, String(core[7900]));
});

test('a gain curve on the guitar is followed as the build does: a flat curve is its value, a moving one scales the take', async () => {
  const { guitarJob } = await import('../clientside-guitar.mjs');
  const timing = { samplesPerBar: 8000, rate: 8000, firstBar: 1, length: 8000 };
  assert.equal(Number(guitarJob({ gain: 'auto(1:-6, 2:-6)' }, timing).params.gain), -6);
  const moving = guitarJob({ gain: 'auto(1:-24, 2:0)' }, timing);
  assert.equal(moving.params.gain, 0);   // the strokes at the template's default, the curve after
  const [out] = moving.apply([new Float32Array(8000).fill(0.5)]);
  // at the first frame the curve is -24 dB: 16384 * 10^(-24/20) = 1034.0, a whole 16-bit sample
  assert.equal(out[0], Math.round(16384 * 10 ** (-24 / 20)) / 32768);
  assert.ok(out[7999] > out[4000] && out[4000] > out[0]);
});

test('the last strum before a gap between the clips stops at the bar line; a rest in the pattern and a song of ample 3 let it ring', async () => {
  const { renderGuitarFrames } = await import('../guitar-core.mjs');
  const { silencesGaps } = await import('../played-notes.mjs');
  const bar = 8000, fade = bar / 8;
  const render = (activeBars, stopsAtGaps, more = {}) => renderGuitarFrames({ samples: [{ pitch: 40, sourceRate: 8000, samples: new Float32Array(80000).fill(0.1).buffer }],
    notes: [1, 2, 3].map((at) => ({ bar: at, beat: 0, beats: 4, pitch: 52 })), params: { voicing: 'power', stagger: 0, gain: 0 }, sampleRate: 8000, firstBar: 1, bars: 3, samplesPerBar: bar,
    strums: ['D...............'], activeBars, songBars: 3, stepsPerBar: 16, beatsPerBar: 4, stopsAtGaps, ...more });
  const now = render([1, 3], true), old = render([1, 3], false);
  sameSamples(now.slice(0, bar), old.slice(0, bar));
  assert.ok(now[bar + fade / 2] > 0 && now[bar + fade / 2] < old[bar + fade / 2], 'it fades');
  assert.ok(now.slice(bar + fade, 2 * bar).every((v) => v === 0), 'silent in the gap');
  assert.ok(old[2 * bar - 1] > 0.05 && now[2 * bar] > 0.05);
  sameSamples(render([1, 3], true, { firstBar: 2, bars: 1 }), now.slice(bar, 2 * bar));   // a range that starts in the gap
  sameSamples(render([1, 2, 3], true, { strums: ['D...', '....'] }), render([1, 2, 3], false, { strums: ['D...', '....'] }));
  // the gap is in the clip that gives the chords: the guitar has every bar, and only the bars tell it from an empty bar
  const chords = { notes: [1, 3].map((at) => ({ bar: at, beat: 0, beats: 4, pitch: 52 })) };
  sameSamples(render([1, 2, 3], false, { ...chords, silent: [2] }), now);
  sameSamples(render([1, 2, 3], true, chords), old);
  // the take ends with the last clip, however long the song is
  const short = render([1, 2], true, { endBar: 2 }), long = render([1, 2], true);
  sameSamples(short.slice(0, 2 * bar), long.slice(0, 2 * bar));
  assert.ok(short.slice(2 * bar).every((v) => v === 0) && long[2 * bar] > 0.05);
  const parts = [{ at: 1, length: 1 }, { at: 3, length: 1 }], node = { tpl: 'guitar', parts, params: {} };
  assert.deepEqual([silencesGaps(node, 4), silencesGaps(node, 3), silencesGaps({ ...node, params: { 'gap-notes': 'ample-legacy-v0.3.2' } }, 4)], [true, false, false]);
});
