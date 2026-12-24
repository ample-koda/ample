import { test } from 'node:test';
import assert from 'node:assert/strict';
import { analysisRows, hertz, jobText, nearestPoint, noteName, spectrumPlot } from '../analysis-view.mjs';

test('the table starts with key, tempo and loudness, whatever order the analysers ran in', () => {
  const rows = analysisRows([
    { kind: 'spectrum', result: { centroidHz: 2400 } },
    { kind: 'loudness', result: { integratedLufs: -14.04, momentaryMaxLufs: -9, loudnessRange: 5, truePeakDb: -0.3, seconds: 125.4 } },
    { kind: 'tempo', result: { bpm: 120, confidence: 0.914 } },
    { kind: 'key', result: { key: 'A minor', confidence: 0.8 } },
  ]);
  assert.deepEqual(rows.slice(0, 3), [
    { name: 'Key', value: 'A minor', note: '80% sure' },
    { name: 'Tempo', value: '120.0 BPM', note: '91% sure' },
    { name: 'Loudness', value: '-14.0 LUFS', note: 'the whole song' },
  ]);
  assert.match(rows.find((r) => r.name === 'True peak').note, /clip/);
  assert.equal(rows.find((r) => r.name === 'Length').value, '2:05');
  assert.equal(rows.at(-1).value, '2.4 kHz');
});

test('a value the analyser did not find is said, not shown as a number', () => {
  const rows = analysisRows([
    { kind: 'key', result: { key: null, confidence: 0 } }, { kind: 'tempo', result: { bpm: 180, confidence: 0 } },
    { kind: 'loudness', result: { integratedLufs: null, momentaryMaxLufs: -200.7, loudnessRange: null, truePeakDb: -200, seconds: 1 } },
    { kind: 'pitch', result: { frames: [], voicedFrames: 0, hopSeconds: 0.01 } }, { kind: 'other', result: {} },
  ]);
  assert.deepEqual(rows.slice(0, 6).map((r) => r.value), Array(6).fill('not found'));
  assert.equal(rows.at(-1).value, 'none');
});

test('a pitch contour of a long take gives its range', () => {
  const frames = Array.from({ length: 300000 }, (_, i) => ({ midi: 57 + (i % 13) }));
  const [row] = analysisRows([{ kind: 'pitch', result: { frames, voicedFrames: 300000, hopSeconds: 0.001 } }]);
  assert.deepEqual(row, { name: 'Pitched part', value: '5:00', note: 'A3 to A4' });
  assert.equal(noteName(60), 'C4');
});

test('the spectrum runs over a logarithmic axis inside its frame', () => {
  const plot = spectrumPlot([{ hz: 20, db: -200 }, { hz: 200, db: -20 }, { hz: 2000, db: 0 }, { hz: 20000, db: -72 }], 680, 220);
  const [a, b, c, d] = plot.points.map((p) => p.x);
  assert.ok(Math.abs((b - a) - (c - b)) < 1e-6 && Math.abs((c - b) - (d - c)) < 1e-6, 'a factor of ten is the same distance everywhere');
  assert.equal(a, 40);
  assert.equal(d, 670);
  assert.equal(plot.points[2].y, 8);
  assert.equal(plot.points[0].y, plot.bottom, 'a level under the floor stays in the frame');
  assert.equal(nearestPoint(plot.points, b + 3).hz, 200);
  assert.ok(!plot.line.includes('NaN') && plot.area.endsWith('Z'));
});

test('silence has no spectrum to draw', () => {
  assert.equal(spectrumPlot([], 680, 220), null);
  assert.equal(spectrumPlot(undefined, 680, 220), null);
});

test('a job says what it does and how it ended', () => {
  assert.equal(jobText({ state: 'running', kind: 'key' }), 'Key...');
  assert.equal(jobText({ state: 'cancelled', results: [{}] }), 'Stopped. What was finished is shown.');
  assert.equal(jobText({ state: 'failed', error: 'Too long.' }), 'Too long.');
  assert.equal(hertz(850), '850 Hz');
  assert.equal(hertz(12000), '12 kHz');
});
