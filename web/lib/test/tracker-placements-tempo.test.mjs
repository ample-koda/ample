// "placements restart" in a song whose tempo changes: every placement follows the tempos at its own place. The options of its plans are those of C#
// (spec-tests/tracker-block/placements-tempo.json, tests/Ample.Engine.Tests/TrackerSongTempoTests.cs), and the run is the plans, each from its own first frame.
import test from 'node:test';
import assert from 'node:assert/strict';
import { TrackerPlayer, trackerTimeline } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { optionRulesText } from '../tracker/playing/option-rules.mjs';
import { SongClock } from '../song-clock.mjs';
import { preparedNotes, prepareTracker } from '../tracker-host/prepared.mjs';
import { CUT_FRAMES, OUTPUTS, planOf, TrackerRun } from '../tracker-host/run.mjs';
import { notesMoved, notesReach, tempoMapOf } from '../tracker-host/tempo-map.mjs';
import { sameSamples } from './sample-compare.mjs';
import { corpus, loadSong } from './tracker-songs.mjs';

const { composition, cases } = corpus('placements-tempo.json');
const song = SongClock.ofText(composition, 44_100);
const clock = { rate: 44_100, samplesPerBar: 88_200, beatsPerBar: 4, tempoMilli: 120_000, song };
const ready = (c) => prepareTracker({ params: c.params, sections: [], parts: c.parts.map(([at, length]) => ({ at, length })) }, loadSong('seven'), clock, 1, null, TrackerLimitsK.Default);

function play(run, frames, size = 1024) {
  const all = new Float32Array(2 * frames), part = new Float32Array(2 * size), outputs = new Array(OUTPUTS).fill(null);
  outputs[0] = part;
  for (let at = 0; at < frames; at += size) {
    const count = Math.min(size, frames - at);
    run.render(outputs, count);
    all.set(part.subarray(0, 2 * count), 2 * at);
  }
  return all;
}

for (const c of cases) {
  test(`${c.name}: the plans are those of C#`, () => {
    const prepared = ready(c);
    assert.deepEqual(prepared.places.parts.map((_, i) => optionRulesText(planOf(prepared, i).options)), c.plans);
    assert.equal(prepared.plans.length, new Set(c.plans).size > 1 ? c.plans.length : 0);
  });

  test(`${c.name}: a placement is its own plan from its first frame, also after a state`, () => {
    const prepared = ready(c), { parts, frames } = prepared.places, whole = play(new TrackerRun(prepared), frames);
    parts.forEach(({ start, end }, i) => {
      const own = new Float32Array(2 * (end - start));
      new TrackerPlayer(planOf(prepared, i)).render(own, null, end - start);
      const until = 2 * (end - start - CUT_FRAMES);
      assert.ok(own.some((v) => v !== 0));
      sameSamples(whole.subarray(2 * start, 2 * start + until), own.subarray(0, until), `placement ${i + 1}`);
    });
    const last = parts[parts.length - 1].start + 9000, walked = new TrackerRun(prepared), other = new TrackerRun(prepared);
    walked.advance(last);
    const state = walked.saveState();
    other.restoreState(state);
    sameSamples(play(other, 20_000), whole.subarray(2 * last, 2 * (last + 20_000)), 'from a state in the last placement');
    assert.ok(other.skipTo(0));
    sameSamples(play(other, 20_000), whole.subarray(0, 40_000), 'back in the first');
    if (c.params.tempo === 'song' && !c.params.speed) {
      const rows = parts.map((_, i) => trackerTimeline.rows(planOf(prepared, i), null));
      parts.forEach(({ start }, i) => {
        // a tick at the tempo of its placement; OpenMPT cuts it to whole frames, so its rows come earlier by that share, also after the later tempos
        const tick = 44_100 * 2.5 / song.from(song.barAt(start)).tempoAt(0), share = c.params.ticks === 'openmpt' ? Math.floor(tick) / tick : 1;
        for (let r = 0; r < 16; r++) {
          const frame = start + rows[i][r].frame;
          assert.ok(Math.abs((song.quartersAt(frame) - song.quartersAt(start) - r / 4 * share) * song.framesPerQuarterAt(frame)) <= 2.5, `placement ${i + 1}, row ${r}`);
        }
      });
    }
  });
}

test('ticks as in OpenMPT say once how far the module runs ahead', () => {
  const c = cases.find((one) => one.params.ticks === 'openmpt'), said = ready(c).warnings.filter((w) => w.includes('AMP7117'));
  assert.equal(said.length, 1);
  assert.match(said[0], /at its first tempo it runs 0\.08 % ahead/);   // 918 frames of 918.75
});

test('the notes of the first placement keep their beats at another one', () => {
  const to = song.from(4), notes = Array.from({ length: 12 }, (_, i) => ({ frame: song.frameOf(1, i * 500_000), channel: 1, off: false }));
  notesMoved(notes, song, to).forEach((n, i) => assert.ok(Math.abs(n.frame - to.frameOf(1, i * 500_000)) <= 2.5, `note ${i}`));
  const plain = SongClock.ofText('composition "t" { ample 4  tempo 120  master-seed 1 }', 44_100);
  assert.deepEqual(tempoMapOf(plain), []);
  assert.equal(notesReach(plain, { parts: [], longest: 5 }), 5);
});

test('the notes output gives every placement its own notes', () => {
  const prepared = ready(cases[0]), said = [];
  assert.ok(preparedNotes(prepared, ['notes'], said).notes.notes.length > 0);
});
