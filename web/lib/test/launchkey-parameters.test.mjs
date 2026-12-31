// What the encoders of a Launchkey turn in a song (launchkey-parameters.mjs). The values are worked out from the ranges in spec/templates.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { PAGE_ORDER, encoderPage } from '../launchkey-pages.mjs';
import { blockParameters, sends, volumes } from '../launchkey-parameters.mjs';
import { homeOf } from '../launchkey-sections.mjs';
import { blockSections } from '../synth-editing.mjs';

const template = (name) => JSON.parse(readFileSync(new URL(`../../../spec/templates/${name}.json`, import.meta.url), 'utf8'));
const node = (tpl, params = {}, id = 'x') => ({ id, title: id, tpl, params });
const named = (list, name) => list.find((p) => p.key.endsWith(`\n${name}`));

test('the numbers that can follow a curve come first, then the numbers, then the choices', () => {
  const names = blockParameters(node('filter'), template('filter')).map((p) => p.key.split('\n').at(-1));
  assert.deepEqual(names.slice(0, 4), ['cutoff', 'resonance', 'drive', 'gain']);
  assert.ok(names.indexOf('lfo_depth') < names.indexOf('type'));
  for (const old of ['crop', 'rounding']) assert.ok(!names.includes(old), old);   // words for how an old song sounded
  assert.deepEqual(blockParameters(null, template('filter')), []);
  assert.deepEqual(blockParameters(node('module'), undefined), []);
});

test('a frequency turns by the same ratio and is written with its unit', () => {
  const cutoff = named(blockParameters(node('filter', { cutoff: '2000 Hz' }), template('filter')), 'cutoff');
  assert.ok(Math.abs(cutoff.norm - 2 / 3) < 1e-9);   // 20 to 20000 Hz is three decades, 2000 Hz is two of them
  assert.equal(cutoff.text, '2000 Hz');
  assert.deepEqual(cutoff.at(0.5), { text: '632.5 Hz', write: { block: 'x', name: 'cutoff', value: '632.5 Hz' } });   // 20 * sqrt(1000) = 632.456, in tenths (Fine.cs)
  assert.equal(cutoff.at(-1).text, '20 Hz'); assert.equal(cutoff.at(2).text, '20000 Hz');
});

test('a default stands where it is, a choice gives one of its words, a curve is left alone', () => {
  const list = blockParameters(node('delay'), template('delay')), sync = named(list, 'sync');
  assert.ok(Math.abs(named(list, 'feedback').norm - 35 / 90) < 1e-9);
  assert.equal(sync.norm, 0); assert.equal(sync.text, 'off');
  const words = template('delay').parameters.find((p) => p.name === 'sync').options, place = (word) => words.indexOf(word) / (words.length - 1);   // the words lie evenly over the turn
  assert.equal(sync.at(place('1/2')).text, '1/2'); assert.equal(sync.at(1).text, words.at(-1));
  assert.equal(named(blockParameters(node('filter', { cutoff: '"auto(1:200 2:2000)"' }), template('filter')), 'cutoff'), undefined);
});

test('no encoder of any block type chooses an instrument, a routing, a file or a length', () => {
  const choose = ['bank', 'program', 'channel', 'channels', 'file', 'kit', 'preset', 'instrument', 'engine', 'bars', 'steps', 'version', 'enabled'], wrong = [];
  let turned = 0;
  const types = readdirSync(new URL('../../../spec/templates/', import.meta.url)).filter((f) => f.endsWith('.json')).map((f) => f.slice(0, -5));
  for (const type of types) {
    for (const p of encoderPage(type, blockParameters(node(type), template(type)))) {
      const name = p.key.split('\n').at(-1); turned++;
      if (name.split(/[-_]/).some((word) => choose.includes(word)) && !name.startsWith('band')) wrong.push(`${type}.${name}`);
    }
  }
  assert.ok(turned > 200);
  assert.deepEqual(wrong, []);
  assert.ok(named(blockParameters(node('gm'), template('gm')), 'program'));   // MIDI Learn can still map it
});
test('the table of the pages names parameters that exist', () => {
  for (const [type, order] of Object.entries(PAGE_ORDER)) {
    const names = template(type).parameters.map((p) => p.name), unknown = order.split(' ').filter((name) => !names.includes(name));
    assert.deepEqual(unknown, type === 'synth' ? ['resonance'] : [], type);   // for a synth that gets one
  }
});

const audio = (from, to, inp, inName) => ({ from, to, inp, inName, outName: 'audio', type: 'audio' });
const mixer = (params) => ({ ...node('mixer', { inputs: '4', ...params }, 'mix'), ins: [['audio1', 'audio'], ['audio2', 'audio']], outs: [['audio', 'audio']] });
const source = (id) => ({ ...node('synth', {}, id), ins: [], outs: [['audio', 'audio']] });
const graph = (params) => ({ nodes: [source('a'), source('b'), mixer(params)], links: [audio('a', 'mix', 0, 'audio1'), audio('b', 'mix', 1, 'audio2')] });

test('the volumes are the gains of the lanes', () => {
  const [a, b, ...rest] = volumes(graph({ gains: '"-6 0"' }));
  assert.equal(rest.length, 0);
  assert.deepEqual([a.name, a.norm, a.text, b.name, b.text], ['a', 0.75, '-6 dB', 'b', '0 dB']);   // -60 to 12 dB: 54 of 72
  assert.deepEqual(a.at(1), { text: '12 dB', write: { block: 'mix', name: 'gains', value: '"12 0"' } });
  assert.equal(b.at(0).write.value, '"-6 -60"');
  assert.deepEqual(volumes(graph({ gains: '"auto(1:-6 2:0)"' })), []);
});

test('the sends go from off to 0 dB', () => {
  const list = sends(graph({}));
  assert.deepEqual(list.map((s) => s.name), ['a reverb', 'b reverb', 'a delay', 'b delay']);
  assert.deepEqual([list[0].norm, list[0].text], [0, 'Off']);
  assert.deepEqual(list[1].at(0.5), { text: '-30 dB', write: { send: { mixer: 'mix', lane: 1, kind: 'reverb', level: -30 } } });
  assert.equal(list[0].at(1).write.send.level, 0);
});

// Pins: the encoders listed the flat options of a block with sections, at values the block does not play
test('a synth with sections has the options of its sections at the values it plays', () => {
  const lines = ['synth lead {', '  osc 1 { wave saw }', '  filter 1 { type lowpass  cutoff 400 Hz }', '  amp { attack 220 ms }', '}'];
  const lead = { ...node('synth', {}, 'lead'), hasSections: true, sections: blockSections(lines, 0) };
  const page = encoderPage('synth', blockParameters(lead, template('synth'))), names = page.map((p) => p.key.split('\n').at(-1));
  assert.deepEqual(names.slice(0, 8), ['filter1.cutoff', 'filter1.resonance', 'amp.attack', 'amp.decay', 'amp.sustain', 'amp.release', 'osc1.fine', 'gain']);
  assert.deepEqual([page[0].text, page[2].text, page[3].text, page[4].text], ['400 Hz', '220 ms', '200 ms', '100%']);
  for (const dead of ['wave', 'attack', 'cutoff', 'detune']) assert.ok(!names.includes(dead), dead);
  assert.deepEqual(page[0].at(0.5).write, { block: 'lead', name: 'filter1.cutoff', value: page[0].at(0.5).text });
  assert.equal(homeOf(lead, template('synth'), 'cutoff'), 'filter1.cutoff');
  assert.equal(homeOf(lead, template('synth'), 'detune'), null);
  assert.equal(homeOf(lead, template('synth'), 'gain'), 'gain');
  const echo = { ...node('delay', {}, 'echo'), hasSections: true, sections: blockSections(['delay echo {', '  loop { high-cut 4000 Hz }', '}'], 0) };
  const heard = blockParameters(echo, template('delay')).map((p) => p.key.split('\n').at(-1));
  assert.ok(heard.includes('mix') && heard.includes('loop.high-cut'), heard.join(' '));
});
