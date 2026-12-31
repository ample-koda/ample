import test from 'node:test';
import assert from 'node:assert/strict';
import { sourcesOf, songBlocks, sectionsOf, neededFiles, synthRequests, isSynthAtNote } from '../drum-sources.mjs';
import { renderKitChannels, missingKit } from '../drum-kits.mjs';
import { explicitKit } from '../drum-kit-names.mjs';

const song = (...blocks) => 'composition "s" { ample 1 }\n\n' + blocks.join('\n\n') + '\n';
const voiceBlock = (name, ...lines) => `drum-voice ${name} {\n${lines.map((l) => '  ' + l).join('\n')}\n}`;
const PATTERN = 'kick:x...x... snare:....x... hat:x.x.x.x.';
const take = (kit, text, voices = [], extra = {}) => renderKitChannels({
  kit, params: { tempo: 120, pattern: `"${PATTERN}"` }, seed: '12345', sampleRate: 16000, firstBar: 1, bars: 1, activeBars: [1],
  context: { text, voices, block: 'd', ...extra },
});

test('a block that starts from a built-in kit and changes nothing plays as that kit, with the gain of the kit', () => {
  for (const kit of ['ample-circuit', '808', '909', 'chip']) {
    const direct = take(explicitKit(kit, 1), '')[0], text = song(voiceBlock('base', `kit ${kit}`)), viaBlock = take('synth:base', text)[0];
    const chain = take('synth:next', song(voiceBlock('base', `kit ${kit}`), voiceBlock('next', 'kit synth:base')))[0];
    assert.ok(direct.some((x) => x !== 0));
    assert.deepEqual(viaBlock, direct, kit);
    assert.deepEqual(chain, direct, kit);
  }
});

test('the refusals carry the codes of the server', () => {
  const loop = sourcesOf(song(voiceBlock('a', 'kit synth:b'), voiceBlock('b', 'kit synth:a')));
  assert.throws(() => loop.voicesOf('synth:a', 'd'), /^Error: AMP5353:/);
  const names = Array.from({ length: 11 }, (_, i) => `k${i}`);
  const deep = sourcesOf(song(...names.map((n, i) => voiceBlock(n, i < 10 ? `kit synth:k${i + 1}` : 'kit 808'))));
  assert.throws(() => deep.voicesOf('synth:k0', 'd'), /^Error: AMP5354:/);
  const folder = sourcesOf(song(voiceBlock('a', 'kit samples/kit')));
  assert.throws(() => folder.voicesOf('synth:a', 'd'), /^Error: AMP5351:.*not made of voices/);
  assert.throws(() => sectionsOf([{ label: 'cow', params: [{ name: 'note', value: 'H9' }], sections: [] }]), /^Error: AMP5351:/);
});

test('a chain of the block and seven more is allowed, one more is too deep', () => {
  const build = (count) => sourcesOf(song(...Array.from({ length: count }, (_, i) => voiceBlock(`k${i}`, i < count - 1 ? `kit synth:k${i + 1}` : 'kit 808'))));
  assert.doesNotThrow(() => build(7).voicesOf('synth:k0', 'd'));
  assert.throws(() => build(8).voicesOf('synth:k0', 'd'), /AMP5354/);
});

test('a kit that is not found is silence and a warning, in the song and in a chain', () => {
  const text = song(voiceBlock('base', 'kit synth:gone', 'voice kick { preset 808-kick }'));
  assert.equal(missingKit('synth:gone', { text }), true);
  assert.equal(missingKit('synth:base', { text }), false);
  const s = sourcesOf(text);
  assert.deepEqual([...s.voicesOf('synth:base', 'd').keys()], ['kick']);
  assert.match(s.warnings[0], /^AMP1129:/);
  assert.equal(missingKit('drums/gone.ampledrum', { text, files: new Map([['drums/gone.ampledrum', null]]) }), true);
});

test('voice sections: source, gain, pan, note and length are read as the server reads them', () => {
  const text = song('drums d {\n  voice cow { source synth:bell  note C5  length 300 ms  gain -3 dB  pan -20 % }\n}');
  const block = songBlocks(text).get('d'), found = sectionsOf(block.voices).get('cow');
  assert.deepEqual(found, { source: 'synth:bell', gainCentiDb: -300, pan: -2000, pitch: 72, lengthMs: 300 });
  assert.deepEqual(synthRequests(text, block.voices, 16000), [{ lane: 'cow', block: 'bell', pitch: 72, frames: 4800 }]);
  const filed = song('drums d {\n  voice a { source drums/x.ampledrum.snare }\n}');
  assert.deepEqual(neededFiles(filed, { kit: '808' }, songBlocks(filed).get('d').voices), ['drums/x.ampledrum']);
});

test('synth:<block>.<voice> takes a voice of a drum-voice block; a synth block with a dot is a synth at a note that is not there', () => {
  const text = song(voiceBlock('mine', 'voice bell { preset 808-cowbell }'), 'synth tone {\n  wave sine\n}'), blocks = sourcesOf(text).blocks;
  assert.equal(isSynthAtNote('synth:mine', blocks), false);
  assert.equal(isSynthAtNote('synth:mine.bell', blocks), false);
  assert.equal(isSynthAtNote('synth:drums/x.ampledrum.bell', blocks), false);
  assert.equal(isSynthAtNote('synth:tone', blocks), true);
  assert.equal(isSynthAtNote('synth:tone.bell', blocks), true);
  const params = { tempo: 120, pattern: '"bell:x..."' };
  const named = (voices) => renderKitChannels({
    kit: 'ample-circuit', params, seed: '1', sampleRate: 16000, firstBar: 1, bars: 1, activeBars: [1], context: { text, voices, block: 'd' },
  })[0];
  const voices = (source) => songBlocks(text + 'drums d {\n  voice bell { source ' + source + ' }\n}').get('d').voices;
  assert.deepEqual(named(voices('synth:mine.bell')), named(voices('synth:mine')));
  assert.ok(named(voices('synth:mine.bell')).some((x) => x !== 0));
});

test('a voice section with a gain and a pan makes a stereo take', () => {
  const text = song('drums d {\n  voice kick { gain -6 dB  pan -30 % }\n}'), voices = songBlocks(text).get('d').voices;
  const plain = take('ample-circuit', '')[0], made = take('ample-circuit', text, voices);
  assert.equal(made.length, 2);
  assert.ok(made[0].some((x) => x !== 0) && made[1].some((x) => x !== 0));
  assert.notDeepEqual(made[0], plain);
});
