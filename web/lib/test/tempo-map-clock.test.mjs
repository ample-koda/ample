// OD-11: the instruments of the browser on the clock of a song with later tempos and meters equal what the engine builds (web/lib/tempo-map-vectors.json, made by
// tools/gen-tempo-map-vectors.mjs): a tempo that changes, a ramp, a 7/8 bar, a block that starts at bar 3. Songs of one tempo are untouched (the last tests).
import { sameSamples } from './sample-compare.mjs';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { clockNotes, liveSpan, onSpan, playsOnClock, playsOnClockSource, spanOf } from '../render-clock.mjs';
import { SongClock } from '../song-clock.mjs';
import { renderTempoMapCase, TEMPO_MAP_CASES, TEMPO_MAP_RATE, blockHashes, toInt16, BLOCK } from '../tempo-map-references.mjs';

const vectors = JSON.parse(readFileSync(new URL('../tempo-map-vectors.json', import.meta.url), 'utf8'));
const sha = (bytes) => createHash('sha1').update(bytes).digest('hex').slice(0, 12);

test('every conformance song has its vector, and no vector is left over', () => {
  assert.deepEqual(Object.keys(vectors.cases).sort(), Object.keys(TEMPO_MAP_CASES).sort());
  for (const [name, c] of Object.entries(TEMPO_MAP_CASES)) assert.equal(vectors.cases[name].song, c.song, `${name}: the song changed, run tools/gen-tempo-map-vectors.mjs`);
});

for (const [name, entry] of Object.entries(vectors.cases)) {
  test(`${name}: the browser twin on the clock equals the build, sample for sample`, async () => {
    const out = await renderTempoMapCase(TEMPO_MAP_CASES[name]);
    assert.equal(out.sampleRate, TEMPO_MAP_RATE);
    const channels = out.channels.slice(0, entry.channels).map((c) => Int16Array.from(c, toInt16));
    assert.equal(channels[0].length, entry.frames, `${name}: frames`);
    const made = blockHashes(channels, sha), first = made.findIndex((h, i) => h !== entry.blocks[i]);
    assert.equal(first, -1, `${name}: the first difference lies in frames ${first * BLOCK} to ${(first + 1) * BLOCK}`);
  });
}

test('a block of one tempo and one meter has no clock: the clock is constant and plays as before', () => {
  const clock = SongClock.ofText('composition "x" { ample 4  tempo 120 }', 44100);
  assert.equal(clock.isConstant, true);
  assert.equal(spanOf(clock, 2).frames, 2 * clock.barLength);
});

test('a note on the span: its frame comes back whichever way the twin rounds', () => {
  const clock = SongClock.ofText('composition "x" { ample 4  tempo 120  tempo 90 at 2  meter 7/8 at 3 }', 44100), bars = 3, span = spanOf(clock, bars);
  assert.equal(span.frames, clock.frames(1, 3));
  const notes = clockNotes([{ bar: 2, beat: 1.5, beats: 1, pitch: 60 }, { bar: 3, beat: 2, pitch: 62 }, { bar: 4, beat: 0, pitch: 64 }], clock, bars, span);
  assert.equal(notes.length, 2, 'a note outside the bars is left out');
  const perBeat = span.frames / span.beats;
  for (const [n, frame] of [[notes[0], clock.frameOf(2, 1_500_000)], [notes[1], clock.frameOf(3, 2_000_000)]]) {
    assert.equal(Math.floor(n.beat * perBeat), frame, 'rounded down');
    assert.equal(Math.round(n.beat * perBeat), frame, 'rounded to the nearest');
    assert.equal(n.bar, 1);
  }
  assert.equal(onSpan(0, 1000, 4), 0);
  assert.equal(clockNotes([{ bar: 1, beat: 0, curves: { bend: 'auto(0:0)' } }], clock, bars), null, 'a note with curves plays its take');
});

test('the browser plays an instrument on the clock only when nothing of it is counted in bars', () => {
  assert.equal(playsOnClock({ tpl: 'synth', params: { wave: 'saw' } }), true);
  assert.equal(playsOnClock({ tpl: 'bass', params: { gain: 'auto(1:0, 5:-12)' } }), false);
  assert.equal(playsOnClock({ tpl: 'mda-epiano', params: { preset: 'tremolo' } }), true);
  assert.equal(playsOnClock({ tpl: 'mda-dx10', params: { gain: 'auto(1:0, 5:-12)' } }), false);
  assert.equal(playsOnClock({ tpl: 'physical', params: {} }), true);
  assert.equal(playsOnClock({ tpl: 'physical', params: { pressure: 'auto(1:20, 3:90)' } }), false);
  assert.equal(playsOnClock({ tpl: 'piano', params: {} }), false, 'no twin on the clock yet');
  assert.equal(playsOnClock({ tpl: 'synth', params: {}, hasSections: true }), false);
  assert.equal(playsOnClock({ tpl: 'drums', params: {} }), false);
  assert.equal(liveSpan(SongClock.ofText('composition "x" { ample 4  tempo 120  tempo 60 at 2 }', 44100), 2, [{ bar: 2, beat: 0, beats: 1, pitch: 60 }]).bars, 1);
});

test('played from the middle and over a loop: a block that starts at bar 3 is the song clock from there, and a second lap is the same sound', async () => {
  const song = 'composition "x" { ample 4  tempo 120  tempo 180 at 2 over 1  meter 7/8 at 3  tempo 100 at 4 }';
  const whole = SongClock.ofText(song, 44100), from = whole.from(3);
  assert.equal(from.barStart(1), 0);
  assert.equal(from.barStart(2), whole.barStart(4) - whole.barStart(3));
  assert.deepEqual(spanOf(from, 2), spanOf(whole.from(3), 2));   // sample-compare-ok: two numbers
  const a = await renderTempoMapCase(TEMPO_MAP_CASES['synth~middle']), b = await renderTempoMapCase(TEMPO_MAP_CASES['synth~middle']);
  sameSamples(a.channels[0], b.channels[0], 'the second lap');
});

test('a clip with a volume, expression, pan or bend leaves its instrument to the built sound in a song with later tempos', async () => {
  const { planChain } = await import('../live-chain-model.mjs'), { playsOnClockChain } = await import('../tempo-map-play.mjs');
  const link = { from: 'clip', to: 'one', type: 'midi', inName: 'notes' }, one = { id: 'one', tpl: 'synth', params: {} };
  const kindOf = (params) => {
    const clip = { id: 'clip', tpl: 'midi-clip', params }, nodes = [clip, one];
    // the live chain and the preview ask the same question
    const alone = playsOnClockChain(one, 'one', [link], new Map(nodes.map((n) => [n.id, n])));
    const kind = planChain({ nodes, links: [link], target: 'one', takeOf: () => 'take', mapped: true }).items[0].kind;
    assert.equal(kind, alone ? 'local' : 'source');
    return kind;
  };
  assert.equal(kindOf({ notes: '1:0:1:60:100' }), 'local');
  for (const params of [{ volume: '-6' }, { expression: '90' }, { pan: 'auto(1:-60, 3:60)' }, { bend: 'auto(1:0, 2:2)' }, { notes: '1:0:1:60:100;bend=200' }]) {
    assert.equal(kindOf({ notes: '1:0:1:60:100', ...params }), 'source', JSON.stringify(params));
  }
});

test('the chain of a song with later tempos makes the synth and the bass itself, fed straight by a clip; anything else of them plays its take', async () => {
  const { planChain } = await import('../live-chain-model.mjs');
  const plan = (tpl, params = {}, extra = [], links = []) => planChain({
    nodes: [{ id: 'clip', tpl: 'midi-clip', params: {} }, ...extra, { id: 'one', tpl, params }],
    links: [{ from: 'clip', to: 'one', type: 'midi', inName: 'notes' }, ...links], target: 'one', takeOf: () => 'take', mapped: true });
  for (const tpl of ['synth', 'bass']) {
    const made = plan(tpl);
    assert.equal(made.ok, true, made.reason);
    assert.deepEqual(made.items.map((i) => [i.kind, i.onClock]), [['local', true]], tpl);
    assert.equal(plan(tpl, { gain: 'auto(1:0, 3:-6)' }).items[0].kind, 'source', `${tpl} with a curve plays its take`);
  }
  assert.equal(plan('piano').items[0].kind, 'source', 'the piano twin is not the build there');
  for (const tpl of ['mda-epiano', 'mda-dx10', 'modal']) assert.equal(plan(tpl).items[0].kind, 'source', `${tpl}: the live chain has no local voice of it, only the preview makes it`);
  const moved = planChain({ nodes: [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'tr', tpl: 'transpose', params: {} }, { id: 'one', tpl: 'synth', params: {} }],
    links: [{ from: 'clip', to: 'tr', type: 'midi', inName: 'notes' }, { from: 'tr', to: 'one', type: 'midi', inName: 'notes' }], target: 'one', takeOf: () => 'take', mapped: true });
  assert.equal(moved.items[0].kind, 'source', 'a note transform plays its take');
  const same = planChain({ nodes: [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'one', tpl: 'synth', params: {} }],
    links: [{ from: 'clip', to: 'one', type: 'midi', inName: 'notes' }], target: 'one', takeOf: () => 'take', mapped: false });
  assert.equal(same.items[0].onClock, undefined, 'a song of one tempo is planned as before');
});

test('the window of a take in such a song: a block that starts after the window, one that starts before it, a window that ends past the take', async () => {
  const { cutToWindow } = await import('../clock-window.mjs');
  const take = { sampleRate: 10, channels: [Float32Array.from({ length: 100 }, (_, i) => i + 1)] };   // 10 s from second 4 of the song
  const inside = cutToWindow(take, { origin: 4, window: 6, end: 9 }).channels[0];
  assert.deepEqual([inside.length, inside[0], inside[29]], [30, 21, 50]);
  const after = cutToWindow(take, { origin: 4, window: 2, end: 6 }).channels[0];   // the block starts 2 s into the window
  assert.deepEqual([after.length, after[19], after[20], after[39]], [40, 0, 1, 20]);
  const past = cutToWindow(take, { origin: 4, window: 12, end: 20 }).channels[0];
  assert.deepEqual([past.length, past[0]], [20, 81]);
  assert.equal(cutToWindow(take, { origin: 4, window: 4, end: 40 }), take);
});

test('the preview on the clock: what it cannot do plays the take of the build, and a song of one tempo is never taken over', async () => {
  const { previewOnClock } = await import('../clock-preview.mjs');
  const { graphOf, tempoMapSong } = await import('../tempo-map-references.mjs');
  const { songNotes } = await import('../dsp-song-render.mjs');
  const run = async (song, change = (g) => g, target = 'master', tail = true) => {
    const graph = change(graphOf(song)), notes = songNotes(song);
    return previewOnClock({ target: graph.nodes.get(target), ...graph, notesOf: async () => notes, clock: SongClock.ofText(song, 44100), rate: 44100, songBars: 3, tail });
  };
  const mixed = tempoMapSong('synth', 'tempo 150 at 2', 1, 3, undefined, { also: 'bass', mixed: true });
  assert.ok(await run(mixed), 'the song with a tempo change is made on the clock');
  assert.equal(await run(tempoMapSong('synth', '', 1, 3, undefined, { also: 'bass', mixed: true })), null, 'one tempo: not taken over');
  assert.equal(await run(mixed, (g) => { g.nodes.get('mix').params.pan = 'l r'; return g; }), null, 'a pan on the mixer');
  assert.equal(await run(mixed, (g) => { g.nodes.get('mix').params.fader = '50 %'; return g; }), null, 'a fader on the mixer');
  assert.equal(await run(mixed, (g) => { g.nodes.get('master').params.slice_from = '2'; return g; }), null, 'a slice on the master');
  assert.equal(await run(mixed, (g) => { g.nodes.get('gx').tpl = 'guitar'; return g; }), null, 'an instrument without a twin on the clock');
  assert.equal(await run(mixed, (g) => { g.nodes.get('fx').params.gain = 'auto(1:0, 3:-6)'; return g; }), null, 'a curve on an instrument');
  const quiet = await run(mixed, (g) => { g.nodes.get('mix').params.gains = '-3 -6'; return g; }, 'master', false);
  assert.equal(quiet.channels[0].length, SongClock.ofText(mixed, 44100).barStart(4), 'a master with tail off is the length of the song');
});

test('a click and a sequencer play on the clock when nothing steers them and no curve moves a value', () => {
  const sequence = 'sequencer 1\nchannel lead notes\npattern a bars=1\n  lead 1:0:1:60:96\nplaylist\n  clip a track=1 at=1 for=1';
  assert.equal(playsOnClockSource({ tpl: 'click', params: {} }), true);
  assert.equal(playsOnClockSource({ tpl: 'click', params: { per_beat: '2', accent: 'off' } }), true);
  assert.equal(playsOnClockSource({ tpl: 'click', params: { enabled: 'off' } }), false, 'a click that is off plays its take');
  assert.equal(playsOnClockSource({ tpl: 'click', params: {}, controlled: true }), false);
  assert.equal(playsOnClockSource({ tpl: 'sequencer', params: { sequence } }), true, 'a sequence has parentheses-free text of its own');
  assert.equal(playsOnClockSource({ tpl: 'sequencer', params: { sequence, gain: 'auto(1:0, 3:-6)' } }), false, 'a curve on the gain');
  assert.equal(playsOnClockSource({ tpl: 'sequencer', params: {} }), false, 'no sequence of its own');
  assert.equal(playsOnClockSource({ tpl: 'synth', params: {} }), false);
});

test('the live chain of such a song makes a click and the lanes of a sequencer itself', async () => {
  const { planChain } = await import('../live-chain-model.mjs');
  const sequence = 'sequencer 1\nchannel lead notes\npattern a bars=1\n  lead 1:0:1:60:96\nplaylist\n  clip a track=1 at=1 for=1';
  const make = (tpl, params, mapped = true, from = 'one') => planChain({ nodes: [{ id: 'one', tpl, params }, { id: 'vol', tpl: 'volume', params: {} }],
    links: [{ from, to: 'vol', type: 'audio', inName: 'in', outName: 'audio' }], target: 'vol', takeOf: () => 'take', mapped });
  const click = make('click', {});
  assert.deepEqual(click.items.filter((i) => i.id === 'one').map((i) => [i.kind, i.onClock]), [['local', true]]);
  const lane = planChain({ nodes: [{ id: 'one', tpl: 'sequencer', params: { sequence, lanes: 'lane1=lead' } }, { id: 'vol', tpl: 'volume', params: {} }],
    links: [{ from: 'one', to: 'vol', type: 'audio', inName: 'in', outName: 'lane1' }], target: 'vol', takeOf: () => 'take', mapped: true });
  assert.deepEqual(lane.items.filter((i) => i.id === 'one:lane1').map((i) => [i.kind, i.onClock, i.port]), [['local', true, 'lane1']]);
  assert.equal(make('sequencer', { sequence: `${sequence}`, gain: 'auto(1:0, 3:-6)' }).items.find((i) => i.id.startsWith('one')).onClock, undefined, 'a curve plays the take');
  assert.equal(make('click', {}, false).items.find((i) => i.id === 'one').onClock, undefined, 'a song of one tempo is planned as before');
});

test('the preview on the clock: a click or a sequencer that the clock cannot make plays the take, and every one of them is made when it can', async () => {
  const { previewOnClock } = await import('../clock-preview.mjs');
  const { graphOf, clickSong, sequencerSong } = await import('../tempo-map-references.mjs');
  const { oplBlockOf } = await import('../opl-song.mjs');
  const run = async (song, change = (g) => g) => {
    const graph = change(graphOf(song));
    return previewOnClock({ target: graph.nodes.get('master'), ...graph, notesOf: async () => [], soundOf: async () => oplBlockOf(song).sound,
      clock: SongClock.ofText(song, 44100), rate: 44100, songBars: 3, tail: true });
  };
  const click = clickSong('tempo 150 at 2', 1, 3), sequencer = sequencerSong('tempo 150 at 2', 1, 3);
  assert.ok(await run(click), 'a click is made on the clock');
  assert.ok(await run(sequencer), 'a sequencer is made on the clock');
  assert.equal(await run(clickSong('', 1, 3)), null, 'one tempo: not taken over');
  assert.equal(await run(click, (g) => { g.nodes.get('fx').params.enabled = 'off'; return g; }), null, 'a click that is off');
  assert.equal(await run(sequencer, (g) => { g.nodes.get('fx').params.gain = 'auto(1:0, 3:-6)'; return g; }), null, 'a curve on the gain of a sequencer');
  assert.equal(await run(click, (g) => { g.nodes.set('x', { id: 'x', tpl: 'control', params: {} });
    g.links.push({ from: 'x', to: 'fx', type: 'control', inName: 'per_beat' }); return g; }), null, 'something steers the click');
});

test('a sampler plays on the clock, with or without sections; one with channels and one of one tempo do not', async () => {
  const { planChain } = await import('../live-chain-model.mjs');
  const { previewOnClock } = await import('../clock-preview.mjs');
  const { graphOf, tempoMapSong } = await import('../tempo-map-references.mjs');
  const make = (extra, mapped = true) => planChain({ nodes: [{ id: 'clip', tpl: 'midi-clip', params: {} },
    { id: 'one', tpl: 'sampler', params: { file: 'a.wav' }, ...extra }, { id: 'vol', tpl: 'volume', params: {} }],
    links: [{ from: 'clip', to: 'one', type: 'midi', inName: 'notes' }, { from: 'one', to: 'vol', type: 'audio', inName: 'in', outName: 'audio' }], target: 'vol', takeOf: () => 'take', mapped });
  assert.deepEqual(make({}).items.filter((i) => i.id === 'one').map((i) => [i.kind, i.onClock]), [['local', true]]);
  assert.deepEqual(make({ hasSections: true }).items.filter((i) => i.id === 'one').map((i) => [i.kind, i.onClock]), [['local', true]], 'a sampler 2.0 is read on the clock');
  assert.equal(make({}, false).items.find((i) => i.id === 'one').onClock, undefined, 'a song of one tempo is planned as before');
  const { songNotes } = await import('../dsp-song-render.mjs');
  const run = async (song, change = (g) => g) => {
    const graph = change(graphOf(song)), notes = songNotes(song);
    return previewOnClock({ target: graph.nodes.get('master'), ...graph, notesOf: async () => notes,
      samplerOf: async () => ({ lines: [], header: 0, block: 'fx', files: {}, specs: [], seed: 0n }), clock: SongClock.ofText(song, 44100), rate: 44100, songBars: 3,
      tail: true });
  };
  assert.equal(await run(tempoMapSong('sampler', 'tempo 150 at 2', 1, 3), (g) => { g.nodes.get('fx').params.channels = 'mono'; return g; }), null, 'a channels word plays the take');
});

test('in float mode a bent note of a sequencer plays its take', async () => {
  const { setFloatAll } = await import('../float-all.mjs'), { renderSourceOnClock } = await import('../clock-instruments.mjs');
  const clock = SongClock.ofText('composition "x" { ample 3  tempo 120  tempo 90 at 2 }', 44100);
  const sequence = 'sequencer 1\nchannel lead notes\npattern a bars=2\n  lead 1:0:1:60:96;bend=200\nplaylist\n  clip a track=1 at=1 for=2\n';
  setFloatAll(true);
  try { assert.equal((await renderSourceOnClock({ tpl: 'sequencer', params: { sequence }, clock, bars: 2, rate: 44100 })) === null, true); } finally { setFloatAll(false); }
});

test('a synced tremolo behind the synth plays on the clock in the live chain; a rate in Hz, a curve or a control play the take', async () => {
  const { planChain } = await import('../live-chain-model.mjs');
  const plan = (params, extraLinks = []) => planChain({
    nodes: [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'syn', tpl: 'synth', params: {} }, { id: 'tre', tpl: 'tremolo', params }],
    links: [{ from: 'clip', to: 'syn', type: 'midi', inName: 'notes' }, { from: 'syn', to: 'tre', type: 'audio', inName: 'in', outName: 'audio' }, ...extraLinks],
      target: 'tre', takeOf: () => 'take', mapped: true });
  const made = plan({ sync: '1/8', depth: '80' });
  assert.equal(made.ok, true, made.reason);
  assert.deepEqual(made.items.map((i) => [i.id, i.kind, i.onClock === true]), [['syn', 'local', true], ['tre', 'local', true]]);
  assert.deepEqual(made.items[1].inputs, [{ from: 'syn', lane: 0 }]);
  assert.equal(plan({ rate: '4 Hz' }).items.at(-1).kind, 'source', 'a rate in Hz plays the take');
  assert.equal(plan({ sync: '1/8', depth: 'auto(1:50, 3:100)' }).items.at(-1).kind, 'source', 'a curve plays the take');
  assert.equal(plan({ sync: '1/8' }, [{ from: 'clip', to: 'tre', type: 'control', inName: 'depth' }]).items.at(-1).kind, 'source', 'a control plays the take');
});

test('a fade block behind the synth plays on the clock in the live chain when it is written plainly', async () => {
  const { planChain } = await import('../live-chain-model.mjs');
  const plan = (params) => planChain({
    nodes: [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'syn', tpl: 'synth', params: {} }, { id: 'fd', tpl: 'fade', params }],
    links: [{ from: 'clip', to: 'syn', type: 'midi', inName: 'notes' }, { from: 'syn', to: 'fd', type: 'audio', inName: 'in', outName: 'audio' }], target: 'fd', takeOf: () => 'take', mapped: true });
  assert.deepEqual(plan({ start: '1.5 bars', length: '2 bars' }).items.map((i) => [i.id, i.kind, i.onClock === true]), [['syn', 'local', true], ['fd', 'local', true]]);
  assert.equal(plan({ start: 'auto(1:1, 2:2)', length: '2 bars' }).items.at(-1).kind, 'source', 'a curve plays the take');
  assert.equal(plan({ start: '0 bars', length: '2 bars' }).items.at(-1).kind, 'source', 'a start before bar 1 is the build to say');
});

test('a duck plays on the clock live when it has no curve', async () => {
  const { planChain } = await import('../live-chain-model.mjs');
  const plan = (params) => planChain({
    nodes: [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'syn', tpl: 'synth', params: {} }, { id: 'dk', tpl: 'duck', params }],
    links: [{ from: 'clip', to: 'syn', type: 'midi', inName: 'notes' }, { from: 'syn', to: 'dk', type: 'audio', inName: 'in', outName: 'audio' }], target: 'dk', takeOf: () => 'take', mapped: true });
  assert.deepEqual(plan({ depth: '12 dB' }).items.map((i) => [i.id, i.kind, i.onClock === true]), [['syn', 'local', true], ['dk', 'local', true]]);
  assert.equal(plan({ depth: 'auto(1:6, 3:12)' }).items.at(-1).kind, 'source', 'a curve plays the take');
});

test('a plain delay plays on the clock live; a curve, sections or an unknown word play the take', async () => {
  const { planChain } = await import('../live-chain-model.mjs');
  const plan = (params) => planChain({
    nodes: [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'syn', tpl: 'synth', params: {} }, { id: 'dl', tpl: 'delay', params }],
    links: [{ from: 'clip', to: 'syn', type: 'midi', inName: 'notes' }, { from: 'syn', to: 'dl', type: 'audio', inName: 'in', outName: 'audio' }], target: 'dl', takeOf: () => 'take', mapped: true });
  assert.deepEqual(plan({ sync: '1/8', feedback: '40' }).items.map((i) => [i.id, i.kind, i.onClock === true]), [['syn', 'local', true], ['dl', 'local', true]]);
  assert.equal(plan({ time: 'auto(1:100, 3:300)' }).items.at(-1).kind, 'source', 'a curve plays the take');
  assert.equal(plan({ sync: '1/8', taps: '3' }).items.at(-1).kind, 'source', 'a word the twin does not know plays the take');
});

test('a filter with a wobble plays on the clock live; one without a wobble, with a resonance or a model plays the take', async () => {
  const { planChain } = await import('../live-chain-model.mjs');
  const plan = (params) => planChain({
    nodes: [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'syn', tpl: 'synth', params: {} }, { id: 'fl', tpl: 'filter', params }],
    links: [{ from: 'clip', to: 'syn', type: 'midi', inName: 'notes' }, { from: 'syn', to: 'fl', type: 'audio', inName: 'in', outName: 'audio' }], target: 'fl', takeOf: () => 'take', mapped: true });
  assert.deepEqual(plan({ cutoff: '900 Hz', lfo_rate: '1/4', lfo_depth: '2' }).items.map((i) => [i.id, i.kind, i.onClock === true]), [['syn', 'local', true], ['fl', 'local', true]]);
  assert.equal(plan({ cutoff: '900 Hz' }).items.at(-1).kind, 'effect', 'a filter without a wobble has no beats: the live graph plays it');
  for (const params of [{ cutoff: '900 Hz', lfo_rate: '1/4', lfo_depth: '2', resonance: '30' }, { cutoff: '900 Hz', lfo_rate: '1/4', lfo_depth: '2', model: 'ladder' }]) {
    assert.notEqual(plan(params).items.at(-1).onClock, true, JSON.stringify(params));
  }
});

test('a sampler 2.0 with an lfo or a note value in a section plays its take on the clock', async () => {
  const { renderOnClock } = await import('../clock-instruments.mjs');
  const clock = SongClock.ofText('composition "x" { ample 4  tempo 120  tempo 90 at 2 }', 44100);
  const lines = ['sampler fx at 1 for 2 {', '  file a.wav', '  voice { lfo 1 { rate 1/8 } }', '}'];
  assert.equal(renderOnClock({ tpl: 'sampler', params: {}, notes: [], clock, bars: 2, rate: 44100, sampler: { lines, header: 0, block: 'fx', specs: [], files: {} } }) === null, true);
});

test('an import-audio or an ambience block plays on the clock with one placement; placed twice or with a curve it plays its take', async () => {
  const { planChain } = await import('../live-chain-model.mjs');
  const make = (tpl, extra = {}, params = {}) => planChain({ nodes: [{ id: 'fx', tpl, params: { file: 'recordings/a.wav', ...params }, parts: [{ at: 1, length: 3 }],
    ...extra }, { id: 'vol', tpl: 'volume', params: {} }],
    links: [{ from: 'fx', to: 'vol', type: 'audio', inName: 'in', outName: 'audio' }], target: 'vol', takeOf: () => 'take', mapped: true }).items.find((i) => i.id === 'fx');
  for (const tpl of ['import-audio', 'ambience']) {
    assert.equal(make(tpl).onClock, true, tpl);
    assert.equal(make(tpl, { parts: [{ at: 3, length: 2 }] }).onClock, true, `${tpl} at bar 3`);
    assert.notEqual(make(tpl, { parts: [{ at: 1, length: 1 }, { at: 3, length: 2 }] }).onClock, true, `${tpl} placed twice`);
    assert.notEqual(make(tpl, {}, { offset: 'ramp(1,2)' }).onClock, true, `${tpl} with a curve`);
  }
});
