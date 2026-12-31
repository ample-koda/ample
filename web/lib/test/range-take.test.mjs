// A range preview took the built take of an instrument as it came (the whole song from bar 1), so the page played the whole song for a range of two bars,
// and a twin of the range (cut to the range) mixed with it landed at another place. The build makes such a take from its own start and its mixer cuts the range.
import test from 'node:test';
import assert from 'node:assert/strict';
import { blockOrigin, cutTakeToRange, isArranged, laysOnFirstFrames, ownLength, ownWindow, placeOwn, readsOtherBars, readsKeyElsewhere, takeLength } from '../range-take.mjs';
import { sameSamples } from './sample-compare.mjs';

const blocks = [
  { name: 'notes', type: 'midi-clip', parts: [{ at: 3, length: 4 }], froms: [] },
  { name: 'pad', type: 'synth', parts: [], froms: [{ block: 'notes', output: 'notes', input: 'notes', disabled: false }] },
  { name: 'echo', type: 'delay', parts: [], froms: [{ block: 'pad', output: 'audio', input: 'in', disabled: false }] },
  { name: 'mix', type: 'mixer', parts: [], froms: [{ block: 'echo', output: 'audio', input: 'in1', disabled: false }] },
  { name: 'after', type: 'reverb', parts: [], froms: [{ block: 'mix', output: 'mix', input: 'in', disabled: false }] },
];

test('instruments and the effects after them are not arranged; what follows a mixer is', () => {
  assert.equal(isArranged(blocks, 'pad'), false);
  assert.equal(isArranged(blocks, 'echo'), false);
  assert.equal(isArranged(blocks, 'mix'), true);
  assert.equal(isArranged(blocks, 'after'), true);
});

test('a take starts at the part of the clip that feeds it', () => {
  assert.equal(blockOrigin(blocks, 'pad'), 3);
  assert.equal(blockOrigin(blocks, 'echo'), 3);
  assert.equal(blockOrigin(blocks, 'mix'), 1);
});

test('the range is cut from a take that starts at its origin, with silence where the take has nothing', () => {
  const rate = 10, take = { sampleRate: rate, channels: [Float32Array.from({ length: 80 }, (_, i) => i)] };   // 8 bars of 1 s
  const cut = cutTakeToRange(take, { firstBar: 5, bars: 2, barSeconds: 1 });
  sameSamples([...cut.channels[0]], Array.from({ length: 20 }, (_, i) => 40 + i));
  const late = cutTakeToRange(take, { firstBar: 5, bars: 2, origin: 3, barSeconds: 1 });
  assert.equal(late.channels[0][0], 20);
  const before = cutTakeToRange(take, { firstBar: 1, bars: 2, origin: 2, barSeconds: 1 });
  assert.deepEqual([...before.channels[0]].slice(8, 12), [0, 0, 0, 1]);
  const after = cutTakeToRange(take, { firstBar: 8, bars: 2, barSeconds: 1 });
  assert.equal(after.channels[0].length, 20);
  assert.equal(after.channels[0][15], 0);
});

test('an effect before a mixer hears the sound before the range when a note of its chain starts before it', async () => {
  const { soundsBeforeRange, TAIL_EFFECTS } = await import('../range-take.mjs');
  const chain = () => [
    { name: 'clip', type: 'midi-clip', parts: [{ at: 1, length: 4 }], froms: [] },
    { name: 'pluck', type: 'sampler', parts: [], froms: [{ block: 'clip', output: 'notes', input: 'notes', disabled: false }] },
    { name: 'echo', type: 'delay', parts: [], froms: [{ block: 'pluck', output: 'audio', input: 'in', disabled: false }] },
  ];
  const notes = (bars) => async (name) => (name === 'pluck' ? bars.map((bar) => ({ bar, beat: 0, beats: 0.5, pitch: 60, velocity: 90 })) : null);
  assert.equal(TAIL_EFFECTS.has('delay'), true);
  assert.equal(await soundsBeforeRange(chain(), 'echo', 2, notes([1, 3])), true);    // a note in bar 1: its echoes ring into bar 2
  assert.equal(await soundsBeforeRange(chain(), 'echo', 2, notes([2, 3])), false);   // nothing before bar 2: the twin is the build
  assert.equal(await soundsBeforeRange(chain(), 'echo', 2, async () => null), true);  // notes not known here: counted as sound
  const late = chain(); late[0].parts = [{ at: 3, length: 2 }];
  assert.equal(await soundsBeforeRange(late, 'echo', 4, notes([1])), true);   // bar 1 of a clip placed at 3 is song bar 3
  assert.equal(await soundsBeforeRange(late, 'echo', 3, notes([1])), false);
});

test('a block that begins later counts from its own first bar, and the mixer places it', () => {
  assert.deepEqual(ownWindow(blocks, 'pad', 1, 8), { origin: 3, start: 3, lead: 2, firstBar: 1, bars: 6 });
  assert.deepEqual(ownWindow(blocks, 'echo', 5, 2), { origin: 3, start: 5, lead: 0, firstBar: 3, bars: 2 });
  assert.equal(ownWindow(blocks, 'pad', 1, 2).bars, 0);   // behind the range: nothing
  assert.deepEqual(ownWindow(blocks, 'mix', 5, 2), { origin: 1, start: 5, lead: 0, firstBar: 5, bars: 2 });
});

test('a sound is placed with silence before it and ends with the last clip', () => {
  const audio = { sampleRate: 10, channels: [Float32Array.from([1, 2, 3, 4])] };
  sameSamples([...placeOwn(audio, 2, 2).channels[0]], [0, 0, 0, 0, 1, 2, 3, 4]);
  sameSamples([...placeOwn(audio, 0, 2, 3).channels[0]], [1, 2, 3, 0]);
  assert.equal(placeOwn(audio, 0, 2), audio);   // nothing to do: the same sound
  assert.equal(ownLength([{ at: 5, length: 1 }, { at: 7, length: 2 }]), 4);
  assert.equal(ownLength([]), 0);
  assert.equal(ownLength([{ at: 1, length: 0 }]), 0);   // its length is not known
});

const instrument = (name, at) => ({ name, type: 'synth', parts: [{ at, length: 4 }], froms: [] });
const ducked = (parts, key = 1) => [instrument('pad', 5), instrument('kick', key),
  { name: 'pump', type: 'duck', parts, froms: [{ block: 'pad', output: 'audio', input: 'in', disabled: false }, { block: 'kick', output: 'audio', input: 'key', disabled: false }] }];
const wires = [{ from: 'pad', to: 'pump', type: 'audio' }, { from: 'kick', to: 'pump', type: 'audio' }];

test('a placed block that begins at another bar than one of its sounds reads other bars, its key counted in', () => {
  const at5 = [{ at: 5, length: 4 }];
  assert.equal(readsOtherBars(ducked(at5), 'pump', wires), true);         // the key begins at bar 1
  assert.equal(readsOtherBars(ducked(at5, 5), 'pump', wires), false);
  assert.equal(readsOtherBars(ducked([{ at: 6, length: 2 }], 5), 'pump', wires), true);   // the sound itself
  assert.equal(readsOtherBars(ducked([]), 'pump', wires), false);         // no clips: nothing is cut out
  assert.equal(readsOtherBars(ducked(at5), 'pump', [{ ...wires[1], type: 'control' }]), false);
});

test('without clips the sounds lie on their first frames: a chain by the bars of the song cannot play that', () => {
  assert.equal(laysOnFirstFrames(ducked([]), 'pump', wires), true);
  assert.equal(laysOnFirstFrames(ducked([], 5), 'pump', wires), false);
  assert.equal(laysOnFirstFrames(ducked([{ at: 5, length: 4 }]), 'pump', wires), false);
  assert.equal(laysOnFirstFrames([...ducked([]).slice(0, 2), { name: 'pump', type: 'mixer', parts: [], froms: [] }], 'pump', wires), false);   // a mixer places its sounds
});

test('an instrument without clips ends with the clip that gives its notes, unless the song ends there', () => {
  assert.equal(takeLength(blocks, 'pad', 8), 4);   // bars 3 to 6
  assert.equal(takeLength(blocks, 'pad', 6), 0);   // its last notes ring out into the tail of the master
  assert.equal(takeLength(blocks, 'echo', 8), 0);  // an echo rings on
  assert.equal(takeLength(ducked([]), 'pad', 8), 4);
  assert.equal(takeLength(blocks, 'after', 8), 0);
});

test('an effect that plays only its own bars behind a mixer is not on the time of the song', () => {
  const windowed = blocks.map((b) => (b.name === 'after' ? { ...b, parts: [{ at: 4, length: 2 }], window: true } : b));
  assert.equal(isArranged(windowed, 'after'), false);
  assert.equal(ownWindow(windowed, 'after', 1, 8).lead, 3);
});

test('a block without clips that names its bars ends there, whatever clip gives its notes', () => {
  const kit = { name: 'kit', type: 'drum-voice', parts: [], froms: [{ block: 'pad', output: 'notes', input: 'notes', disabled: false }] };
  assert.equal(takeLength([instrument('pad', 5), { ...kit, bars: 2 }], 'kit', 8), 2);
  assert.equal(takeLength([instrument('pad', 1), kit], 'kit', 8), 4);
});

test('a key is read at its own bars of the song: a take only where the first frames would be laid together', () => {
  const pump = { name: 'pump', type: 'compressor', parts: [], placesKeys: ['key'],
    froms: [{ block: 'pad', output: 'audio', input: 'in', disabled: false }, { block: 'kick', output: 'audio', input: 'key', disabled: false }] };
  const wired = [{ from: 'pad', to: 'pump', type: 'audio', inName: 'in' }, { from: 'kick', to: 'pump', type: 'audio', inName: 'key' }];
  const song = (own, kick) => [instrument('pad', 5), instrument('kick', kick), own];
  assert.equal(laysOnFirstFrames(song(pump, 1), 'pump', wired), false);
  assert.equal(readsKeyElsewhere(song(pump, 1), 'pump', wired), true);
  assert.equal(readsKeyElsewhere(song(pump, 5), 'pump', wired), false, 'both begin at bar 5');
  assert.equal(readsKeyElsewhere(song(pump, 1), 'pump', wired.map((w) => ({ ...w, disabled: true }))), false, 'a wire that is off');
  // the server names no keys of a block with the older word, or of an older song
  const old = { ...pump, placesKeys: null };
  assert.equal(laysOnFirstFrames(song(old, 1), 'pump', wired), true);
  assert.equal(readsKeyElsewhere(song(old, 1), 'pump', wired), false);
  // a key behind a bus is on the time of the song
  const bus = { name: 'group', type: 'bus', parts: [], froms: [{ block: 'kick', output: 'audio', input: 'in1', disabled: false }] };
  const grouped = [...song(pump, 5), bus], by = [wired[0], { ...wired[1], from: 'group' }];
  assert.equal(readsKeyElsewhere(grouped, 'pump', by), true);
});

test('a send that puts its sounds on their bars begins with the earliest; an older one begins at bar 1 and lays them there', () => {
  const send = { name: 'out', type: 'send', parts: [], placesSounds: true,
    froms: [{ block: 'pad', output: 'audio', input: 'in1', disabled: false }, { block: 'kick', output: 'audio', input: 'in2', disabled: false }] };
  const wired = [{ from: 'pad', to: 'out', type: 'audio' }, { from: 'kick', to: 'out', type: 'audio' }], song = (own, kick = 3) => [instrument('pad', 5), instrument('kick', kick), own];
  const echo = { name: 'echo', type: 'delay', parts: [], froms: [{ block: 'out', output: 'send', input: 'in', disabled: false }] };
  assert.equal(blockOrigin(song(send), 'out'), 3);
  assert.equal(blockOrigin([...song(send), echo], 'echo'), 3);
  assert.equal(laysOnFirstFrames(song(send), 'out', wired), false);
  // a curve block that steers a level begins at bar 1 and does not say where the send begins
  const steered = { ...send, froms: [...send.froms, { block: 'moves', output: 'level', input: 'level1', disabled: false }] };
  assert.equal(blockOrigin([...song(steered), { name: 'moves', type: 'curve', parts: [], froms: [] }], 'out'), 3);
  const old = { ...send, placesSounds: false };
  assert.equal(blockOrigin(song(old), 'out'), 1);
  assert.equal(laysOnFirstFrames(song(old), 'out', wired), true);
  // many ways back cost no more than the blocks there are, and a loop ends
  const chain = Array.from({ length: 60 }, (_, i) => ({ ...send, name: `s${i}`, froms: ['in1', 'in2', 'in3'].map((input) => ({ block: i ? `s${i - 1}` : 'pad', output: 'audio', input })) }));
  assert.equal(blockOrigin([instrument('pad', 7), ...chain], 's59'), 7);
  assert.equal(blockOrigin([{ ...send, name: 'a', froms: [{ block: 'a', output: 'audio', input: 'in1' }] }], 'a'), 1);
});
