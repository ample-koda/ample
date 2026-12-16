// The mda-dx10 block in the browser preview (clientside-mda-dx10.mjs): a range is the same bars of the render from bar 1, a whole song is the song
// reference of the vectors (mda-dx10-song.mjs) sample for sample, an off block is silent, and the cost grows with the notes. @ample:mda-dx10
import test from 'node:test';
import assert from 'node:assert/strict';
import { renderDX10Range, dx10Cost, DX10_COSTS } from '../clientside-mda-dx10.mjs';
import { renderSongDX10 } from '../mda-dx10-song.mjs';
import { knobsOf, DX10Engine } from '../mda-dx10-core.mjs';
import { sameChannels, sameSamples } from './sample-compare.mjs';

const rate = 44100, samplesPerBar = 88200;
// a chord that rings over the bar line into bar 2, and a note in bar 3
const notes = [
  { bar: 1, beat: 2, beats: 2, pitch: 60, velocity: 100 }, { bar: 1, beat: 2, beats: 2, pitch: 64, velocity: 90 },
  { bar: 2, beat: 0.5, beats: 1, pitch: 72, velocity: 70 }, { bar: 3, beat: 1, beats: 1.5, pitch: 55, velocity: 110 },
];
const job = (params, firstBar, bars) => ({ params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar: 4, songBars: 3 });

test('a range is the same bars of the render from bar 1 (the release of a chord from bar 1 rings into bar 2)', () => {
  const params = { preset: 'space-pad', release: '90 %', vibrato: '40 %', gain: '-3 dB' };
  const whole = renderDX10Range(job(params, 1, 3)), two = renderDX10Range(job(params, 2, 1));
  sameChannels(two.channels, whole.channels.map((ch) => ch.subarray(samplesPerBar, 2 * samplesPerBar)), 'bar 2');
  sameSamples(two.channels[0], two.channels[1], 'mono on both channels');
  assert.ok(Math.max(...two.channels[0].subarray(0, 1000).map(Math.abs)) > 0.005);   // the ringing chord is there at the start of the range
  const off = renderDX10Range(job({ enabled: 'off' }, 1, 1));
  assert.ok(off.channels[0].every((v) => v === 0));
});

test('a whole song is the reference of the vectors sample for sample', async () => {
  const song = 'composition "vec" { ample 1  tempo 120  master-seed 17 }\n\nmidi-clip m at 1 for 1 {\n  melody C4:1 E4:1 G4:1 C5:1\n  bars 1\n}\n\n'
    + 'mda-dx10 fx {\n  from m.notes -> notes\n  preset harp\n  decay 30 %\n}\n\nmaster master {\n  from fx.audio -> audio\n}\n';
  const ref = await renderSongDX10(song);
  const melody = [60, 64, 67, 72].map((pitch, i) => ({ bar: 1, beat: i, beats: 1, pitch, velocity: 96 }));
  const range = renderDX10Range({ params: { preset: 'harp', decay: '30 %' }, notes: melody, rate, firstBar: 1, bars: 1, samplesPerBar, beatsPerBar: 4, songBars: 1 });
  sameChannels(range.channels, ref.channels, 'the song');
  assert.ok(Math.max(...ref.channels[0].map(Math.abs)) > 0.02);
});

test('the cost grows with the notes, is nothing for an off block, and its numbers hold here', () => {
  const one = dx10Cost({ ...job({}, 1, 1), notes: notes.slice(0, 1) }), all = dx10Cost(job({}, 1, 1));
  assert.ok(all > one && one > 0);
  assert.equal(dx10Cost(job({ enabled: 'off' }, 1, 1)), 0);
  // eight held voices for 10 s of audio: the measured seconds per second stay under the estimate (block + 8 voices, without the margin)
  const k = knobsOf('chiff-organ', () => null);
  const held = Array.from({ length: 8 }, (_, i) => ({ start: 0, held: 441000, pitch: 48 + (3 * i), velocity: 100 }));
  const out = new Float32Array(441000);
  // the CPU time of the process, not the wall clock (#2756): a busy machine takes the core away but does not make the render cost more; the best of three
  // runs leaves out a garbage collection that falls inside one. About 0.013 s per s alone against the limit of 0.064 (0.0682 s per s on the wall clock under a load of 12 failed it).
  const cpuSeconds = () => { const u = process.cpuUsage(); return (u.user + u.system) / 1e6; };
  let perSecond = Infinity;
  for (let run = 0; run < 3; run++) {
    const engine = new DX10Engine(k, held, rate);   // a new engine each time: the held voices start again
    const c0 = cpuSeconds();
    engine.render(out, 441000);
    perSecond = Math.min(perSecond, (cpuSeconds() - c0) / 10);
  }
  assert.ok(perSecond < (DX10_COSTS.block + (8 * DX10_COSTS.voice)) * 2, `8 voices: ${perSecond.toFixed(4)} s per s`);
});
