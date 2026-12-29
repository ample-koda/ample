import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { kindOf } from '../playlist-model.mjs';
import { goesToMaster, isSound, soundTargets, trackOf } from '../route-targets.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/route-targets.json', import.meta.url), 'utf8'));
const template = (id) => JSON.parse(readFileSync(new URL(`../../../spec/templates/${id}.json`, import.meta.url), 'utf8'));

for (const c of cases) {
  test(`where a new sound goes: ${c.name}`, () => {
    const nodes = c.blocks.map(([id, tpl]) => ({ id, tpl })), links = c.cables.map(([from, to]) => ({ from, to }));
    assert.deepEqual(soundTargets({ nodes, links }).map((n) => n.id), c.targets);
  });
}

const tracks = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/route-tracks.json', import.meta.url), 'utf8')).cases;
for (const c of tracks) {
  test(`the mixer track: ${c.name}`, () => {
    const nodes = c.blocks.map(([id, tpl]) => ({ id, tpl })), links = c.cables.map(([from, to, inName]) => ({ from, to, inName }));
    const graph = { nodes, links, isEffect: (tpl) => kindOf(tpl, template(tpl)) === 'chain' };
    for (const [block, at] of Object.entries(c.tracks)) {
      assert.deepEqual(trackOf(graph, block), at && { mixer: at[0], track: at[1] }, block);
      assert.equal(goesToMaster(graph, block), (c.master ?? []).includes(block), block);
    }
  });
}

test('a cable that is switched off, and a key, lead nowhere', () => {
  const nodes = [{ id: 'm', tpl: 'mixer' }, { id: 'n', tpl: 'mixer' }, { id: 'out', tpl: 'master' }];
  assert.deepEqual(soundTargets({ nodes, links: [{ from: 'm', to: 'out', disabled: true }, { from: 'n', to: 'out', inName: 'key' }] }), []);
});

test('an instrument, a sound file and a sequencer are sounds; an effect, a mixer and notes are not', () => {
  for (const id of ['synth', 'drums', 'sequencer', 'import-audio', 'sampler', 'ace-music']) assert.equal(isSound(template(id)), true, id);
  for (const id of ['reverb', 'eq', 'mixer', 'bus', 'master', 'send', 'midi-clip', 'vocoder']) assert.equal(isSound(template(id)), false, id);
});
