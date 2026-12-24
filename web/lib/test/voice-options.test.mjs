// The options of synth and sampler for a new note, the loop of a held key, a fade and a tuning, through the browser twins (FN-06 to FN-09). The numbers are those of
// tests/Ample.Engine.Tests/VoiceOptionBlockTests.cs; the vectors (dsp-references.mjs) compare whole takes with the build.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSampler2Channels } from '../clientside-sampler-two.mjs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';
import { blockVersion, hasVoiceOptions, voiceVersion } from '../drum-grid.mjs';
import { addSection, blockSections, newSectionsOf, removeSection } from '../synth-editing.mjs';
import { sameChannels } from './sample-compare.mjs';

const specsOf = (type) => JSON.parse(readFileSync(new URL(`../../../spec/templates/${type}.json`, import.meta.url), 'utf8')).sections;
const specs = { sampler: specsOf('sampler'), synth: specsOf('synth') };
const rate = 8000, samplesPerBar = 16000, beat = 4000;
const wav = (values) => {
  const bytes = new Uint8Array(44 + values.length * 2), view = new DataView(bytes.buffer), put = (at, t) => [...t].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 36 + values.length * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, values.length * 2, true);
  values.forEach((v, i) => view.setInt16(44 + i * 2, v, true));
  return bytes;
};
const nineteen = `! 19.scl\n!\nnineteen\n 19\n!\n${Array.from({ length: 19 }, (_, i) => ` ${(1200 * (i + 1) / 19).toFixed(6)}\n`).join('')}`;
const note = (at, beats, pitch = 60, channel = 0) => ({ bar: 1 + Math.floor(at / 4), beat: at % 4, beats, pitch, velocity: 127, channel });

function take(type, body, sample, notes) {
  const lines = ['composition "x" { ample 4  tempo 120 }', `${type} fx {`, ...(type === 'sampler' ? ['  file hit.wav'] : []), ...body.split('\n'), '}'];
  const args = { lines, header: 1, block: 'fx', specs: specs[type], notes, rate, firstBar: 1, bars: 2, samplesPerBar, beatsPerBar: 4, bpm: 120,
    files: { 'hit.wav': wav(sample), '19.scl': new TextEncoder().encode(nineteen) } };
  return type === 'sampler' ? renderSampler2Channels(args) : renderSynth2Channels(args);
}
const sampler = (body, sample, notes) => Array.from(take('sampler', body, sample, notes).left, (v) => v * 32768);
const near = (got, want, within, what) => assert.ok(Math.abs(got - want) <= within, `${what}: ${got}, expected ${want}`);

// a level of 1000 for two seconds: the level of the take is a thousand times the number of notes that sound
const level = new Array(2 * rate).fill(1000), three = [note(0, 1), note(1, 1), note(1.5, 1, 60, 1)];
for (const [body, before, soonAfter, withTheOther, late] of [
  ['play { }', 1000, 2000, 3000, 3000],
  ['voice { new-note cut }', 1000, 1000, 2000, 2000],
  ['voice { duplicate note }', 1000, 1000, 2000, 2000],
  ['voice { duplicate sample  duplicate-action fade  fade-out 500 ms }', 1000, 1750, 2500, 2000],
  ['voice { new-note fade  fade-out 500 ms }', 1000, 1750, 2500, 2000],
  ['voice { new-note off }\namp { release 500 ms  release-curve linear }', 1000, 1750, 2500, 2000],
]) {
  test(`FN-07 a new note ends the one before it on its own channel: ${body.split('\n')[0]}`, () => {
    const got = sampler(body, level, three);
    near(got[beat - 1], before, 0.01, 'before');
    near(got[beat + 1000], soonAfter, 2, 'a quarter of the fade');
    near(got[beat + 2000], withTheOther, 2, 'with the note on the other channel');
    near(got[2 * beat + 100], late, 0.01, 'late');
  });
}

test('FN-06 a held key repeats the first loop, and the second one after it is let go', () => {
  const ramp = Array.from({ length: rate / 2 }, (_, i) => i);   // the value is the place
  const loops = 'mode hold\namp { release 4000 ms  release-curve linear }\nsustain-loop { mode forward  start 100 ms  end 200 ms }';
  const both = sampler(`${loops}\nloop { mode forward  start 300 ms  end 400 ms }`, ramp, [note(0, 2)]);
  for (let i = 0; i < 2 * beat; i += 7) near(both[i], i < 1600 ? i : 800 + (i - 1600) % 800, 0.01, `place ${i}`);
  for (const at of [0, 800, 1599, 1600, 2300, 2399, 2400, 5000]) {
    near(both[2 * beat + at], (at < 1600 ? 800 + at : 2400 + (at - 1600) % 800) * (1 - at / (4 * rate)), 2, `let go ${at}`);
  }
  const one = sampler(loops, ramp, [note(0, 2)]);
  assert.notEqual(one[2 * beat + 3190], 0);
  assert.equal(one.slice(2 * beat + 3200).findIndex((v) => v !== 0), -1);
});

const turns = (samples) => { let n = 0; for (let i = 1; i < samples.length; i++) if (samples[i - 1] < 0 && samples[i] >= 0) n++; return n; };
for (const [type, body, middle] of [['sampler', 'play { }', 400], ['synth', 'osc 1 { wave sine }', 261.6255653]]) {
  test(`FN-08 a scale of nineteen steps moves the keys of a ${type}`, () => {
    const sine = Array.from({ length: 2 * rate }, (_, i) => Math.trunc(12000 * Math.sin(2 * Math.PI * 400 * i / rate)));
    for (const [key, steps] of [[60, 0], [61, 1], [79, 19], [41, -19]]) {
      const got = take(type, `${body}\nvoice { tuning 19.scl }`, sine, [note(0, 2, key)]).left.subarray(0, rate / 2);
      near(turns(got), middle * 2 ** (steps / 19) / 2, 1.5, `key ${key}`);
    }
    assert.throws(() => take(type, `${body}\nvoice { tuning none.scl }`, sine, [note(0, 2)]), /none\.scl/);
  });
}

test('FN-09 the defaults written out change nothing', () => {
  const sample = Array.from({ length: rate }, (_, i) => ((i * 37 % 4000) - 2000) * 6), notes = [note(0, 1.5), note(1, 2, 64), note(1, 1), note(4.5, 0.5, 67, 1)];
  const written = 'voice { new-note continue  duplicate off  duplicate-action cut  fade-out 0 ms  tuning ""  tuning-root 60 }', loop = 'sustain-loop { mode off  start 0 ms  end 0 ms }';
  for (const [type, body, more] of [['sampler', 'play { }\namp { release 50 ms }', `\n${loop}`], ['synth', 'osc 1 { wave saw }\namp { release 80 ms }', '']]) {
    const plain = take(type, body, sample, notes), full = take(type, `${body}\n${written}${more}`, sample, notes);
    sameChannels([full.left, full.right], [plain.left, plain.right]);
  }
});

test('FN-07 a cut synth note leaves only the new one', () => {
  const sine = 'osc 1 { wave sine }', notes = [note(0, 3, 57), note(1, 1, 64)];
  const cut = take('synth', `${sine}\namp { release 900 ms }\nvoice { new-note cut }`, level, notes).left;
  const ended = take('synth', `${sine}\namp { release 5 ms }`, level, [note(0, 1, 57), notes[1]]).left, on = take('synth', `${sine}\namp { release 900 ms }`, level, notes).left;
  let most = 0;
  for (let i = beat + rate / 10; i < 2 * beat; i++) { near(cut[i], ended[i], 1 / 32768, `frame ${i}`); most = Math.max(most, Math.abs(on[i] - ended[i])); }
  assert.ok(most > 0.03, `without the option the first note sounds on: ${most}`);
});

test('a synth or sampler with one of the options is read as ample 4, and nothing else is', () => {
  const read = (type, body) => blockSections([`${type} fx {`, ...body.split('\n'), '}'], 0);
  for (const body of ['voice { new-note cut }', 'voice { duplicate note }', 'voice { fade-out 10 ms }', 'voice { tuning "a.scl" }', 'sustain-loop { mode forward }']) {
    assert.equal(hasVoiceOptions('sampler', read('sampler', body)), true, body);
    assert.equal(voiceVersion('sampler', read('sampler', body), 1), 4, body);
  }
  assert.equal(voiceVersion('synth', read('synth', 'voice { mode mono }\nosc 1 { wave saw }'), 1), 2);
  assert.equal(voiceVersion('synth', [], 1), 1);
  assert.equal(hasVoiceOptions('opl', read('synth', 'voice { tuning "a.scl" }')), false);
  // the shape the server sends
  assert.equal(hasVoiceOptions('synth', [{ kind: 'voice', parameters: [{ name: 'new-note', value: 'off' }] }]), true);
  assert.equal(blockVersion({ tpl: 'synth', hasSections: true, hasVoiceOptions: true }, 2), 4);
});

test('FN-11 the voice and the held loop are sections the editor can add once and take out again', () => {
  for (const [type, first, kinds] of [['synth', 'osc 1 { wave saw }', ['voice']], ['sampler', 'play { }', ['voice', 'sustain-loop']]]) {
    const lines = [`${type} fx {`, `  ${first}`, '}'];
    for (const kind of kinds) {
      assert.ok(kind in newSectionsOf(lines, 0), `${type} ${kind}`);
      const added = addSection(lines, 0, kind);
      assert.equal(added.error, undefined);
      assert.deepEqual(blockSections(added.lines, 0).map((s) => s.kind), [first.split(' ')[0], kind]);
      assert.match(addSection(added.lines, 0, kind).error, /already/);
      assert.deepEqual(removeSection(added.lines, 0, kind).lines, lines);
    }
  }
  assert.ok(!('sustain-loop' in newSectionsOf(['synth fx {', '}'], 0)));
});
