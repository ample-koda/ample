// Every song of spec-tests/tracker/cases, tick by tick (CaseTests.cs does the same in C#).
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { trackerTimeline } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { profilesWith } from '../tracker/model/profiles.mjs';
import { quirkOf } from '../tracker/model/quirk.mjs';
import { TrackerEnd } from '../tracker/playing/plan.mjs';
import { TrackerPlayer } from '../tracker/playing/player.mjs';
import { caseIndex, caseOf, moduleOfCase, near, optionsOfCase, traceDifference, traceOf } from './tracker-tracer.mjs';

function wholeSound(module, options) {
  const plan = TrackerPlayer.prepare(module, options, TrackerLimitsK.Default, null), player = new TrackerPlayer(plan);
  const sound = new Float32Array(plan.lengthFrames * 2);
  for (let at = 0; at < plan.lengthFrames; at += 512) {
    const frames = Math.min(512, plan.lengthFrames - at);
    player.render(sound.subarray(at * 2, (at + frames) * 2), null, frames);
  }
  return sound;
}

function firstDifference(trace, pair, name) {
  const to = Math.min(trace.ticks, pair.to);
  assert.ok(to > pair.from, `${name}: nothing to compare between ticks ${pair.from} and ${to}`);
  for (const field of pair.fields) {
    const a = trace.of(pair.channels[0], field), b = trace.of(pair.channels[1], field);
    for (let t = pair.from; t < to; t++) {
      if (Math.abs(a[t] - b[t]) > near(field, a[t])) return `${name}: ${field} at tick ${t} is ${a[t]} and ${b[t]}`;
    }
  }
  return null;
}

for (const name of caseIndex.cases) {
  const one = caseOf(name);
  test(`KP-12 ${name}: ${one.says}`, () => {
    const trace = traceOf(moduleOfCase(one, name), optionsOfCase(one), one.ticks), { plan } = trace;
    for (const { channel, field, from, values, near: own } of one.expect ?? []) {
      const found = trace.of(channel, field);
      assert.ok(found.length >= from + values.length, `${name}: ${found.length} ticks, and ${from + values.length} are described`);
      values.forEach((value, i) => {
        if (value === null) return;
        const far = Math.abs(found[from + i] - value);
        assert.ok(far <= (own ?? near(field, value)), `${name}: ${field} of channel ${channel} at tick ${from + i} is ${found[from + i]}, not ${value}`);
      });
    }
    for (const pair of one.same ?? []) assert.equal(firstDifference(trace, pair, name), null);
    for (const pair of one.differs ?? []) assert.notEqual(firstDifference(trace, pair, name), null);
    for (const { channel, field, from, to } of one.still ?? []) {
      const found = trace.of(channel, field);
      for (let t = from + 1; t < to; t++) assert.equal(found[t], found[from], `${name}: ${field} at tick ${t}`);
    }
    if (one.rows) assert.equal(trackerTimeline.rows(plan).map((r) => `${r.order}:${r.row}`).join(' '), one.rows.join(' '));
    if (one.length !== undefined) assert.equal(plan.lengthFrames, one.length);
    if (one.song !== undefined) assert.equal(plan.songFrames, one.song);
    if (one.loop !== undefined) assert.equal(plan.loopStartFrame, one.loop);
    if (one.end !== undefined) assert.equal(plan.end, TrackerEnd[one.end]);
  });

  for (const quirk of one.changes ?? []) {
    test(`KP-13 ${name}: ${quirk} changes it`, () => {
      const module = moduleOfCase(one, name), number = quirkOf(quirk), options = optionsOfCase(one);
      assert.ok(number >= 0, quirk);
      const profile = profilesWith(module.profile, number, module.profile.quirks.bits[number] === 0);
      const difference = traceDifference(traceOf(module, options, one.ticks), traceOf({ ...module, profile }, options, one.ticks));
      assert.notEqual(difference, null, `${name}: ${quirk} changes nothing`);
    });
  }

  for (const quirk of one.heard ?? []) {
    test(`KP-13 ${name}: ${quirk} is heard`, () => {
      const module = moduleOfCase(one, name), number = quirkOf(quirk), options = optionsOfCase(one);
      assert.ok(number >= 0, quirk);
      const profile = profilesWith(module.profile, number, module.profile.quirks.bits[number] === 0);
      const first = wholeSound(module, options), second = wholeSound({ ...module, profile }, options);
      assert.ok(first.some((x) => x !== 0), `${name} is silent`);
      assert.ok(first.length !== second.length || first.some((x, i) => x !== second[i]), `${name}: ${quirk} is not heard`);
    });
  }
}
