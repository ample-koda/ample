// What a new note does to the notes before it, and the loop of a held key (FN-06, FN-07): the shared table that tests/Ample.Audio.Tests/VoiceRulesTests.cs reads too.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { allocateVoices } from '../voice-core.mjs';
import { voiceMeetings, voiceRulesOf, voiceRulesProblem } from '../voice-rules.mjs';
import { holdLoop } from '../voice-sampler.mjs';
import { EXACT } from '../sample-math.mjs';
import { sameSamples } from './sample-compare.mjs';

const table = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-rules/cases.json', import.meta.url), 'utf8'));
const RELEASE = 100;   // the release of the table in frames, at a rate of 1000
const MAX = Number.MAX_SAFE_INTEGER, big = (v) => (v === undefined || v === MAX ? -1 : v), later = (at, frames) => (at === undefined || at === MAX ? MAX : at + frames);
const rulesOf = (r) => voiceRulesOf(r.newNote, r.duplicate, r.action, r.fadeOutMs);

for (const c of table.allocations) {
  test(`FN-07 ${c.id}`, () => {
    const rules = rulesOf(c.rules), settings = { polyphony: 8, mode: 'poly', releaseFrames: RELEASE, rules, fadeFrames: rules.fadeOutMs };
    const got = allocateVoices(c.events, settings, EXACT);
    assert.deepEqual(got.map((s) => [s.slot, s.start, big(s.end), big(s.gateOff), s.note, s.cut === true, big(s.fadeAt)]), c.segments);
    // the voices that sound, looked at every 10 frames (10 ms)
    for (let frame = 0; frame < 1300; frame += 10) {
      const voices = got.filter((s) => s.start <= frame && frame < Math.min(s.end, later(s.gateOff, RELEASE), later(s.fadeAt, settings.fadeFrames))).length;
      assert.equal(voices, c.sounding.findLast(([from]) => from <= frame)[1], `voices at ${frame}`);
    }
  });
}

test('FN-07 a list of notes that is known whole meets itself the same way', () => {
  const notes = table.notes.map(([channel, note, sample, start]) => ({ channel, note, sample, start }));
  for (const c of table.meetings) {
    const of = voiceMeetings(rulesOf(c.rules), notes);
    notes.forEach((n, i) => {
      const { off, cut, fade } = of(n.channel, n.note, n.sample, n.start);
      assert.deepEqual([big(off), big(cut), big(fade)], c.expected[i], `${c.id}, note ${i}`);
    });
  }
});

for (const c of table.holds) {
  test(`FN-06 ${c.id}`, () => {
    const part = Int16Array.from({ length: 400 }, (_, i) => i), expected = [];
    for (const [from, to] of c.runs) for (let i = from, step = to >= from ? 1 : -1; i !== to + step; i += step) expected.push(i);
    for (let i = 0; i < c.zeros; i++) expected.push(0);
    sameSamples(holdLoop(part, c.hold, c.loop, 1000, c.length, c.gate), Int16Array.from(expected));
  });
}

test('FN-07 what changes nothing is no rule, and a mode that plays one note refuses one', () => {
  assert.equal(voiceRulesOf('continue', 'off', 'fade', 500), null);
  assert.equal(voiceRulesProblem('poly', 'note', ['new-note', 'duplicate']), null);
  assert.equal(voiceRulesProblem('legato', 'off', ['duplicate']), null);
  for (const mode of ['mono', 'legato']) {
    assert.match(voiceRulesProblem(mode, 'off', ['new-note']), /AMP7135/);
    assert.match(voiceRulesProblem(mode, 'note', ['duplicate']), /AMP7135/);
  }
});
