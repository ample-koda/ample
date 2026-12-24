import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { MAX_BAR, barInside, barsOfRow, check, deletePatternImpact, parseLanes, parseSeq, songBars, stepClass, stepsOfBar, trackCount, wholeOf } from '../seq-model.mjs';

const TEXT = 'sequencer 1\nchannel kick drum sample=samples/kick.wav vol=-3\nchannel lead notes wave=square\npattern verse bars=2 color=#4a90d9\n  kick x...x...|x.......\n  lead 1:0:1:60:96 2:0:2:67:96\nplaylist\n  clip verse track=1 at=1 for=4\n  section Intro at=1 for=2 color=#4a90d9\n';

test('a sequence is read, and a mistake names its line', () => {
  const { seq, error } = parseSeq(TEXT);
  assert.equal(error, undefined);
  assert.deepEqual(seq.channels.map((c) => [c.name, c.type]), [['kick', 'drum'], ['lead', 'notes']]);
  assert.equal(seq.channels[0].settings.vol, '-3');
  assert.deepEqual(seq.patterns[0].rows, { kick: 'x...x...|x.......', lead: '1:0:1:60:96 2:0:2:67:96' });
  assert.deepEqual(seq.clips[0], { pattern: 'verse', track: 1, at: 1, bars: 4 });
  assert.match(parseSeq('sequencer 1\nchannel kick drum\npattern p bars=0\n').error, /line 3/);
  for (const bad of ['channel kick drum', 'sequencer 1\nchannel kick wobble', 'sequencer 1\nchannel kick drum\nchannel kick drum', 'sequencer 1\n  indented', 'sequencer 1\nplaylist\n  clip x']) assert.ok(parseSeq(bad).error, bad);
  const loose = parseSeq('# a comment\nsequencer 1\n\nchannel a drum  sample="a b.wav"\n').seq;   // blank lines and extra spaces do not count, a comment is kept
  assert.deepEqual([loose.intro, loose.channels[0].settings], [['# a comment'], { sample: 'a b.wav' }]);
});

test('the lanes are read like the engine does', () => {
  const { seq } = parseSeq(TEXT);
  assert.deepEqual(parseLanes('lane1=kick lane2=kick+lead lane3=all', seq.channels), { 1: ['kick'], 2: ['kick', 'lead'], 3: ['kick', 'lead'] });
  assert.deepEqual(parseLanes('lane0=kick lane9=kick junk', seq.channels), {});
});

test('drum steps: a row is one group of sixteen steps a bar, a short bar and a missing bar repeat', () => {
  assert.deepEqual(barsOfRow('x...', 2), ['x...x...x...x...', 'x...x...x...x...']);
  assert.deepEqual(barsOfRow('x...x...x...x...|....x...', 2), ['x...x...x...x...', '....x.......x...']);
});

test('the playlist: its length and its tracks, and a clip of a missing pattern or a row of a missing channel is a problem', () => {
  const { seq } = parseSeq(`${TEXT}  clip verse track=2 at=5 for=2\n`);
  assert.equal(songBars(seq), 6);
  assert.equal(trackCount(seq), 4);
  assert.equal(trackCount(parseSeq(`${TEXT}  clip verse track=7 at=5 for=2\n`).seq), 7);
  assert.deepEqual(check(seq), []);
  assert.deepEqual(check(parseSeq(`${TEXT}  clip nope track=1 at=1 for=1\n`).seq), ["a clip names the pattern 'nope', which is not defined"]);
  const ghost = TEXT.replace('playlist\n', '  ghost x\nplaylist\n');
  assert.deepEqual(check(parseSeq(ghost).seq), ["the pattern 'verse' has a row for 'ghost', which is not a channel"]);
});

const COMMENTED = [
  '# the band of the song',
  'sequencer 1',
  '# the kick',
  'channel kick drum sample=samples/kick.wav',
  '# the verse, four bars',
  'pattern verse bars=4',
  '  # on every beat',
  '  kick x...x...x...x...',
  '# when it plays',
  'playlist',
  '  # the first verse',
  '  clip verse track=1 at=1 for=4',
  '  # the first part',
  '  section Verse at=1 for=4',
  '  # the drop',
  '  marker Drop at=3',
  '  # keep going',
  '  loop at=1 for=4',
  '# the end',
  '',
].join('\n');

test('comments stay where they were written: above their line, at the top and at the end', () => {
  const { seq, error } = parseSeq(COMMENTED);
  assert.equal(error, undefined);
  assert.deepEqual(seq.intro, ['# the band of the song']);
  assert.deepEqual(seq.channels[0].notes, ['# the kick']);
  assert.deepEqual(seq.patterns[0].notes, ['# the verse, four bars']);
  assert.deepEqual(seq.patterns[0].rowNotes, { kick: ['# on every beat'] });
  assert.deepEqual(seq.playlistNotes, ['# when it plays']);
  assert.deepEqual(seq.clips[0].notes, ['# the first verse']);
  assert.deepEqual(seq.footer, ['# the end']);
});

test('deleting a pattern says what leaves with it: its variations and the clips of all of them', () => {
  const variations = 'pattern verse-b bars=2 from=verse\npattern verse-c bars=2 from=verse\nplaylist\n';
  const { seq } = parseSeq(`${TEXT.replace('playlist\n', variations)}  clip verse-c track=2 at=5 for=2\n`);
  assert.deepEqual(deletePatternImpact(parseSeq(TEXT).seq, 'verse'), { variations: [], clips: 1 });
  assert.deepEqual(deletePatternImpact(seq, 'verse'), { variations: ['verse-b', 'verse-c'], clips: 2 });
  assert.deepEqual(deletePatternImpact(seq, 'verse-c'), { variations: [], clips: 1 });   // a variation on its own takes only itself and its clips
});

test('the question before a delete counts what the delete takes (the shared cases of seq.pattern-remove)', () => {
  const read = (v) => parseSeq(Array.isArray(v) ? v.join('\n') : v).seq;
  const file = new URL('../../../spec-tests/song-edits/sequence.json', import.meta.url);
  const cases = JSON.parse(readFileSync(file, 'utf8')).cases.filter((c) => c.op.type === 'seq.pattern-remove' && c.result.text !== undefined);
  assert.ok(cases.length > 1);
  for (const c of cases) {
    const before = read(c.text), after = read(c.result.text);
    const impact = deletePatternImpact(before, c.op.pattern);
    const gone = before.patterns.map((p) => p.name).filter((n) => !after.patterns.some((p) => p.name === n) && n !== c.op.pattern);
    assert.deepEqual(impact, { variations: gone, clips: before.clips.length - after.clips.length }, c.name);
  }
});

test('a triplet or thirty-second row has its own number of steps, as the server plays them (bug 4)', () => {
  assert.deepEqual(barsOfRow('x..x..x..x..|x..x..x..x..', 2), ['x..x..x..x..', 'x..x..x..x..']);
  assert.equal(barsOfRow('x'.padEnd(32, '.'), 1)[0].length, 32);
  assert.equal(stepsOfBar('x...', 16), 16);
  assert.equal(stepsOfBar('x'.padEnd(24, '.'), 16), 24);
});

test('in 3/4 a bar has twelve sixteenths (bug 4)', () => {
  assert.deepEqual(barsOfRow('x...', 1, 12), ['x...x...x...']);
});

test('the look of a step cell follows the steps of the bar', () => {
  assert.deepEqual([0, 1, 2, 3, 4].map((s) => stepClass(s, 16, 4)), ['beat', 'sixteenth', 'eighth', 'sixteenth', 'beat']);
  assert.deepEqual([0, 1, 2, 3].map((s) => stepClass(s, 12, 4)), ['beat', 'sixteenth', 'sixteenth', 'beat']);
  assert.equal(stepClass(4, 12, 3), 'beat');
});

test('a typed text is a whole number or nothing (the cases of SequenceEditsTests.A_typed_text_is_a_whole_number_or_nothing)', () => {
  const cases = [['12', 12], [' 7 ', 7], ['-3', -3], ['0', 0], ['', null], [null, null], ['2.5', null], ['1e3', null], ['four', null], ['99999999999999999999', null]];
  for (const [typed, number] of cases) assert.equal(wholeOf(typed), number, String(typed));
});

test('a drag or a key stops at the first and the last bar', () => {
  assert.deepEqual([-4, 0, 1, 2.6, MAX_BAR, MAX_BAR + 8].map(barInside), [1, 1, 1, 3, 99999, 99999]);
});
