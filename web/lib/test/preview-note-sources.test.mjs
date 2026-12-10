// #2018 review 3: the notes a browser twin cannot play as the build does (noteSourceProblem). Native probes: a synth 2.0 fed by a clip with cc74 on its
// matrix differed from the take by 0 dB (nothing alike), a MIDI file in 3/4 and 5/4 by -1 to 0 dB (synth 2.0 and sampler 2.0); in 4/4 both matched.
import test from 'node:test';
import assert from 'node:assert/strict';
import { noteSourceProblem, clipControllers, midiFileMeterProblem } from '../preview-note-sources.mjs';

const graph = (nodes, links) => ({ nodeOf: (id) => nodes[id], links: links.map(([from, to, inName = 'notes']) => ({ from, to, inName, type: 'midi' })) });

test('a clip that writes a controller keeps the built take, also through a midi block', () => {
  const g = graph({ c: { tpl: 'midi-clip', params: { notes: '1:0:1:60:100', cc: '"74=auto(1:0, 2:127)"' } }, t: { tpl: 'transpose', params: {} } }, [['c', 't'], ['t', 'fx']]);
  assert.match(noteSourceProblem('fx', g.links, g.nodeOf, 4), /clip c writes cc/);
  assert.deepEqual(clipControllers({ volume: '-6 dB', pan: '', modwheel: 'auto(1:0, 2:100)' }), ['modwheel', 'volume']);
  const plain = graph({ c: { tpl: 'midi-clip', params: { notes: '1:0:1:60:100' } } }, [['c', 'fx']]);
  assert.equal(noteSourceProblem('fx', plain.links, plain.nodeOf, 3), null, 'a clip without controllers plays in the browser in any meter');
});

test('a MIDI file keeps the built take outside 4/4 only', () => {
  const g = graph({ m: { tpl: 'midi', params: { file: 'a.mid' } }, ch: { tpl: 'chord', params: {} } }, [['m', 'ch'], ['ch', 'fx']]);
  assert.equal(noteSourceProblem('fx', g.links, g.nodeOf, 4), null);
  for (const beats of [3, 5, 3.5, 6]) assert.match(noteSourceProblem('fx', g.links, g.nodeOf, beats), /bars of 4 quarter notes/, `meter of ${beats} beats`);
  assert.equal(midiFileMeterProblem('m', 4), null);
});

test('no source, a disabled source and a cycle give no problem', () => {
  assert.equal(noteSourceProblem('fx', [], () => undefined, 3), null);
  const g = graph({ m: undefined }, [['m', 'fx']]);
  assert.equal(noteSourceProblem('fx', g.links, g.nodeOf, 3), null);
  const loop = graph({ a: { tpl: 'transpose', params: {} }, b: { tpl: 'transpose', params: {} } }, [['a', 'b'], ['b', 'a'], ['b', 'fx']]);
  assert.equal(noteSourceProblem('fx', loop.links, loop.nodeOf, 3), null);
});
