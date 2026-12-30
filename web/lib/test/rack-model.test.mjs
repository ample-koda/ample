import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { derivePlaylist, kindOf } from '../playlist-model.mjs';
import { isSound, trackOf } from '../route-targets.mjs';
import { documentOf, graphOf, templates } from './twin-graph.mjs';
import { formatDrums, parseDrums } from '../stepseq-model.js';
import { parseSeq } from '../seq-model.mjs';
import { drumPattern, patternPlace, rackDrop, rackRows, rowHeightIn, visibleByTop, withLength, withoutClip, withSteps } from '../rack-model.mjs';

// the sounds and strips of every shared case are held below; the steps go through the whole page in spec-tests/parity/nectar-rack.spec.ts; here the rows are made of a small model by hand
const song = (blocks) => ({
  typeOf: (id) => blocks[id]?.type ?? null, paramsOf: (id) => blocks[id]?.params ?? {}, isSound: (id) => blocks[id]?.type !== 'reverb', sequenceOf: (id) => blocks[id]?.seq ?? null,
  stepsOf: () => 16, versionOf: () => 4,
});
const line = (id, port, block, steps = []) => ({ id, terminal: 'console', port, sources: [{ block, pre: [] }], noteSides: steps.length ? [{ instrument: block, steps }] : [], clips: [] });

test('the rows come in the order of the lines: a voice each for drums, a picture for what plays notes, and a loose sound at the end', () => {
  const blocks = { beat: { type: 'drums', params: { pattern: 'kick:x... snare:....x...' } }, pad: { type: 'synth' }, padClip: { type: 'midi-clip' }, ping: { type: 'import-audio' },
    hall: { type: 'reverb' } };
  const rows = rackRows({ lines: [line('l1', 1, 'beat'), line('l2', 2, 'pad', ['padClip'])], loose: [{ block: 'ping' }, { block: 'hall' }] }, song(blocks));
  assert.deepEqual(rows.map((r) => `${r.kind} ${r.name}`), ['block beat', 'voice kick', 'voice snare', 'notes pad', 'sound ping']);
  assert.equal(rows[1].steps.join(''), 'x...x...x...x...');   // four steps repeat over the bar, as they play
  assert.deepEqual(rows[3].mixer, { id: 'console', lane: 1 });
  assert.equal(rows[3].clip, 'padClip');
  assert.equal(rows[4].mixer, null);
});

test('voices written as formulas and a pattern that cannot be read are not shown as steps', () => {
  for (const params of [{ hat: '= every(4)' }, { pattern: 'kick' }]) {
    const rows = rackRows({ lines: [line('l1', 1, 'beat')], loose: [] }, song({ beat: { type: 'drums', params } }));
    assert.equal(rows.length, 2, JSON.stringify(params));
    assert.equal(rows[1].kind, 'closed');
    assert.ok(rows[1].why.length > 10);
  }
});

test('a pattern of two bars gives its two bars, a shorter voice as it plays', () => {
  const rows = rackRows({ lines: [line('l1', 1, 'beat')], loose: [] }, song({ beat: { type: 'drums', params: { pattern: `kick:${'x...'.repeat(8)} hat:x.` } } }));
  assert.deepEqual(rows.slice(1).map((r) => [r.kind, r.steps.length, r.bar]), [['voice', 32, 16], ['voice', 32, 16]]);
});

test('the pattern that is open says where the song plays it', () => {
  const seq = { clips: [{ pattern: 'b', at: 9 }, { pattern: 'a', at: 5 }, { pattern: 'b', at: 3 }] };
  assert.deepEqual(patternPlace({ type: 'sequencer', start: 5, pattern: 'b', seq, bars: 2 }), { at: 7, bars: 2 });
  assert.deepEqual(patternPlace({ type: 'sequencer', start: 5, pattern: 'c', seq, bars: 1 }), { at: null, bars: 1 });
  assert.deepEqual(patternPlace({ type: 'drums', start: 9, pattern: 'main', bars: 1 }), { at: 9, bars: 1 });
  const sections = [{ name: 'verse', bars: 4 }, { name: 'fill', bars: 1 }];
  assert.deepEqual(patternPlace({ type: 'drums', start: 9, pattern: 'fill', sections, bars: 1 }), { at: 13, bars: 1 });
  assert.deepEqual(patternPlace({ type: 'drums', start: 9, pattern: 'main', sections, bars: 1 }), { at: null, bars: 1 });
});

test('a drag on one voice writes that voice and leaves the options and the odd steps of the others', () => {
  const { voices } = parseDrums('kick:x...x?30%...@l-6 hat:x.', 16, 4);
  const text = formatDrums(withSteps(voices, 1, [1, 3], 'x'), 16, 4);
  const [kick, hat] = text.split(' ');
  assert.match(kick, /^kick:x\.\.\.x\?30/);
  assert.match(kick, /@l-6$/);
  assert.equal(hat, 'hat:xxxxx.x.x.x.x.x.');
});

test('only the rows in view are drawn', () => {
  const even = (n) => Array.from({ length: n }, (_, i) => i * 30);
  assert.deepEqual(visibleByTop(even(1000), 30000, 3000, 300, 8), { first: 92, last: 118 });
  assert.deepEqual(visibleByTop(even(3), 90, 0, 300, 8), { first: 0, last: 3 });
  assert.deepEqual(visibleByTop([], 0, 0, 300), { first: 0, last: 0 });
  // rows of their own heights: the second one is the first in view once the first is scrolled away
  assert.deepEqual(visibleByTop([0, 140, 188], 288, 150, 20, 0), { first: 1, last: 2 });
  assert.equal(rowHeightIn('', { steps: [1] }), 30);
  assert.deepEqual([rowHeightIn('touch', { steps: [1] }), rowHeightIn('narrow', { steps: [1] }), rowHeightIn('narrow', {})], [40, 84, 40]);
  assert.equal(rowHeightIn('rail', {}), 46);
  assert.equal(rowHeightIn('bar', { steps: Array(16).fill('.') }), 140);
});

const drops = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/nectar/rack-drop.json', import.meta.url), 'utf8')).cases;
for (const c of drops) {
  test(`drop: ${c.name}`, () => {
    const rows = c.rows.map(([kind, type, block, name, channel]) => ({ kind, type: channel ?? type, block, name })), plan = rackDrop(rows, rows[c.on] ?? null, c.path);
    if (c.why) { assert.ok(plan.why); return; }
    assert.deepEqual(plan, { kind: c.kind, block: c.block });
  });
}

test('the rack shows the chosen drum pattern, else the first of the song of patterns, else the plain one', () => {
  const params = { pattern: 'kick:x...', patterns: 'verse=kick:xx.. / fill=snare:xxxx' };
  assert.deepEqual(drumPattern(params), { name: 'pattern', grid: 'kick:x...' });
  assert.deepEqual(drumPattern(params, 'fill'), { name: 'fill', grid: 'snare:xxxx' });
  assert.deepEqual(drumPattern({ ...params, song: 'verse*4 fill' }), { name: 'verse', grid: 'kick:xx..' });
  assert.deepEqual(drumPattern({ ...params, song: 'verse*4 fill' }, 'pattern'), { name: 'pattern', grid: 'kick:x...' });
  assert.deepEqual(drumPattern({ ...params }, 'gone'), { name: 'pattern', grid: 'kick:x...' });
  assert.deepEqual(drumPattern({}), { name: 'pattern', grid: 'beat-A' });
});

test('a longer pattern gets empty steps, a shorter one says how many hits went', () => {
  const { voices } = parseDrums('kick:x...x... snare:....x...', 8);
  const longer = withLength(voices, 8, 16);
  assert.deepEqual([longer.lost, formatDrums(longer.voices, 16)], [0, 'kick:x...x........... snare:....x...........']);
  const shorter = withLength(voices, 8, 4);
  assert.deepEqual([shorter.lost, formatDrums(shorter.voices, 4)], [2, 'kick:x... snare:....']);
});

// the blocks of a song of the shared cases, with what stands in them; a sequence that is kept in the song is not read
const blocksOf = (lines) => {
  const blocks = [];
  for (const text of lines) {
    const head = /^([\w-]+) (\w+)(?: at \d+ for \d+)? \{$/.exec(text), word = /^ {2}([\w-]+) ([^{]+)$/.exec(text);
    if (head) blocks.push({ type: head[1], name: head[2], params: {}, from: [] });
    else if (word?.[1] === 'from') blocks.at(-1).from.push(word[2]);
    else if (word) blocks.at(-1).params[word[1]] = word[2];
  }
  return blocks;
};

test('a channel that has no sound yet says so on its row', () => {
  const seq = parseSeq('sequencer 1\nchannel new drum\nchannel kick drum sample=k.wav\nchannel hum loop\nchannel lead notes\npattern a bars=1\n').seq;
  const rows = rackRows({ lines: [line('l1', 1, 'sq')], loose: [] }, song({ sq: { type: 'sequencer', seq } })).filter((r) => r.kind === 'channel');
  assert.deepEqual(rows.map((r) => r.noSound ?? null), ['new has no sample yet, so it is silent.', null, 'hum has no file yet, so it is silent.', null]);
});

for (const { name, song: lines, rows: wanted } of JSON.parse(fs.readFileSync(new URL('../../../spec-tests/nectar/rack-rows.json', import.meta.url), 'utf8')).cases) {
  test(`the strip of a sound: ${name}`, () => {
    const blocks = blocksOf(lines), graph = { ...graphOf({ blocks }), isEffect: (tpl) => kindOf(tpl, templates[tpl]) === 'chain' };
    const rows = rackRows(derivePlaylist(documentOf({ blocks }), templates), { ...song(Object.fromEntries(blocks.map((b) => [b.name, b]))),
      isSound: (id) => isSound(templates[blocks.find((b) => b.name === id).type]), trackOf: (id) => trackOf(graph, id) });
    const said = rows.filter((r) => ['block', 'notes', 'sound'].includes(r.kind)).map((r) => [r.kind, r.name, r.mixer && `${r.mixer.id}:${r.mixer.lane}`, r.clip].filter(Boolean).join(' '));
    assert.deepEqual(said, wanted.filter((r) => /^(block|notes|sound) /.test(r)));
  });
}

test('a sound without a clip says what it is in a few words', () => {
  const synth = { inputs: [{ name: 'notes', type: 'midi' }] }, wire = { to: 's', inName: 'notes', from: 'arp' };
  assert.equal(withoutClip({ id: 's' }, synth, []), 'No notes yet');
  assert.equal(withoutClip({ id: 's' }, synth, [{ ...wire, disabled: true }]), 'No notes yet');
  assert.equal(withoutClip({ id: 's' }, synth, [wire]), 'Notes from arp');
  assert.equal(withoutClip({ id: 's' }, { inputs: [] }, []), 'Makes its own sound');
});
