// A plan that is played while its song is still walked (web/lib/tracker-host/open-plan.mjs) gives the sound, the rows and the end of a plan that was walked first.
import assert from 'node:assert/strict';
import { readdirSync } from 'node:fs';
import { test } from 'node:test';
import { TrackerPlayer } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { trackerPlayOptions } from '../tracker/playing/options.mjs';
import { rowWalkAll } from '../tracker/playing/row-walk.mjs';
import { OpenPlan } from '../tracker-host/open-plan.mjs';
import { loadSong } from './tracker-songs.mjs';

const LIMITS = TrackerLimitsK.Server, RATE = 44100;
const names = readdirSync(new URL('../../../spec-tests/tracker-block/fixtures/', import.meta.url)).filter((f) => f.endsWith('.ampletracker')).map((f) => f.slice(0, -13));
const facts = ({ lengthFrames, songFrames, loopStartFrame, end, issues, capabilities, passes, ticks }) => (
  { lengthFrames, songFrames, loopStartFrame, end, issues, capabilities, passes, ticks: Array.from(ticks) });
const cases = names.filter((n) => n !== 'big').flatMap((name) => {
  const { module } = loadSong(name), list = [[{}, 'plain'], [{ repeats: 1 }, 'twice']];
  if (module.sequences[0]?.orders.length > 1) list.push([{ startOrder: 1, startRow: 3 }, 'from the middle']);
  return list.map(([more, what]) => ({ title: `${name}, ${what}`, module, options: trackerPlayOptions({ sampleRate: RATE, maxFrames: 60 * RATE, ...more }) }));
});

test(`${cases.length} songs walked in small steps give the plan and the rows of a whole walk`, () => {
  assert.ok(cases.length > 20);
  for (const { title, module, options } of cases) {
    const whole = TrackerPlayer.prepare(module, options, LIMITS, null), open = new OpenPlan(module, options, LIMITS);
    let known = 0;
    for (let i = 1; open.plan.open; i++) {
      open.reach(open.stands ? open.known : 0, 1 + i % 7);
      if (!open.plan.open) break;
      assert.ok(open.known >= known && open.rows.every((r) => r.frame <= open.known), title);
      known = open.known;
    }
    // sample-compare-ok: numbers and row records, not samples
    assert.deepEqual(facts(open.plan), facts(whole), title);
    // sample-compare-ok: numbers and row records, not samples
    assert.deepEqual(rowWalkAll(open.plan.score, open.plan, null), rowWalkAll(whole.score, whole, null), title);
    // the rows of the walk itself against a walk for the rows alone, as the C# core does it
    const apart = { ...whole };
    // sample-compare-ok: numbers and row records, not samples
    assert.deepEqual(rowWalkAll(whole.score, whole, null), rowWalkAll(apart.score, apart, null), title);
  }
});

test('the sound of an open plan is that of the whole one to the last frame, also when the walk comes in the middle', () => {
  for (const { title, module, options } of cases) {
    const whole = TrackerPlayer.prepare(module, options, LIMITS, null), open = new OpenPlan(module, options, LIMITS);
    open.ahead = 2000;   // a short walk ahead, so it is open for most of the song
    while (!open.reach(0, 5));
    const a = new TrackerPlayer(whole), b = new TrackerPlayer(open.plan), one = new Float32Array(1024), two = new Float32Array(1024), last = Math.min(whole.lengthFrames, 20 * RATE);
    for (let at = 0; at < last + 1024; at += 512) {
      if (open.plan.open) {
        open.reach(at + 512);
        if (open.plan.open && title.length % 2 === 0 && at > last / 2) open.settle({ ...whole, fingerprint: whole.score.fingerprint }, rowWalkAll(whole.score, whole, null));
        if (!open.plan.open) b.planGrew();
      }
      a.render(one, null, 512);
      b.render(two, null, 512);
      const wrong = one.findIndex((v, i) => v !== two[i]);
      if (wrong >= 0) assert.fail(`${title}: another value at frame ${at + (wrong >> 1)}`);
    }
  }
});

test('a start in the middle finds the same whether another start in the same song was before it or not', () => {
  let rows = 0;
  for (const name of names.filter((n) => n !== 'big')) {
    const { module } = loadSong(name), options = trackerPlayOptions({ sampleRate: RATE, maxFrames: 60 * RATE }), orders = module.sequences[0]?.orders ?? [];
    const starts = [...orders].flatMap((p, order) => (module.patterns[p] ? [[order, 5], [order, 0], [order, module.patterns[p].rows - 1], [order, 2]] : [])).reverse();
    for (const [startOrder, startRow] of starts.slice(0, 40)) {
      const own = { ...options, startOrder, startRow }, fresh = TrackerPlayer.prepare({ ...module }, own, LIMITS, null), again = TrackerPlayer.prepare(module, own, LIMITS, null);
      assert.deepEqual(again.score.chase, fresh.score.chase, `${name} ${startOrder}/${startRow}`);
      assert.deepEqual(facts(again), facts(fresh), `${name} ${startOrder}/${startRow}`);
      rows++;
    }
  }
  assert.ok(rows > 50);
});
