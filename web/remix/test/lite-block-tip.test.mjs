import { test } from 'node:test';
import assert from 'node:assert/strict';
import { badgeOf, blockCard, groupPorts, PARAM_ROWS, portLabel, shortValue, splitDescription, VALUE_CHARS } from '../lite-block-tip.mjs';

const piano = {
  id: 'mda-piano', title: 'mda Piano', version: '1.0', category: 'Instruments',
  description: 'The mda Piano of Paul Kellett (MIT), ported sample for sample: fifteen looped piano waves at 22050 Hz. Needs notes; gives stereo audio. '
    + 'The defaults are the original\'s preset "mda Piano".',
  inputs: [['notes', 'midi']], outputs: [['audio', 'audio']],
  parameters: [['decay', '50 %'], ['release', '50 %'], ['hardness', '50 %'], ['muffle', '80.3 %'], ['gain', '0 dB']],
  set: [['gain', '-3 dB'], ['decay', '60 %']],
};

test('the first sentence is the summary, the rest stays for the grown card', () => {
  assert.deepEqual(splitDescription('One thing. Two things! three'), { summary: 'One thing.', rest: 'Two things! three' });
  assert.deepEqual(splitDescription('Ends at 22050 Hz. "Quoted" next.'), { summary: 'Ends at 22050 Hz.', rest: '"Quoted" next.' });
  assert.deepEqual(splitDescription('Version 1.0 of it, e.g. this'), { summary: 'Version 1.0 of it, e.g. this', rest: '' });
  assert.deepEqual(splitDescription(''), { summary: '', rest: '' });
});

test('the badge is the category as one word', () => {
  assert.equal(badgeOf('Instruments'), 'Instrument');
  assert.equal(badgeOf('Effects'), 'Effect');
  assert.equal(badgeOf('MIDI effects'), 'MIDI effect');
  assert.equal(badgeOf('Lyrics'), 'Lyrics');
  assert.equal(badgeOf('Mix'), 'Mix');
  assert.equal(badgeOf('Other'), null);
  assert.equal(badgeOf(''), null);
});

test('a port shows its type only when it differs from the name', () => {
  assert.equal(portLabel(['notes', 'midi']), 'notes · midi');
  assert.equal(portLabel(['audio', 'audio']), 'audio');
  assert.equal(portLabel(['key', '']), 'key');
});

test('the card puts the parameters the block writes first, marked', () => {
  const card = blockCard(piano);
  assert.equal(card.badge, 'Instrument');
  assert.equal(card.summary, 'The mda Piano of Paul Kellett (MIT), ported sample for sample: fifteen looped piano waves at 22050 Hz.');
  assert.match(card.rest, /^Needs notes; gives stereo audio\./);
  assert.deepEqual(card.ins, [{ label: 'notes · midi', type: 'midi' }]);
  assert.deepEqual(card.outs, [{ label: 'audio', type: 'audio' }]);
  assert.deepEqual(card.params.map((p) => `${p.name}${p.set ? '*' : ''}=${p.value}`), ['decay*=60 %', 'gain*=-3 dB', 'release=50 %', 'hardness=50 %', 'muffle=80.3 %']);
  assert.equal(card.params[0].fallback, '50 %');
  assert.equal(card.more, 0);
});

test('a long list keeps every parameter and counts the ones past the row limit', () => {
  const many = { ...piano, parameters: Array.from({ length: PARAM_ROWS + 5 }, (_, i) => [`p${i}`, '1']), set: [[`p${PARAM_ROWS + 2}`, '2']] };
  const card = blockCard(many);
  assert.equal(card.params.length, PARAM_ROWS + 5);
  assert.equal(card.params[0].name, `p${PARAM_ROWS + 2}`, 'a written parameter is never cut off');
  assert.equal(card.more, 5);
});

test('numbered ports of one type in a row are one chip', () => {
  const sixteen = Array.from({ length: 16 }, (_, i) => [`audio${i + 1}`, 'audio']);
  assert.deepEqual(groupPorts(sixteen), [['audio1–16', 'audio']]);
  assert.equal(portLabel(groupPorts(sixteen)[0]), 'audio1–16');
  assert.deepEqual(groupPorts([['in1', 'audio'], ['in2', 'audio']]), [['in1', 'audio'], ['in2', 'audio']], 'two stay two');
  assert.deepEqual(groupPorts([['audio', 'audio'], ['key', 'audio']]), [['audio', 'audio'], ['key', 'audio']]);
  assert.deepEqual(groupPorts([['a1', 'audio'], ['a2', 'audio'], ['a3', 'midi']]), [['a1', 'audio'], ['a2', 'audio'], ['a3', 'midi']], 'another type breaks the run');
  assert.equal(portLabel(['key3', 'audio']), 'key3 · audio');
});

test('a long written value is cut, the whole value stays with it', () => {
  const notes = '1:0.00:3.7:57:46 1:0.08:3.7:60:49 1:0.16:3.7:64:52';
  const card = blockCard({ id: 'midi-clip', title: 'MIDI clip', parameters: [['notes', '']], set: [['notes', notes]] });
  assert.ok(card.params[0].value.length <= VALUE_CHARS);
  assert.ok(VALUE_CHARS <= 18, 'a cut value leaves room for the name in half a card');
  assert.ok(card.params[0].value.endsWith('…'));
  assert.equal(card.params[0].full, notes);
  assert.equal(shortValue('60 %'), '60 %');
});

test('a block that only gives notes has the badge Notes', () => {
  assert.equal(blockCard({ id: 'midi-clip', title: 'MIDI clip', category: 'Instruments', outputs: [['notes', 'midi']] }).badge, 'Notes');
  assert.equal(blockCard({ id: 'mda-piano', title: 'mda Piano', category: 'Instruments', outputs: [['audio', 'audio']] }).badge, 'Instrument');
  assert.equal(blockCard({ id: 'x', title: 'X', category: 'Instruments' }).badge, 'Instrument', 'no outputs: the category decides');
});

test('no card without a type and a title', () => {
  assert.equal(blockCard(null), null);
  assert.equal(blockCard({ id: 'x' }), null);
});

test('a pitch with method repsycho shows the method and its values first on its card', async () => {
  const { readFile } = await import('node:fs/promises');
  const t = JSON.parse(await readFile(new URL('../../../spec/templates/pitch.json', import.meta.url), 'utf8'));
  const card = blockCard({
    id: t.id, title: t.title, version: t.version, category: t.category, description: t.description,
    inputs: t.inputs.map((p) => [p.name, p.type]), outputs: t.outputs.map((p) => [p.name, p.type]),
    parameters: t.parameters.map((p) => [p.name, p.default ?? '']), set: [['method', 'repsycho'], ['semitones', '-12'], ['hold', '40 ms']],
  });
  assert.equal(card.badge, 'Effect');
  assert.deepEqual(card.params.filter((p) => p.set).map((p) => `${p.name}=${p.value}`).sort(), ['hold=40 ms', 'method=repsycho', 'semitones=-12']);
  assert.ok(card.params.some((p) => p.name === 'quality'));
});

test('the card of modal shows its notes input and its three audio inputs, and the badge Instrument', () => {
  const card = blockCard({
    id: 'modal', title: 'Modal', version: '1.0', category: 'Instruments',
    description: 'Elements of Mutable Instruments (Emilie Gillet, MIT), ported to C#: a modal physical model. Needs notes.',
    inputs: [['notes', 'midi'], ['blow-in', 'audio'], ['strike-in', 'audio'], ['fm-in', 'audio']], outputs: [['audio', 'audio']],
    parameters: [['model', 'modal'], ['voices', '1']], set: [['model', 'string']],
  });
  assert.equal(card.badge, 'Instrument');
  assert.deepEqual(card.ins.map((p) => p.label), ['notes · midi', 'blow-in · audio', 'strike-in · audio', 'fm-in · audio']);
  assert.deepEqual(card.params.map((p) => p.name), ['model', 'voices'], 'the written option first');
  assert.equal(card.summary, 'Elements of Mutable Instruments (Emilie Gillet, MIT), ported to C#: a modal physical model.');
});

test('macro: the card of the real template is an Instrument with its notes in, its audio out and the first sentence', async () => {
  const { readFileSync } = await import('node:fs');
  const t = JSON.parse(readFileSync(new URL('../../../spec/templates/macro.json', import.meta.url), 'utf8'));
  const card = blockCard({
    id: t.id, title: t.title, version: t.version, category: t.category, description: t.description,
    inputs: t.inputs.map((p) => [p.name, p.type]), outputs: t.outputs.map((p) => [p.name, p.type]),
    parameters: t.parameters.map((p) => [p.name, p.default]), set: [['engine', 'fm']],
  });
  assert.equal(card.badge, 'Instrument');
  assert.ok(card.summary.length > 10);
  assert.equal(card.params[0].name, 'engine');   // the written one first
});

test('basskit: the card of the real template is an Effect with an audio in and out and its four knobs', async () => {
  const { readFileSync } = await import('node:fs');
  const t = JSON.parse(readFileSync(new URL('../../../spec/templates/basskit.json', import.meta.url), 'utf8'));
  const card = blockCard({
    id: t.id, title: t.title, version: t.version, category: t.category, description: t.description,
    inputs: t.inputs.map((p) => [p.name, p.type]), outputs: t.outputs.map((p) => [p.name, p.type]),
    parameters: t.parameters.map((p) => [p.name, p.default]), set: [['bass', '70 %']],
  });
  assert.equal(card.badge, 'Effect');
  assert.deepEqual(t.parameters.map((p) => p.name), ['enabled', 'drive', 'voicing', 'bass', 'sub', 'crop']);
  assert.equal(card.params[0].name, 'bass');   // the written one first
});

test('orbitkick: the card of the real template is an Effect with an audio in and out and its six knobs', async () => {
  const { readFileSync } = await import('node:fs');
  const t = JSON.parse(readFileSync(new URL('../../../spec/templates/orbitkick.json', import.meta.url), 'utf8'));
  const card = blockCard({
    id: t.id, title: t.title, version: t.version, category: t.category, description: t.description,
    inputs: t.inputs.map((p) => [p.name, p.type]), outputs: t.outputs.map((p) => [p.name, p.type]),
    parameters: t.parameters.map((p) => [p.name, p.default]), set: [['drop', '40 %']],
  });
  assert.equal(card.badge, 'Effect');
  assert.deepEqual(t.parameters.map((p) => p.name), ['enabled', 'drop', 'shape', 'start', 'finish', 'threshold', 'mix', 'crop', 'math']);
  assert.equal(card.params[0].name, 'drop');   // the written one first
});

test('galactic: the card of the real template is an Effect with an audio in and out, its five knobs and the first sentence', async () => {
  const { readFileSync } = await import('node:fs');
  const t = JSON.parse(readFileSync(new URL('../../../spec/templates/galactic.json', import.meta.url), 'utf8'));
  const card = blockCard({
    id: t.id, title: t.title, version: t.version, category: t.category, description: t.description,
    inputs: t.inputs.map((p) => [p.name, p.type]), outputs: t.outputs.map((p) => [p.name, p.type]),
    parameters: t.parameters.map((p) => [p.name, p.default]), set: [['replace', '30 %']],
  });
  assert.equal(card.badge, 'Effect');
  assert.equal(card.summary, 'A huge, dark space reverb after the Airwindows plugin Galactic (MIT).');
  assert.deepEqual(t.parameters.map((p) => p.name), ['enabled', 'replace', 'brightness', 'detune', 'bigness', 'mix', 'crop', 'ring-out']);
  assert.equal(card.params[0].name, 'replace');   // the written one first
});

test('tape: the card of the real template is an Effect with an audio in and out, its knobs and the first sentence', async () => {
  const { readFileSync } = await import('node:fs');
  const t = JSON.parse(readFileSync(new URL('../../../spec/templates/tape.json', import.meta.url), 'utf8'));
  const card = blockCard({
    id: t.id, title: t.title, version: t.version, category: t.category, description: t.description,
    inputs: t.inputs.map((p) => [p.name, p.type]), outputs: t.outputs.map((p) => [p.name, p.type]),
    parameters: t.parameters.map((p) => [p.name, p.default]), set: [['flutter', '70 %']],
  });
  assert.equal(card.badge, 'Effect');
  assert.match(card.summary, /^Tape after the Airwindows plugins ToTape9 and TapeDust \(MIT\)/);
  assert.deepEqual(t.parameters.map((p) => p.name),
    ['enabled', 'input', 'tilt', 'shape', 'flutter', 'flutter-speed', 'bias', 'head-bump', 'head-frequency', 'output', 'dust', 'crop']);
  assert.equal(card.params[0].name, 'flutter');   // the written one first
});

// the four lists above pin each template; the effects gained `crop` (#2552) and orbitkick `math` (#2515), the reading words of a song's version. The card
// shows every parameter of the template, these included: the written one first, then the others in the template's order
test('a card of the real template lists every parameter, the reading words crop and math too', async () => {
  const { readFileSync } = await import('node:fs');
  for (const [id, written] of [['basskit', 'bass'], ['orbitkick', 'drop'], ['galactic', 'replace'], ['tape', 'flutter']]) {
    const t = JSON.parse(readFileSync(new URL(`../../../spec/templates/${id}.json`, import.meta.url), 'utf8'));
    const card = blockCard({ id: t.id, title: t.title, description: t.description, category: t.category, inputs: [], outputs: [],
      parameters: t.parameters.map((p) => [p.name, p.default]), set: [[written, '1']] });
    const names = t.parameters.map((p) => p.name);
    assert.deepEqual(card.params.map((p) => p.name), [written, ...names.filter((n) => n !== written)], id);
    assert.ok(names.includes('crop'), id);
  }
});

test('the gm card shows the SoundFont block of the template: an instrument with its send and chorus outputs', async () => {
  const { readFile } = await import('node:fs/promises');
  const t = JSON.parse(await readFile(new URL('../../../spec/templates/gm.json', import.meta.url), 'utf8'));
  const gm = {
    id: t.id, title: t.title, version: t.version, category: t.category, description: t.description,
    inputs: t.inputs.map((p) => [p.name, p.type]), outputs: t.outputs.map((p) => [p.name, p.type]),
    parameters: t.parameters.map((p) => [p.name, String(p.default ?? '')]), set: [['file', 'pack:musescore-general'], ['program', '24']],
  };
  const card = blockCard(gm);
  assert.equal(card.badge, 'Instrument');
  assert.equal(card.type, 'gm');
  assert.match(card.summary, /^Plays the notes it receives with a General MIDI program/);
  assert.deepEqual(card.ins, [{ label: 'notes · midi', type: 'midi' }]);
  assert.deepEqual(card.outs.slice(0, 3).map((o) => o.label), ['audio', 'send · audio', 'chorus · audio']);
  assert.deepEqual(card.params.slice(0, 2).map((p) => `${p.name}=${p.full}`), ['file=pack:musescore-general', 'program=24'], 'the whole value stays with the cut one');
  assert.ok(card.params.some((p) => p.name === 'limiter' && !p.set));
});

test('a deesser with model mda shows the model and its drive first on its card', async () => {
  const { readFile } = await import('node:fs/promises');
  const t = JSON.parse(await readFile(new URL('../../../spec/templates/deesser.json', import.meta.url), 'utf8'));
  const card = blockCard({
    id: t.id, title: t.title, version: t.version, category: t.category, description: t.description,
    inputs: t.inputs.map((p) => [p.name, p.type]), outputs: t.outputs.map((p) => [p.name, p.type]),
    parameters: t.parameters.map((p) => [p.name, p.default ?? '']), set: [['model', 'mda'], ['drive', '6 dB']],
  });
  assert.equal(card.badge, 'Effect');
  assert.deepEqual(card.params.slice(0, 2).map((p) => `${p.name}${p.set ? '*' : ''}=${p.value}`), ['model*=mda', 'drive*=6 dB']);
  assert.equal(card.params.find((p) => p.name === 'model').fallback, 'ample');
});

test('the card of talkbox shows the carrier and the voice as two audio inputs, and the badge Effect', () => {
  const card = blockCard({
    id: 'talkbox', title: 'Talkbox', version: '1.0', category: 'Effects',
    description: 'Makes a synth speak: the voice on the modulator input is analysed by linear prediction in overlapping windows. A port of the mda TalkBox.',
    inputs: [['audio', 'audio'], ['modulator', 'audio']], outputs: [['audio', 'audio']],
    parameters: [['level', 'matched'], ['limit', 'off']], set: [['level', 'raw']],
  });
  assert.equal(card.badge, 'Effect');
  assert.deepEqual(card.ins.map((p) => p.label), ['audio', 'modulator · audio']);
  assert.deepEqual(card.params.map((p) => p.name), ['level', 'limit'], 'the written option first');
});
