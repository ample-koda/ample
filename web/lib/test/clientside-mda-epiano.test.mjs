// The mda-epiano block in the browser preview (clientside-mda-epiano.mjs): a range is the same bars of the render from bar 1, a whole song is the song
// reference of the vectors (mda-epiano-song.mjs) sample for sample, an off block is silent, and the cost grows with the notes. @ample:mda-epiano
import test from 'node:test';
import assert from 'node:assert/strict';
import { renderEPianoRange, ePianoCost } from '../clientside-mda-epiano.mjs';
import { loadNodeWaves } from '../mda-epiano-core.mjs';
import { renderSongEPiano } from '../mda-epiano-song.mjs';
import { sameChannels } from './sample-compare.mjs';

const rate = 44100, samplesPerBar = 88200;
// a chord that rings over the bar line into bar 2, and a note in bar 3
const notes = [
  { bar: 1, beat: 2, beats: 2, pitch: 60, velocity: 100 }, { bar: 1, beat: 2, beats: 2, pitch: 64, velocity: 90 },
  { bar: 2, beat: 0.5, beats: 1, pitch: 72, velocity: 70 }, { bar: 3, beat: 1, beats: 1.5, pitch: 55, velocity: 110 },
];
const job = (params, firstBar, bars) => ({ params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar: 4, songBars: 3 });

test('a range is the same bars of the render from bar 1 (the tail of a chord from bar 1 rings into bar 2)', async () => {
  await loadNodeWaves();
  const params = { preset: 'tremolo', gain: '-3 dB' };
  const whole = renderEPianoRange(job(params, 1, 3)), two = renderEPianoRange(job(params, 2, 1));
  sameChannels(two.channels, whole.channels.map((ch) => ch.subarray(samplesPerBar, 2 * samplesPerBar)), 'bar 2');
  assert.ok(Math.max(...two.channels[0].subarray(0, 1000).map(Math.abs)) > 0.01);   // the ringing chord is there at the start of the range
  const off = renderEPianoRange(job({ enabled: 'off' }, 1, 1));
  assert.ok(off.channels[0].every((v) => v === 0));
});

test('a whole song is the reference of the vectors sample for sample', async () => {
  const song = 'composition "vec" { ample 1  tempo 120  master-seed 17 }\n\nmidi-clip m at 1 for 1 {\n  melody C4:1 E4:1 G4:1 C5:1\n  bars 1\n}\n\n'
    + 'mda-epiano fx {\n  from m.notes -> notes\n  preset bright\n  decay 30 %\n}\n\nmaster master {\n  from fx.audio -> audio\n}\n';
  const ref = await renderSongEPiano(song);
  const melody = [60, 64, 67, 72].map((pitch, i) => ({ bar: 1, beat: i, beats: 1, pitch, velocity: 96 }));
  const range = renderEPianoRange({ params: { preset: 'bright', decay: '30 %' }, notes: melody, rate, firstBar: 1, bars: 1, samplesPerBar, beatsPerBar: 4, songBars: 1 });
  sameChannels(range.channels, ref.channels, 'the song');
  assert.ok(Math.max(...ref.channels[0].map(Math.abs)) > 0.05);
});

test('the cost grows with the notes and is nothing for an off block', () => {
  const one = ePianoCost({ ...job({}, 1, 1), notes: notes.slice(0, 1) }), all = ePianoCost(job({}, 1, 1));
  assert.ok(all > one && one > 0);
  assert.equal(ePianoCost(job({ enabled: 'off' }, 1, 1)), 0);
});
