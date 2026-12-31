import test from 'node:test';
import assert from 'node:assert/strict';
import { changedSources, movingMixFader, planChain, tunable, upstreamOf } from '../live-chain-model.mjs';

const node = (id, tpl) => ({ id, tpl, params: {} });
const link = (from, to, inName = 'in') => ({ from, to, type: 'audio', inName });
const takes = { piano: 't1', bass: 't2' };
const takeOf = (id) => takes[id];

test('a chain of effects starts at the built source and lists dependencies first', () => {
  const plan = planChain({ nodes: [node('piano', 'piano'), node('eq1', 'eq'), node('rev', 'reverb')], links: [link('piano', 'eq1'), link('eq1', 'rev')], target: 'rev', takeOf });
  assert.equal(plan.ok, true);
  assert.deepEqual(plan.items.map((i) => i.id), ['piano', 'eq1', 'rev']);
  assert.deepEqual(plan.sources, ['piano']); assert.equal(plan.items[0].take, 't1');
  assert.deepEqual(tunable(plan).map((i) => i.id), ['eq1', 'rev']);
});

test('a mixer sums its lanes and a shared source appears once', () => {
  const nodes = [node('piano', 'piano'), node('bass', 'bass'), node('mix', 'mixer'), node('lim', 'compressor')];
  const links = [link('piano', 'mix', 'in1'), link('bass', 'mix', 'in3'), link('mix', 'lim')];
  const plan = planChain({ nodes, links, target: 'lim', takeOf });
  assert.deepEqual(plan.items.map((i) => i.id), ['piano', 'bass', 'mix', 'lim']);
  assert.deepEqual(plan.items[2].inputs, [{ from: 'piano', lane: 0 }, { from: 'bass', lane: 2 }]);
});

test('a bitcrusher with a curve on bits or downsample and a synth with a detune curve play their built takes', () => {
  const crush = (params) => [node('piano', 'piano'), { id: 'c', tpl: 'bitcrusher', params }];
  const takeWith = (id) => (id === 'c' ? 'tc' : takeOf(id));
  assert.deepEqual(planChain({ nodes: crush({ bits: '6' }), links: [link('piano', 'c')], target: 'c', takeOf: takeWith }).items.map((i) => [i.id, i.kind]), [['piano', 'source'], ['c', 'effect']]);
  assert.deepEqual(planChain({ nodes: crush({ downsample: 'lfo(2, 1, 8)' }), links: [link('piano', 'c')], target: 'c', takeOf: takeWith }).items.map((i) => [i.id, i.kind]), [['c', 'source']]);
  const nodes = [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'lead', tpl: 'synth', params: { detune: 'auto(1:0, 3:20)' } }];
  const plan = planChain({ nodes, links: [{ from: 'clip', to: 'lead', type: 'midi', inName: 'notes' }], target: 'lead', takeOf: (id) => (id === 'lead' ? 'tl' : undefined) });
  assert.deepEqual(plan.items.map((i) => [i.id, i.kind]), [['lead', 'source']]);
});

// #3152: the build turns these three into gains on the take of every instrument; the browser instruments play notes only
test('an instrument whose clip writes a volume, expression or pan plays its built take, also through a midi block', () => {
  const kinds = (tpl, clip, params = {}) => planChain({
    nodes: [{ id: 'clip', tpl: 'midi-clip', params: clip }, { id: 'up', tpl: 'transpose', params: {} }, { id: 'lead', tpl, params }],
    links: [{ from: 'clip', to: 'up', type: 'midi', inName: 'notes' }, { from: 'up', to: 'lead', type: 'midi', inName: 'notes' }],
    target: 'lead',
    takeOf: (id) => (id === 'lead' ? 'tl' : undefined),
  }).items.map((i) => [i.id, i.kind]);
  for (const [tpl, params] of [['synth', {}], ['piano', {}], ['bass', {}], ['guitar', { set: 'a/b' }], ['sampler', { file: 'x.wav' }], ['gm', {}]]) {
    assert.deepEqual(kinds(tpl, {}, params), [['lead', 'local']], `${tpl} without levels`);
    for (const clip of [{ volume: '-6' }, { expression: 'auto(1:0, 2:-12)' }, { pan: '"-35"' }]) {
      assert.deepEqual(kinds(tpl, clip, params), [['lead', 'source']], `${tpl} ${JSON.stringify(clip)}`);
    }
  }
  assert.deepEqual(kinds('piano', { modwheel: '50' }), [['lead', 'local']], 'a piano ignores the wheel in the build too');
  assert.deepEqual(kinds('gm', { modwheel: '50' }), [['lead', 'source']], 'a gm plays it');
});

test('a delay, reverb or distortion with a curve on a value the live graph reads once plays its built take (the curves of RoomCurves, as StreamingEffects)', () => {
  const takeWith = (id) => (id === 'fx' ? 'tfx' : takeOf(id));
  const kinds = (tpl, params) => planChain({ nodes: [node('piano', 'piano'), { id: 'fx', tpl, params }], links: [link('piano', 'fx')], target: 'fx', takeOf: takeWith })
    .items.map((i) => [i.id, i.kind]);
  const curved = { delay: ['time', 'feedback'], reverb: ['size', 'decay'], distortion: ['drive', 'tone', 'level', 'mix'] };
  for (const [tpl, names] of Object.entries(curved)) {
    assert.deepEqual(kinds(tpl, { mix: '40' }), [['piano', 'source'], ['fx', 'effect']], tpl + ' without a curve');
    for (const name of names) {
      for (const curve of ['auto(1:20, 3:90)', 'auto(0s:20, 2s:90)', 'lfo(2, 20, 90)']) {
        for (const word of [{}, { curves: 'follow' }, { curves: 'ample-legacy-v0.3.0' }]) {
          assert.deepEqual(kinds(tpl, { [name]: curve, ...word }), [['fx', 'source']], `${tpl} ${name} ${curve} ${JSON.stringify(word)}`);
        }
      }
    }
  }
  assert.deepEqual(kinds('distortion', { mix: 'fadein(1, 2)' }), [['fx', 'source']]);
});

test('an effect with a curve the live graph does not follow plays its take; the curves it follows run live', () => {
  const takeWith = (id) => (id === 'fx' ? 'tfx' : takeOf(id));
  const kinds = (tpl, params) => planChain({ nodes: [node('piano', 'piano'), { id: 'fx', tpl, params }], links: [link('piano', 'fx')], target: 'fx', takeOf: takeWith })
    .items.map((i) => [i.id, i.kind]);
  const curve = 'auto(1:-12, 3:0)';
  // read once by the graph (a curve is its default there): eq gains, the dynamics, a delay's mix, a chorus
  for (const [tpl, name] of [['eq', 'low'], ['peq', 'band2_gain'], ['compressor', 'threshold'], ['gate', 'threshold'], ['deesser', 'threshold'], ['limiter', 'ceiling'],
    ['delay', 'mix'], ['reverb', 'mix'], ['chorus', 'mix'], ['filter', 'cutoff'], ['volume', 'left_gain']]) {
    assert.deepEqual(kinds(tpl, { [name]: curve }), [['fx', 'source']], `${tpl} ${name}`);
  }
  // followed by the graph itself: a volume's gain and fader (volume-auto.mjs), a pan (live-pan-auto.mjs), a convolution's mix and level
  for (const [tpl, name] of [['volume', 'gain'], ['volume', 'fader'], ['pan', 'pan'], ['convolution', 'mix'], ['convolution', 'level']]) {
    assert.deepEqual(kinds(tpl, { [name]: curve }), [['piano', 'source'], ['fx', 'effect']], `${tpl} ${name}`);
  }
});

test('a bus whose gain follows a curve is summed live; in a song with later tempos its built take plays', () => {
  const bus = (gain) => [node('piano', 'piano'), { id: 'b', tpl: 'bus', params: { gain } }, node('lim', 'compressor')];
  const links = [link('piano', 'b', 'in1'), link('b', 'lim')];
  assert.deepEqual(planChain({ nodes: bus('-6'), links, target: 'lim', takeOf }).items.map((i) => [i.id, i.kind]), [['piano', 'source'], ['b', 'sum'], ['lim', 'effect']]);
  const curved = planChain({ nodes: bus('auto(1:-12, 3:0)'), links, target: 'lim', takeOf: (id) => (id === 'b' ? 'tb' : takeOf(id)) });
  assert.deepEqual(curved.items.map((i) => [i.id, i.kind]), [['piano', 'source'], ['b', 'sum'], ['lim', 'effect']]);
  const mapped = planChain({ nodes: bus('auto(1:-12, 3:0)'), links, target: 'lim', takeOf: (id) => (id === 'b' ? 'tb' : takeOf(id)), mapped: true });
  assert.equal(mapped.items.find((i) => i.id === 'b').kind, 'source');
});

test('unbuilt sources, loops and unconnected effects say why', () => {
  // the short refusal, nothing after it (#2052)
  const sampleKit = { ...node('drums', 'drums'), params: { kit: 'pack:big-rusty' } };   // a kit made of voices plays in the browser; a sample kit needs its take
  assert.equal(planChain({ nodes: [sampleKit, node('d', 'delay')], links: [link('drums', 'd')], target: 'd', takeOf }).reason, 'Build drums first.');
  assert.match(planChain({ nodes: [node('a', 'delay'), node('b', 'delay')], links: [link('a', 'b'), link('b', 'a')], target: 'a', takeOf }).reason, /loop/);
  assert.match(planChain({ nodes: [node('d', 'delay')], links: [], target: 'd', takeOf }).reason, /no sound coming in/);
});

test('a compressor key is built into the chain as a source that drives the detector; other extra inputs are left out with a note; an unsupported effect plays its built take', () => {
  const nodes = [node('piano', 'piano'), node('bass', 'bass'), node('c', 'compressor'), node('pitch', 'pitch'), node('rev', 'reverb')];
  const withKey = planChain({ nodes, links: [link('piano', 'c'), link('bass', 'c', 'key')], target: 'c', takeOf });
  assert.equal(withKey.ok, true); assert.deepEqual(withKey.items.map((i) => i.id), ['piano', 'bass', 'c']); assert.equal(withKey.items[2].key, 'bass'); assert.deepEqual(withKey.items[2].inputs, [{ from: 'piano', lane: 0 }]);
  const gateKey = planChain({ nodes: [node('piano', 'piano'), node('bass', 'bass'), node('g', 'gate')], links: [link('piano', 'g'), link('bass', 'g', 'key')], target: 'g', takeOf });
  assert.equal(gateKey.items.length, 2); assert.match(gateKey.notes[0], /key input/);
  for (const type of ['gate', 'limiter']) {   // from ample 4 on they listen to their key (KeyInput)
    const plan = (songVersion, params = {}) => planChain({ nodes: [node('piano', 'piano'), node('bass', 'bass'), { ...node('g', type), params }],
      links: [link('piano', 'g'), link('bass', 'g', 'key')], target: 'g', takeOf, songVersion });
    assert.equal(plan(4).items.at(-1).key, 'bass', type);
    assert.equal(plan(3).items.at(-1).key, undefined, type);
    assert.equal(plan(4, { 'key-input': 'ample-legacy-v0.3.2' }).items.at(-1).key, undefined, type);
  }
  assert.match(planChain({ nodes: [node('piano', 'piano'), node('c', 'compressor')], links: [link('piano', 'c'), link('c', 'c', 'key')], target: 'c', takeOf }).reason, /loop/);
  const planned = planChain({ nodes, links: [link('pitch', 'rev')], target: 'rev', takeOf: (id) => (id === 'pitch' ? 't9' : null) });
  assert.deepEqual(planned.items.map((i) => i.kind), ['source', 'effect']);
});

test('built-in drums, a sampler with its notes and buffer operations on a source are made in the browser', () => {
  const nodes = [
    { id: 'beat', tpl: 'drums', params: { kit: 'builtin' } }, { id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'up', tpl: 'transpose', params: {} },
    { id: 'keys', tpl: 'sampler', params: { file: 'a.wav' } }, { id: 'rev', tpl: 'reverse', params: {} }, { id: 'room', tpl: 'reverb', params: {} }, { id: 'mix', tpl: 'mixer', params: {} },
  ];
  const links = [{ from: 'clip', to: 'up', type: 'midi', inName: 'notes' }, { from: 'up', to: 'keys', type: 'midi', inName: 'notes' }, { from: 'keys', to: 'rev', ...link('keys', 'rev') }, { from: 'rev', to: 'room', ...link('rev', 'room') },
    { from: 'beat', to: 'mix', ...link('beat', 'mix', 'in1') }, { from: 'room', to: 'mix', ...link('room', 'mix', 'in2') }];
  const plan = planChain({ nodes, links, target: 'mix', takeOf: () => null });
  assert.equal(plan.ok, true);
  assert.deepEqual(plan.items.map((i) => `${i.id}:${i.kind}`), ['beat:local', 'keys:local', 'rev:local', 'room:effect', 'mix:sum']);
  assert.deepEqual(plan.items[1].midi, { clip: 'clip', transforms: [{ id: 'up', tpl: 'transpose' }] });
  assert.deepEqual(tunable(plan).map((i) => i.id), ['room', 'mix']);
  // a sample kit plays the built take instead; an operation after an effect is made in the browser from the sound before it (issue 73)
  const kit = planChain({ nodes: [{ id: 'beat', tpl: 'drums', params: { kit: 'kit/tape' } }], links: [], target: 'beat', takeOf: () => 't' });
  assert.equal(kit.items[0].kind, 'source');
  // the old kit and the kits made of voices are made in the browser; a sample kit or a pack is the server's
  const kind = (params) => planChain({ nodes: [{ id: 'beat', tpl: 'drums', params }], links: [], target: 'beat', takeOf: () => 't' }).items[0].kind;
  const voiceKits = [{}, { kit: 'ample-circuit' }, { kit: '808' }, { kit: 'chip' }, { kit: 'ample-legacy-v0.1.32' }, { kit: 'builtin' }];
  for (const params of voiceKits) assert.equal(kind(params), 'local', JSON.stringify(params));
  for (const params of [{ kit: 'pack:big-rusty' }, { kit: 'samples/mykit' }]) assert.equal(kind(params), 'source', JSON.stringify(params));
  const afterEffect = planChain({ nodes: [{ id: 'src', tpl: 'piano', params: {} }, { id: 'e', tpl: 'eq', params: {} }, { id: 'c', tpl: 'cut', params: {} }], links: [link('src', 'e'), link('e', 'c')], target: 'c', takeOf: (id) => (id === 'c' ? 'tc' : 'ts') });
  assert.deepEqual(afterEffect.items.map((i) => `${i.id}:${i.kind}`), ['src:source', 'e:effect', 'c:local']);   // no take of the cut is needed
});

test('click, join, crossfade and splitter are made in the browser (plan 2.5)', () => {
  const nodes = [node('piano', 'piano'), node('bass', 'bass'), node('tick', 'click'), node('j', 'join'), node('x', 'crossfade'), node('s', 'splitter'), node('d', 'delay'), node('r', 'reverb')];
  const joined = planChain({ nodes, links: [link('piano', 'j', 'in1'), link('bass', 'j', 'in3'), link('j', 'd')], target: 'd', takeOf });
  assert.equal(joined.ok, true);
  assert.deepEqual(joined.items.map((i) => [i.id, i.kind, i.tpl]), [['piano', 'source', 'piano'], ['bass', 'source', 'bass'], ['j', 'local', 'join'], ['d', 'effect', 'delay']]);
  assert.deepEqual(joined.items[2].inputs, [{ from: 'piano', lane: 0 }, { from: 'bass', lane: 2 }]);
  const crossed = planChain({ nodes, links: [link('bass', 'x', 'b'), link('piano', 'x', 'a'), link('x', 'd')], target: 'd', takeOf });
  assert.deepEqual(crossed.items.find((i) => i.id === 'x').inputs.sort((a, b) => a.lane - b.lane), [{ from: 'piano', lane: 0 }, { from: 'bass', lane: 1 }]);
  const split = planChain({ nodes, links: [link('piano', 's', 'in'), { ...link('s', 'd'), outName: 'right' }, { ...link('s', 'r'), outName: 'left' }, link('d', 'r')], target: 'r', takeOf });
  assert.equal(split.ok, true);
  assert.deepEqual(split.items.filter((i) => i.tpl === 'splitter').map((i) => [i.id, i.base, i.port]).sort(), [['s:left', 's', 'left'], ['s:right', 's', 'right']]);
  assert.deepEqual(planChain({ nodes, links: [link('tick', 'd')], target: 'd', takeOf }).items.map((i) => [i.id, i.kind]), [['tick', 'local'], ['d', 'effect']]);
  // after an effect these blocks are made from the rendered sound before them, not from a built take
  const after = planChain({ nodes, links: [link('piano', 'd'), link('d', 'j', 'in1'), link('j', 'r')], target: 'r', takeOf: (id) => (id === 'j' ? 'tj' : takes[id]) });
  assert.deepEqual(after.items.map((i) => [i.id, i.kind]), [['piano', 'source'], ['d', 'effect'], ['j', 'local'], ['r', 'effect']]);
  assert.match(planChain({ nodes: [node('imp', 'import-audio'), node('d', 'delay')], links: [link('imp', 'd')], target: 'd', takeOf }).reason, /Build imp first/);   // no file: the built take or nothing
});

test('a send has two outputs in the chain: through and send (plan 2.6)', () => {
  const nodes = [node('piano', 'piano'), node('bass', 'bass'), node('snd', 'send'), node('d', 'delay'), node('mix', 'mixer')];
  const links = [link('piano', 'snd', 'in1'), link('bass', 'snd', 'in2'), { ...link('snd', 'd'), outName: 'send' }, { ...link('snd', 'mix', 'in1'), outName: 'through' }, link('d', 'mix', 'in2')];
  const plan = planChain({ nodes, links, target: 'mix', takeOf });
  assert.equal(plan.ok, true);
  assert.deepEqual(plan.items.map((i) => i.id), ['piano', 'bass', 'snd', 'd', 'mix']);   // the send is planned once
  assert.deepEqual(plan.items.find((i) => i.id === 'd').inputs, [{ from: 'snd:send', lane: 0 }]);
  assert.deepEqual(plan.items.find((i) => i.id === 'mix').inputs, [{ from: 'snd', lane: 0 }, { from: 'd', lane: 1 }]);
});

test('synth, piano, bass and guitar that play a midi clip are made in the browser; humanize or a missing clip use the built take (plan 3.4, 3.5)', () => {
  const nodes = [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'lead', tpl: 'synth', params: {} }, { id: 'keys', tpl: 'piano', params: { humanize: '10' } }, { id: 'low', tpl: 'bass', params: {} }, { id: 'loose', tpl: 'synth', params: {} }, { id: 'room', tpl: 'reverb', params: {} }];
  const notes = (to) => ({ from: 'clip', to, type: 'midi', inName: 'notes' });
  const lead = planChain({ nodes, links: [notes('lead'), link('lead', 'room')], target: 'room', takeOf });
  assert.deepEqual(lead.items.map((i) => [i.id, i.kind, i.voice || '']), [['lead', 'local', 'synth'], ['room', 'effect', '']]);
  assert.deepEqual(lead.items[0].midi, { clip: 'clip', transforms: [] });
  assert.match(planChain({ nodes, links: [notes('keys'), link('keys', 'room')], target: 'room', takeOf }).reason, /Build keys first/);   // humanize: the server's render
  assert.equal(planChain({ nodes, links: [notes('low'), link('low', 'room')], target: 'room', takeOf }).items[0].voice, 'bass');
  assert.match(planChain({ nodes, links: [link('loose', 'room')], target: 'room', takeOf }).reason, /Build loose first/);   // no clip feeds it
});

test('a convolution block is an effect of the chain (its impulse is loaded by the chain)', () => {
  const plan = planChain({ nodes: [node('piano', 'piano'), node('room', 'convolution')], links: [link('piano', 'room')], target: 'room', takeOf });
  assert.equal(plan.ok, true); assert.deepEqual(plan.items.map((i) => i.kind), ['source', 'effect']);
});

test('an inline sequencer is made in the browser, one item per used output; a file or other voices use the built take (plan 3.6)', () => {
  const seq = 'sequencer 1\nchannel lead notes wave=square\nchannel bass bass wave=saw\npattern p bars=1\n  lead 1:0:1:60:96\n  bass 1:0:2:36:90\nplaylist\n  clip p track=1 at=1 for=1\n';
  const nodes = [{ id: 'sq', tpl: 'sequencer', params: { sequence: seq, lanes: 'lane1=lead lane2=bass' } }, { id: 'room', tpl: 'reverb', params: {} }, { id: 'mix', tpl: 'mixer', params: {} }];
  const plan = planChain({ nodes, links: [{ ...link('sq', 'room'), outName: 'lane2' }, { ...link('sq', 'mix', 'in1'), outName: 'lane1' }, link('room', 'mix', 'in2')], target: 'mix', takeOf });
  assert.equal(plan.ok, true);
  assert.deepEqual(plan.items.filter((i) => i.tpl === 'sequencer').map((i) => [i.id, i.base, i.port]).sort(), [['sq:lane1', 'sq', 'lane1'], ['sq:lane2', 'sq', 'lane2']]);
  const fileOnly = [{ id: 'sq', tpl: 'sequencer', params: { file: 'sequences/a.seq' } }, nodes[1]];
  assert.match(planChain({ nodes: fileOnly, links: [link('sq', 'room')], target: 'room', takeOf }).reason, /Build sq first/);
});

test('a vocoder with a voice and a carrier is made in the browser (plan 4.5)', () => {
  const nodes = [node('piano', 'piano'), node('bass', 'bass'), node('v', 'vocoder'), node('room', 'reverb')];
  const plan = planChain({ nodes, links: [link('piano', 'v', 'modulator'), link('bass', 'v', 'carrier'), link('v', 'room')], target: 'room', takeOf });
  assert.equal(plan.ok, true);
  assert.deepEqual(plan.items.find((i) => i.id === 'v').inputs, [{ from: 'piano', lane: 0 }, { from: 'bass', lane: 1 }]);
  assert.equal(plan.items.find((i) => i.id === 'v').kind, 'local');
});

test('a lane of a built sequencer plays its own audio of the take (role), not the mix of all lanes', () => {
  const nodes = [{ id: 'score', tpl: 'sequencer', params: { file: 'a.ampleseq' } }, node('vol', 'volume')];
  const plan = planChain({ nodes, links: [{ from: 'score', to: 'vol', type: 'audio', inName: 'in', outName: 'lane2' }], target: 'vol', takeOf: (id) => (id === 'score' ? 'ts' : null) });
  assert.equal(plan.ok, true);
  assert.equal(plan.items[0].id, 'score:lane2'); assert.equal(plan.items[0].take, 'ts'); assert.equal(plan.items[0].role, 'lane2');
  const mix = planChain({ nodes, links: [link('score', 'vol')], target: 'vol', takeOf: (id) => (id === 'score' ? 'ts' : null) });
  assert.equal(mix.items[0].role, undefined);
});

test('a Meter between an effect and the master does not interrupt the chain: the plan looks through it (issue 75)', () => {
  const nodes = [node('click', 'click'), node('eq1', 'eq'), node('m', 'meter'), node('master', 'master')];
  const links = [link('click', 'eq1'), link('eq1', 'm', 'audio'), link('m', 'master', 'mix')];
  const plan = planChain({ nodes, links, target: 'master', takeOf: () => undefined });
  assert.equal(plan.ok, true, plan.reason);
  assert.deepEqual(plan.items.map((i) => i.id), ['click', 'eq1', 'master']);
  assert.deepEqual(plan.items.at(-1).inputs, [{ from: 'eq1', lane: 0 }]);
  assert.deepEqual(plan.sources, ['click']);
  assert.ok(!plan.items.some((i) => i.id === 'm'), 'the Meter is not an item of the audio graph');
});

test('the plan is the same with and without the Meter', () => {
  const base = [node('click', 'click'), node('eq1', 'eq'), node('master', 'master')];
  const without = planChain({ nodes: base, links: [link('click', 'eq1'), link('eq1', 'master', 'mix')], target: 'master', takeOf: () => undefined });
  const withMeter = planChain({
    nodes: [...base, node('m', 'meter')], links: [link('click', 'eq1'), link('eq1', 'm', 'audio'), link('m', 'master', 'mix')], target: 'master', takeOf: () => undefined,
  });
  assert.deepEqual(withMeter.items, without.items);
});

test('two Meters in a row are both looked through, and a Meter after a source needs no take of its own', () => {
  const nodes = [node('click', 'click'), node('m1', 'meter'), node('m2', 'meter'), node('d', 'delay')];
  const links = [link('click', 'm1', 'in'), link('m1', 'm2', 'in'), link('m2', 'd')];
  const plan = planChain({ nodes, links, target: 'd', takeOf: () => undefined });
  assert.equal(plan.ok, true, plan.reason);
  assert.deepEqual(plan.items.map((i) => i.id), ['click', 'd']);
});

test('starting the chain at a Meter starts it at the block in front of the Meter', () => {
  const nodes = [node('click', 'click'), node('eq1', 'eq'), node('m', 'meter')];
  const plan = planChain({ nodes, links: [link('click', 'eq1'), link('eq1', 'm', 'audio')], target: 'm', takeOf: () => undefined });
  assert.equal(plan.ok, true, plan.reason);
  assert.equal(plan.output, 'eq1');
  assert.deepEqual(plan.items.map((i) => i.id), ['click', 'eq1']);
});

test('a local buffer block after a Meter that follows an effect works on the sound of that effect, as it does without the Meter', () => {
  const nodes = [node('click', 'click'), node('eq1', 'eq'), node('m', 'meter'), node('norm', 'normalize'), node('master', 'master')];
  const links = [link('click', 'eq1'), link('eq1', 'm', 'audio'), link('m', 'norm', 'in'), link('norm', 'master', 'mix')];
  const plan = planChain({ nodes, links, target: 'master', takeOf: (id) => (id === 'norm' ? 'tnorm' : undefined) });
  assert.equal(plan.ok, true, plan.reason);
  assert.equal(plan.items.find((i) => i.id === 'norm').kind, 'local');
});

test('a buffer block after an effect and a mixer names the effects and mixers before it and the sounds at the edge (issue 73)', () => {
  const nodes = [node('a', 'click'), node('b', 'click'), node('eq1', 'eq'), node('mix', 'mixer'), node('norm', 'normalize'), node('rev', 'reverb'), node('master', 'master')];
  const links = [link('a', 'eq1'), link('eq1', 'mix', 'in1'), link('b', 'mix', 'in2'), link('mix', 'norm'), link('norm', 'rev'), link('rev', 'master', 'mix')];
  const plan = planChain({ nodes, links, target: 'master', takeOf: () => null });
  assert.equal(plan.ok, true, plan.reason);
  const norm = plan.items.find((i) => i.id === 'norm');
  assert.equal(norm.kind, 'local');
  const before = upstreamOf(plan, norm.inputs);
  assert.deepEqual(before.chain.map((i) => i.id), ['eq1', 'mix']);   // dependencies first
  assert.deepEqual(before.leaves.sort(), ['a', 'b']);
  assert.deepEqual(upstreamOf(plan, [{ from: 'a' }]), { chain: [], leaves: ['a'] });   // a source has nothing before it
});

test('an Autotune without a Melody input is made in the browser, with one it plays its built take (issues 78 and 81)', () => {
  const nodes = [node('voice', 'import-audio'), node('tune', 'autotune'), node('master', 'master')];
  nodes[0].params = { file: 'voice.wav' };
  const links = [link('voice', 'tune'), link('tune', 'master', 'mix')];
  const free = planChain({ nodes, links, target: 'master', takeOf: () => null });
  assert.equal(free.ok, true, free.reason);
  assert.equal(free.items.find((i) => i.id === 'tune').kind, 'local');
  const melody = { from: 'clip', to: 'tune', type: 'midi', inName: 'target' };
  const guided = planChain({ nodes: [...nodes, node('clip', 'midi-clip')], links: [...links, melody], target: 'master', takeOf: (id) => (id === 'tune' ? 'tt' : undefined) });
  assert.equal(guided.items.find((i) => i.id === 'tune').kind, 'source');
});

test('a rebuilt source is the same graph with another take, so it can be put in without starting the chain again (issue 275)', () => {
  const nodes = [node('piano', 'piano'), node('eq1', 'eq'), node('rev', 'reverb')];
  const links = [link('piano', 'eq1'), link('eq1', 'rev')];
  const first = planChain({ nodes, links, target: 'rev', takeOf: () => 'take-1' });
  const rebuilt = planChain({ nodes, links, target: 'rev', takeOf: () => 'take-2' });
  assert.deepEqual(changedSources(first, rebuilt).map((i) => [i.id, i.take]), [['piano', 'take-2']]);
  assert.deepEqual(changedSources(first, first), []);
  // another graph (a block was added) is a restart, not an adoption
  const more = planChain({ nodes: [...nodes, node('d', 'delay')], links: [...links, link('rev', 'd')], target: 'd', takeOf: () => 'take-2' });
  assert.equal(changedSources(first, more), null);
});

test('a processed loop seam is a chain: body and region are two sounds of one file, the seam goes through an effect, and a region merge adds them (issue 79)', () => {
  const nodes = [{ id: 'loop', tpl: 'import-audio', params: { file: 'loop.wav' } }, node('duck', 'duck'), node('merge', 'region-merge'), node('out', 'master')];
  const links = [
    { from: 'loop', to: 'duck', type: 'region', inName: 'region_in', outName: 'loop-region' },
    { from: 'loop', to: 'merge', type: 'audio', inName: 'body', outName: 'body' },
    { from: 'duck', to: 'merge', type: 'region', inName: 'region', outName: 'region' },
    { from: 'merge', to: 'out', type: 'audio', inName: 'mix', outName: 'audio' },
  ];
  const plan = planChain({ nodes, links, target: 'out', takeOf });
  assert.equal(plan.ok, true, plan.reason);
  assert.deepEqual(plan.items.map((i) => i.id), ['loop:body', 'loop:region', 'duck', 'merge', 'out']);
  assert.deepEqual(plan.items[1], { id: 'loop:region', kind: 'local', tpl: 'import-audio', inputs: [], base: 'loop', port: 'region' });
  assert.equal(plan.items[0].port, 'body');
  assert.deepEqual(plan.items[2].inputs, [{ from: 'loop:region', lane: 0 }]);   // the region goes through the effect as the sound it is
  assert.deepEqual(plan.items[3].inputs, [{ from: 'loop:body', lane: 0 }, { from: 'duck', lane: 1 }]);   // body on lane 0, the region on lane 1
  assert.deepEqual(upstreamOf(plan, [{ from: 'merge' }]).leaves.sort(), ['loop:body', 'loop:region']);
});

test('the seam alone can be merged, and a loop without a file of the project has no ports to hear', () => {
  const nodes = [{ id: 'loop', tpl: 'import-audio', params: { file: 'loop.wav' } }, node('merge', 'region-merge')];
  const alone = planChain({ nodes, links: [{ from: 'loop', to: 'merge', type: 'region', inName: 'region', outName: 'loop-region' }], target: 'merge', takeOf });
  assert.equal(alone.ok, true, alone.reason);
  assert.deepEqual(alone.items.at(-1).inputs, [{ from: 'loop:region', lane: 1 }]);
  const empty = planChain({ nodes: [{ id: 'loop', tpl: 'import-audio', params: {} }, node('merge', 'region-merge')], links: [{ from: 'loop', to: 'merge', type: 'region', inName: 'region', outName: 'loop-region' }], target: 'merge', takeOf });
  assert.match(empty.reason, /no file the browser can read/);
});

test('the plain audio of a loop is still one sound under its own id', () => {
  const plan = planChain({ nodes: [{ id: 'loop', tpl: 'import-audio', params: { file: 'loop.wav' } }, node('eq1', 'eq')], links: [{ from: 'loop', to: 'eq1', type: 'audio', inName: 'in', outName: 'audio' }], target: 'eq1', takeOf });
  assert.deepEqual(plan.items[0], { id: 'loop', kind: 'local', tpl: 'import-audio', inputs: [] });
});

test('effects chained by their render ports work on one sound: eq -> pan -> bus -> reverb -> master of a chamber song', () => {
  const nodes = [{ id: 'score', tpl: 'sequencer', params: {} }, node('tone', 'eq'), node('seat', 'pan'), node('ens', 'bus'), node('chamber', 'reverb'), node('master', 'master')];
  const links = [
    { from: 'score', to: 'tone', type: 'audio', inName: 'in', outName: 'lane1' },
    { from: 'tone', to: 'seat', type: 'render', inName: 'render', outName: 'render' },
    { from: 'seat', to: 'ens', type: 'audio', inName: 'in1', outName: 'audio' },
    { from: 'ens', to: 'chamber', type: 'audio', inName: 'in', outName: 'audio' },
    { from: 'chamber', to: 'master', type: 'audio', inName: 'mix', outName: 'audio' },
  ];
  const plan = planChain({ nodes, links, target: 'master', takeOf: (id) => (id === 'score' ? 't1' : null) });
  assert.equal(plan.ok, true, plan.reason);
  const order = plan.items.map((i) => i.id);
  assert.ok(order.indexOf('tone') < order.indexOf('seat') && order.indexOf('seat') < order.indexOf('ens'), order.join(' '));
  assert.deepEqual(plan.items.find((i) => i.id === 'seat').inputs, [{ from: 'tone', lane: 0 }]);
});

test('a compressor with mode nectar, reduction db or a knee plays its built take; a plain or switched-off one runs live', () => {
  const chain = (params) => planChain({
    nodes: [node('piano', 'piano'), { id: 'c', tpl: 'compressor', params }, node('rev', 'reverb')],
    links: [link('piano', 'c'), link('c', 'rev')], target: 'rev', takeOf: (id) => (id === 'c' ? 'tc' : takes[id]),
  }).items.map((i) => `${i.id}:${i.kind}`);
  for (const law of [{ mode: 'nectar' }, { reduction: 'db' }, { knee: '6 dB' }, { mode: '"nectar"', knee: '0 dB' }]) {
    assert.deepEqual(chain(law), ['c:source', 'rev:effect'], JSON.stringify(law));
  }
  for (const plain of [{}, { knee: '0 dB' }, { mode: 'standard' }, { mode: 'nectar', enabled: 'off' }]) {
    assert.deepEqual(chain(plain), ['piano:source', 'c:effect', 'rev:effect'], JSON.stringify(plain));
  }
});

test('a filter 2.0 (a written model) plays live, with a curve from its built take', () => {
  const nodes = [node('piano', 'piano'), { id: 'f', tpl: 'filter', params: { model: 'ladder', type: 'lowpass', cutoff: '700 Hz' } },
    { id: 'q', tpl: 'filter', params: { model: '"clean"', type: 'formant', vowel: 'lfo(0..4, 1/1)' } }, { id: 'old', tpl: 'filter', params: { type: 'lowpass', model: '' } }];
  const take = (id) => ({ piano: 't1', f: 'tf', q: 'tq' })[id];
  assert.deepEqual(planChain({ nodes, links: [link('piano', 'q')], target: 'q', takeOf: take }).items.map((i) => [i.id, i.kind, i.take]), [['q', 'source', 'tq']]);
  assert.match(planChain({ nodes, links: [link('piano', 'q')], target: 'q', takeOf: (x) => (x === 'q' ? null : take(x)) }).reason, /Build q first/);
  for (const id of ['f', 'old']) {
    assert.deepEqual(planChain({ nodes, links: [link('piano', id)], target: id, takeOf: take }).items.map((i) => [i.id, i.kind, i.tpl]), [['piano', 'source', 'piano'], [id, 'effect', 'filter']], id);
  }
});

test('a sampler 2.0 plays its built take in Fuse, a synth 2.0 its 2.0 twin, never the 1.x voice; without a take the sampler asks for a build', async () => {
  const { chainNodes } = await import('../live-chain-model.mjs');
  // the nodes as flat() gives them in the app (graph.js): the planner must see hasSections through chainNodes
  const flatNodes = [
    { id: 'clip', tpl: 'midi-clip', title: 'clip', params: {}, hasSections: false },
    { id: 'lead', tpl: 'synth', title: 'lead', params: {}, hasSections: true },
    { id: 'chop', tpl: 'sampler', title: 'chop', params: { file: 'a.wav' }, hasSections: true },
    { id: 'old', tpl: 'synth', title: 'old', params: {}, hasSections: false },
    { id: 'keys', tpl: 'sampler', title: 'keys', params: { file: 'a.wav' }, hasSections: false },
    { id: 'echo', tpl: 'delay', title: 'echo', params: {}, hasSections: true },
    { id: 'room', tpl: 'reverb', title: 'room', params: {}, hasSections: false },
  ];
  const nodes = chainNodes(flatNodes);
  const notes = (to) => ({ from: 'clip', to, type: 'midi', inName: 'notes' });
  const built = { lead: 'tl', chop: 'tc', echo: 'te' };
  const plan = (id, take = (x) => built[x]) => planChain({ nodes, links: [notes(id), link(id, 'room')], target: 'room', takeOf: take });
  // plan instrument-depth ID15: the synth 2.0 is made in the browser by the twin of the 2.0 engine (voice synth2), with or without a take
  // it carries its take, which plays where the twin refuses (review P2-1)
  assert.deepEqual(plan('lead').items[0], { id: 'lead', kind: 'local', tpl: 'synth', inputs: [], midi: { clip: 'clip', transforms: [] }, voice: 'synth2', take: 'tl' });
  assert.equal(plan('lead', () => null).items[0].voice, 'synth2');
  assert.equal('take' in plan('lead', () => null).items[0], false);
  for (const id of ['chop']) {
    assert.deepEqual(plan(id).items.map((i) => [i.id, i.kind, i.take || '', i.voice || '']), [[id, 'source', built[id], ''], ['room', 'effect', '', '']], id);
    const unbuilt = plan(id, () => null);
    assert.equal(unbuilt.ok, false); assert.match(unbuilt.reason, new RegExp(`Build ${id} first`));
  }
  // the 1.x blocks (no sections) are still made in the browser
  assert.deepEqual(plan('old').items[0], { id: 'old', kind: 'local', tpl: 'synth', inputs: [], midi: { clip: 'clip', transforms: [] }, voice: 'synth' });
  assert.equal(plan('keys').items[0].kind, 'local');
  // an effect 2.0 from flat() also plays its take (its 1.x live graph is not its sound)
  const echo = planChain({ nodes, links: [link('old', 'echo'), notes('old')], target: 'echo', takeOf: (x) => built[x] });
  assert.deepEqual(echo.items.map((i) => [i.id, i.kind]), [['echo', 'source']]);
});

test('the app hands the planner the nodes through chainNodes, so hasSections and the Freeverb knobs reach it', async () => {
  const { readFileSync } = await import('node:fs');
  const text = readFileSync(new URL('../../app/live-chain.js', import.meta.url), 'utf8');
  const calls = text.match(/planChain\(\{ nodes: .*?, links:/g) || [];
  assert.ok(calls.length >= 2);
  for (const call of calls) assert.match(call, /nodes: (chainNodes\(flat\(\)\.nodes, onlyVoiceSections, ensembleOf, freeverbOf, kcityOf\)|chainNodesNow\(\))/);
});

test('drums with a section other than voice play their built take in Fuse; voice sections stay local (reviewer P3)', async () => {
  const { chainNodes } = await import('../live-chain-model.mjs');
  const flatNodes = [
    { id: 'kit', tpl: 'drums', title: 'kit', params: { kit: 'builtin' }, hasSections: true },
    { id: 'voiced', tpl: 'drums', title: 'voiced', params: { kit: 'builtin' }, hasSections: true },
    { id: 'room', tpl: 'reverb', title: 'room', params: {}, hasSections: false },
  ];
  // kit has a section other than voice (the app asks onlyVoiceSections); voiced has voice sections only
  const nodes = chainNodes(flatNodes, (name) => name !== 'kit');
  const plan = (id, take) => planChain({ nodes, links: [link(id, 'room')], target: 'room', takeOf: take });
  assert.deepEqual(plan('kit', () => 'tk').items.map((i) => [i.id, i.kind, i.take || '']), [['kit', 'source', 'tk'], ['room', 'effect', '']]);
  const unbuilt = plan('kit', () => null);
  assert.equal(unbuilt.ok, false); assert.match(unbuilt.reason, /Build kit first/);
  assert.equal(plan('voiced', () => null).items[0].kind, 'local');
});

test('a volume whose fader follows a control or an expression says it is not heard in the Fuse chain', () => {
  const vol = { ...node('vol', 'volume'), params: { fader: '100 %' } }, ctl = node('c1', 'curve');
  const wired = planChain({ nodes: [node('piano', 'piano'), vol, ctl], links: [link('piano', 'vol'), { from: 'c1', to: 'vol', type: 'control', inName: 'fader' }], target: 'vol', takeOf });
  assert.equal(wired.ok, true); assert.match(wired.notes.join('\n'), /vol: the control on fader is not heard/);
  const expressed = planChain({ nodes: [node('piano', 'piano'), { ...vol, params: { fader: 'c1.out * 0.5' } }], links: [link('piano', 'vol')], target: 'vol', takeOf });
  assert.match(expressed.notes.join('\n'), /fader is not heard/);
  const plain = planChain({ nodes: [node('piano', 'piano'), vol], links: [link('piano', 'vol')], target: 'vol', takeOf });
  assert.equal(plain.notes.some((n) => /fader/.test(n)), false);
});

test('a mixer with a control on the level or pan of one input plays its take: by an expression and by a cable', () => {
  const mix = (params = {}) => ({ id: 'mix', tpl: 'mixer', params }), links = [link('piano', 'mix', 'in1')], wire = { from: 'c1', to: 'mix', type: 'control', inName: 'gain1' };
  assert.equal(movingMixFader(mix(), 'mix', links), false);
  assert.equal(movingMixFader(mix({ gain1: 'auto(1:0, 3:-6)' }), 'mix', links), false);   // a curve is played by the graph
  assert.equal(movingMixFader(mix({ pan1: 'c1.level * 20' }), 'mix', links), true);
  assert.equal(movingMixFader(mix(), 'mix', [...links, wire]), true);
  assert.equal(movingMixFader(mix(), 'mix', [...links, { ...wire, disabled: true }]), false);
  assert.equal(movingMixFader({ id: 'mix', tpl: 'send', params: { level1: '-30 * c1.level' } }, 'mix', links), true);
});

test('the live chain makes a synth 2.0 with the twin of the 2.0 engine, the one of the "Build and play preview" (ID15)', async () => {
  const { readFileSync } = await import('node:fs');
  const text = readFileSync(new URL('../../app/live-local.js', import.meta.url), 'utf8');
  assert.match(text, /if \(item\.voice === 'synth2'\) return bent\(await synthTwoAudio\(/);   // bent: a bend of the notes goes over the sound of the twin
  assert.match(text, /async function synthTwoAudio\([^)]*\) \{[\s\S]*?await previewSynth2\(\{/);
});

// issue 2480/#2566: an effect with at/for after a mixer plays only its own bars from ample 3 (EffectWindow): a live effect carries the window, a built one is refused
test('an effect with at/for after a mixer carries its window from ample 3, and plays as before in ample 2 and with the old word', () => {
  const fx = (extra = {}) => ({ id: 'fx', tpl: 'volume', params: {}, parts: [{ at: 5, length: 2 }], ...extra });
  const nodes = (fxNode) => [node('piano', 'piano'), { id: 'mix', tpl: 'mixer', params: {} }, fxNode];
  const links = [link('piano', 'mix', 'in1'), link('mix', 'fx')];
  const plan = (fxNode, songVersion) => planChain({ nodes: nodes(fxNode), links, target: 'fx', takeOf, songVersion });
  const spanOf = (p) => p.items.find((i) => i.id === 'fx')?.span;
  assert.deepEqual(spanOf(plan(fx(), 3)), { first: 5, end: 7 });
  assert.deepEqual(spanOf(plan(fx({ parts: [{ at: 3, length: 1 }, { at: 7, length: 1 }] }), 3)), { first: 3, end: 8 });   // one span, the gap included
  assert.equal(spanOf(plan(fx(), 2)), undefined);   // ample 2: the whole input, as before
  assert.equal(spanOf(plan(fx({ params: { crop: 'ample-legacy-v0.2.2' } }), 3)), undefined);
  assert.deepEqual(spanOf(plan(fx({ params: { crop: 'own' } }), 2)), { first: 5, end: 7 });   // the word wins over the version
  assert.equal(spanOf(plan(fx({ parts: [] }), 3)), undefined);   // no placement: no window
  // an effect the browser plays from its built take cannot be placed at its bar: refused with a reason
  const built = plan(fx({ tpl: 'reverse' }), 3);
  assert.equal(built.ok, false);
  assert.match(built.reason, /fx has at\/for after a mixer: from ample 3 it plays only its own bars/);
  assert.equal(planChain({ nodes: nodes(fx()), links, target: 'fx', takeOf }).items.find((i) => i.id === 'fx').span, undefined);   // a caller without a version is not asked
  // an effect that reads an instrument is the placed effect of 2026-12-09, not this window
  const direct = planChain({ nodes: [node('piano', 'piano'), fx()], links: [link('piano', 'fx')], target: 'fx', takeOf, songVersion: 3 });
  assert.equal(direct.items.find((i) => i.id === 'fx').span, undefined);
  // through another effect to the mixer
  const chained = planChain({ nodes: [node('piano', 'piano'), { id: 'mix', tpl: 'mixer', params: {} }, node('eq1', 'eq'), fx()],
    links: [link('piano', 'mix', 'in1'), link('mix', 'eq1'), link('eq1', 'fx')], target: 'fx', takeOf, songVersion: 3 });
  assert.deepEqual(chained.items.find((i) => i.id === 'fx').span, { first: 5, end: 7 });
});

// #2566: the gate is 1 exactly on the window's samples, at any rate and meter, and for a loop that starts after bar 1
test('the gate of an effect window covers exactly its bars at 48 kHz, in 3/4 and from a later first bar', async () => {
  const { windowGate } = await import('../live-chain-model.mjs');
  const ones = (g) => { let a = -1, b = -1; g.forEach((v, i) => { if (v === 1) { if (a < 0) a = i; b = i + 1; } }); return [a, b, g.filter((v) => v === 1).length]; };
  // 4/4 at 120 BPM, 44.1 kHz, loop from bar 1 over 8 bars: bars 5 and 6 are seconds 8 to 12
  assert.deepEqual(ones(windowGate({ first: 5, end: 7 }, { firstBar: 1, barSeconds: 2, loopSeconds: 16, sampleRate: 44100 })), [8 * 44100, 12 * 44100, 4 * 44100]);
  // 3/4 at 90 BPM (a bar is 2 s), 48 kHz, the loop starts at bar 4: bars 5 and 6 are seconds 2 to 6 of the loop
  assert.deepEqual(ones(windowGate({ first: 5, end: 7 }, { firstBar: 4, barSeconds: 60 / 90 * 3, loopSeconds: 8, sampleRate: 48000 })), [2 * 48000, 6 * 48000, 4 * 48000]);
  // a window before the loop: no sample; a window past the loop's end: cut at the end
  assert.deepEqual(ones(windowGate({ first: 1, end: 3 }, { firstBar: 4, barSeconds: 2, loopSeconds: 8, sampleRate: 22050 })), [-1, -1, 0]);
  assert.deepEqual(ones(windowGate({ first: 6, end: 20 }, { firstBar: 4, barSeconds: 2, loopSeconds: 8, sampleRate: 22050 })), [4 * 22050, 8 * 22050, 4 * 22050]);
});

test('the playing chain and the offline render both gate a windowed effect', async () => {
  const { readFileSync } = await import('node:fs');
  const text = readFileSync(new URL('../../app/live-chain.js', import.meta.url), 'utf8');
  assert.equal((text.match(/if \(item\.span\) \{/g) || []).length, 2);
  assert.match(text, /s\.tracked\.add\(gates\.node\)/);   // a loop region moves the gate with the sources
});

test('the browser list of effects with a window is the list of templates that have the crop line', async () => {
  const { readdirSync, readFileSync } = await import('node:fs');
  const { WINDOW_TYPES } = await import('../live-chain-model.mjs');
  const dir = new URL('../../../spec/templates/', import.meta.url);
  const withCrop = readdirSync(dir).filter((f) => f.endsWith('.json'))
    .map((f) => JSON.parse(readFileSync(new URL(f, dir), 'utf8'))).filter((t) => t.parameters.some((p) => p.name === 'crop')).map((t) => t.id).sort();
  assert.deepEqual([...WINDOW_TYPES].sort(), withCrop);
});

test('a block whose sounds the build lays on their first frames plays its built take', () => {
  const nodes = [{ id: 'pad', tpl: 'synth', params: {} }, { id: 'kick', tpl: 'synth', params: {} }, { id: 'pump', tpl: 'compressor', params: {} }];
  const links = [{ from: 'pad', to: 'pump', type: 'audio', inName: 'in' }, { from: 'kick', to: 'pump', type: 'audio', inName: 'key' }];
  const plan = (takes, onFirstFrames) => planChain({ nodes, links, target: 'pump', takeOf: (id) => takes[id], onFirstFrames });
  const all = { pad: 't1', kick: 't2', pump: 't3' };
  assert.equal(plan(all, () => false).items.at(-1).kind, 'effect');
  assert.deepEqual(plan(all, (id) => id === 'pump').items.map((i) => [i.id, i.kind, i.take]), [['pump', 'source', 't3']]);
  assert.match(plan({ pad: 't1', kick: 't2' }, () => true).reason, /Build pump first/);
});

test('a send that lays its sounds on their first frames plays both outputs of its built take', () => {
  const nodes = [node('pad', 'synth'), node('snd', 'send'), node('mix', 'mixer')];
  const links = [link('pad', 'snd', 'in1'), { ...link('snd', 'mix', 'in1'), outName: 'through' }, { ...link('snd', 'mix', 'in2'), outName: 'send' }];
  const plan = planChain({ nodes, links, target: 'mix', takeOf: (id) => `t-${id}`, onFirstFrames: (id) => id === 'snd' });
  assert.deepEqual(plan.items.map((i) => [i.id, i.kind, i.role]), [['snd', 'source', 'through'], ['snd:send', 'source', 'send'], ['mix', 'sum', undefined]]);
  assert.deepEqual(plan.items.at(-1).inputs, [{ from: 'snd', lane: 0 }, { from: 'snd:send', lane: 1 }]);
});
