// SQ-09: the browser twin of the sequencer counts its notes in the bar the build does (SequencerMeter); the cases are the ones SequencerMeterTests.cs reads.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSequenceChannels, sequencePlanFirst, sequencePreviewPlan } from '../clientside-sequencer.mjs';
import { sequencerBarBeats, sequencerFollowsSong } from '../sequencer-meter.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/sequencer-meter/cases.json', import.meta.url), 'utf8'));
const signal = new AbortController().signal, rate = 44100;
const text = (row) => `sequencer 1\nchannel lead notes wave=square\npattern p bars=1\n  lead ${row}\nplaylist\n  clip p track=1 at=1 for=1\n`;

for (const c of cases) {
  test(`SQ-01 SQ-02 SQ-03 SQ-09 ${c.name}`, async () => {
    const [top, bottom] = c.meter.split('/').map(Number), beats = 4 * top / bottom;
    const node = { tpl: 'sequencer', params: c.word ? { meter: c.word } : {}, hasSections: false };
    const quarters = sequencerBarBeats(node, { ample: c.ample }, beats);
    const plan = sequencePreviewPlan(text(c.row), '', 1, 2, quarters);
    const out = (await renderSequenceChannels(plan, {}, rate, 1, 2, c.samplesPerBar, signal)).mix.channels[0];
    assert.equal(out.findIndex((v) => v !== 0) - 1, c.frame);
  });
}

test('SQ-05 the bar has no default: a caller that forgets it gets an error, not four quarters', () => {
  assert.throws(() => sequencePreviewPlan(text('1:0:1:60:100'), '', 1, 1), /quarters of a bar/);
  assert.throws(() => sequencePlanFirst(text('1:0:1:60:100'), 2, 66150, rate), /quarters of a bar/);
  assert.throws(() => sequencerFollowsSong(''), /version/);
});

test('SQ-07 the words of the meter line', () => {
  assert.equal(sequencerFollowsSong('', 4), true);
  assert.equal(sequencerFollowsSong('', 3), false);
  assert.equal(sequencerFollowsSong('ample-legacy-v0.3.0  # kept', 4), false);
  assert.equal(sequencerFollowsSong('"ample-legacy-v0.2.2"', 4), false);
  assert.equal(sequencerFollowsSong('song', 1), true);
});
