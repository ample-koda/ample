// The swing of a sequencer, the same cases as SequencerSwingTests (C#). Run: node --test web/lib/test/
import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import { sequencePreviewPlan } from '../clientside-sequencer.mjs';
import { sequencerSwing, swungNote } from '../sequencer-swing.mjs';

const { amounts, notes } = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/sequencer-swing/cases.json', import.meta.url), 'utf8'));

test('the block and the channel give the amount of the shared cases', () => {
  for (const [block, channel, wanted] of amounts) assert.equal(sequencerSwing(block, channel), wanted, `${block} / ${channel}`);
});

for (const c of notes) {
  test(c.name, () => {
    const made = swungNote(c.at, c.length, c.swing, c.bar, c.tied);
    assert.deepEqual([made.at, made.length], c.to);
  });
}

test('the plan of the preview swings, and is the same without the word and with 0', () => {
  const text = 'sequencer 1\nchannel lead notes wave=square\npattern p bars=1\n  lead 1:0.25:0.25:60:100\nplaylist\n  clip p track=1 at=1 for=1\n';
  const plan = (swing) => sequencePreviewPlan(text, '', 1, 1, 4, null, swing).channels[0].notes;
  assert.deepEqual(plan('0%'), plan(''));
  assert.notDeepEqual(plan('40%'), plan(''));
});
