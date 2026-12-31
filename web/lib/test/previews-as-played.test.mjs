// A preview of the browser plays a block with the words of its version (AmpleVersions.ForBuild), as the build does: the keys and the Play of the piano roll, the keyboard,
// and the live effects of a panel, of an automation and of a component. The modules of the page run here with a stand-in for the page itself.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { playedNode } from '../ample-steps.mjs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';
import { humanizeMidiEvents } from '../clientside-midi-humanize.mjs';
import { renderSeed } from '../stable-rng.mjs';
import { SOUND_LEGACY } from '../sound-words.mjs';

const root = new URL('../../../', import.meta.url);
/** Anything the page has: every property is there, every call gives another one. */
const thing = () => new Proxy(function () {}, {
  get: (own, key) => { if (key === Symbol.toPrimitive) return () => ''; if (key === Symbol.iterator) return function* () {}; return key === 'then' ? undefined : own[key] ?? thing(); },
  set: (own, key, value) => { own[key] = value; return true; },
  apply: () => thing(), construct: () => thing(),
});
/** An audio context whose worklets load at once. */
const context = () => Object.assign(thing(), { sampleRate: 44100, currentTime: 0, state: 'running', audioWorklet: { addModule: async () => {} } });
const sent = [];   // what the worklets of the voices are told: { voice, type, ... }
class Worklet { constructor(_context, name) { this.port = { postMessage: (message) => sent.push({ voice: name, ...message }) }; } connect() {} disconnect() {} }
Object.assign(globalThis, {
  document: thing(), window: globalThis, Audio: thing(), HTMLElement: class {}, ResizeObserver: thing(), MutationObserver: thing(), AudioWorkletNode: Worklet,
  localStorage: { getItem: () => null, setItem() {}, removeItem() {} }, addEventListener() {}, removeEventListener() {}, matchMedia: () => thing(), location: new URL('http://localhost/'),
  history: thing(), AudioContext: class { constructor() { return context(); } },
});
// the exciter samples of the modal block come from the server
globalThis.fetch = async (url) => {
  if (String(url).includes('modal')) return new Response(readFileSync(new URL('src/Ample.Audio/Instruments/ModalSamples.bin', root)));
  return String(url).includes('/api/control/seed') ? new Response('{"seed":{"value":"7"}}') : new Response('', { status: 404 });
};

const { S } = await import('../../app/store.js');
const { createRollPreview } = await import('../../app/roll-preview.js');

/** The roll of a clip that feeds `blocks`, one after another, in a song of `ample`. */
async function roll(ample, ...blocks) {
  const nodes = [{ id: 'clip', tpl: 'midi-clip', title: 'clip', params: {}, parts: [] }, ...blocks.map((b, i) => ({ id: 'b' + i, title: 'b' + i, parts: [], ...b }))];
  const links = nodes.slice(1).map((n, i) => ({ from: nodes[i].id, to: n.id, type: 'midi', inName: 'notes' }));
  S.doc = { text: '', blocks: [], project: { ample, tempo: 120 } };
  S.moduleStack = ['x']; S.moduleFlat = { nodes, links };
  const preview = createRollPreview('clip', 1000, () => {});
  await preview.prepare();
  return preview;
}
/** A note over the bar line as the roll has it: two pieces with one tie. */
const tied = [{ index: 0, at: 3000, length: 1000, pitch: 60, velocity: 96, tie: 1 }, { index: 1, at: 4000, length: 1000, pitch: 60, velocity: 96, tie: 1 }];

test('a key of the roll plays a synth of ample 1 with the word that 0.1.32 read', async () => {
  for (const [ample, wave] of [[1, 'saw'], [4, 'Sawtooth']]) {
    sent.length = 0;
    const preview = await roll(ample, { tpl: 'synth', params: { wave: 'Sawtooth' } });
    preview.schedule(context(), thing(), { pitch: 60, velocity: 96, duration: 0.5 }, 0, 120);
    await new Promise((resolve) => setTimeout(resolve, 20));
    assert.equal(sent.find((m) => m.voice === 'ample-synth' && m.type === 'settings')?.params.wave, wave, `ample ${ample}`);
  }
});

test('a key of the roll and of the keyboard plays a modal of ample 1 to 3 with the loop of its bow, and of ample 4 without', async () => {
  const { keysTarget } = await import('../../app/keys-play.js');
  for (const [ample, loop] of [[1, SOUND_LEGACY], [3, SOUND_LEGACY], [4, undefined]]) {
    sent.length = 0;
    const preview = await roll(ample, { tpl: 'modal', params: { damping: '60 %' } });
    preview.schedule(context(), thing(), { pitch: 84, velocity: 96, duration: 0.5 }, 0, 120);
    await new Promise((resolve) => setTimeout(resolve, 20));
    assert.equal(sent.find((m) => m.type === 'settings')?.params['bow-loop'], loop, `the roll, ample ${ample}`);
    S.sel = 'b0';
    assert.equal(keysTarget().node.params['bow-loop'], loop, `the keyboard, ample ${ample}`);
  }
});

test('the pieces of a tied note are struck again where the build strikes them, and are one note elsewhere', async () => {
  const lengths = async (ample, tpl, params = {}) => (await roll(ample, { tpl, params })).transform(tied).map((n) => [n.at, n.length, n.index]);
  const pieces = [[3000, 1000, 0], [4000, 1000, 0]], one = [[3000, 2000, 0]];   // the index is that of the note, so a selection keeps every piece
  assert.deepEqual(await lengths(1, 'sampler'), pieces);
  assert.deepEqual(await lengths(1, 'piano'), pieces);
  assert.deepEqual(await lengths(4, 'sampler'), one);
  assert.deepEqual(await lengths(4, 'piano'), one);
  assert.deepEqual(await lengths(4, 'sampler', { ties: 'restrike' }), pieces);
  assert.deepEqual(await lengths(1, 'synth'), one);
});

test('a tied note is one note after the effects, and its pieces go through them as in the build', async () => {
  const chord = await roll(1, { tpl: 'transpose', params: { semitones: '12' } }, { tpl: 'synth', params: {} });
  assert.deepEqual(chord.transform(tied).map((n) => [n.at, n.length, n.pitch]), [[3000, 2000, 72]]);
  const other = [tied[0], { ...tied[1], at: 4500 }];   // the second piece does not begin where the first ends: it is struck
  assert.equal(chord.transform(other).length, 2);
});

test('an effect of a panel, an automation or a component has the values of its version', () => {
  const values = (ample, tpl, params, more = {}) => playedNode({ tpl, params, ...more }, { ample }).params;
  assert.equal(values(1, 'tremolo', { shape: 'Square' }).shape, 'sine');
  assert.equal(values(4, 'tremolo', { shape: 'Square' }).shape, 'Square');
  assert.equal(values(4, 'tremolo', { shape: 'Square' }, { ampleVersion: 1 }).shape, 'sine', 'a component file of ample 1 in a song of ample 4');
  assert.equal(values(1, 'filter', { type: 'LP' }).type, 'lowpass');
  assert.deepEqual(playedNode(playedNode({ tpl: 'tremolo', params: { shape: 'Square' } }, { ample: 1 }), { ample: 1 }).params, values(1, 'tremolo', { shape: 'Square' }));
});

test('a block of each version has the values of the table that the build is held to (PlayedBlocksTests)', () => {
  const { blocks } = JSON.parse(readFileSync(new URL('spec-tests/played-blocks/cases.json', root), 'utf8'));
  assert.ok(blocks.length >= 60);
  for (const { type, version, params, played, unheard } of blocks) {
    assert.deepEqual(playedNode({ tpl: type, params }, { ample: version }).params, { ...played, ...unheard }, `${type}, ample ${version}`);
  }
});

test('a key of a synth with sections is rendered by the twin of its engine and never sent to the live 1.x voice', async () => {
  const text = 'composition "s" { ample 4  tempo 120  master-seed 7 }\nsynth b0 {\n  osc 1 { wave saw  phase-mode random }\n'
    + '  osc 2 { wave white  level -12 dB }\n  amp { attack 5 ms  release 50 ms }\n}\n';
  const note = { pitch: 69, velocity: 96, length: 1000 };
  const preview = await roll(4, { tpl: 'synth', params: {}, hasSections: true });
  Object.assign(S, { tpl: { synth: { sections: JSON.parse(readFileSync(new URL('spec/templates/synth.json', root), 'utf8')).sections } } });
  Object.assign(S.doc, { text, blocks: [{ name: 'b0', line: 1 }] });
  sent.length = 0;
  const made = [], ctx = Object.assign(context(), { createBuffer: (channels, frames) => ({ numberOfChannels: channels, length: frames, copyToChannel: (data) => made.push(data) }) });
  assert.equal(preview.schedule(ctx, thing(), { ...note, duration: 0.5 }, 0, 120), false, 'the first key is the sketch voice, while the key is made');
  assert.ok(await preview.warm(ctx, note, 120), 'the key is not made');
  assert.ok(made[0].some((v) => Math.abs(v) > 0.05), 'the key is silent');
  // its random phase and noise are those of the build: a synth is seed-free (BuildEngine.IsSeedFree), whatever seed the control route tells
  const song = { lines: text.split('\n'), header: 1, block: 'b0', specs: S.tpl.synth.sections, rate: 44100, firstBar: 1, bars: 4, samplesPerBar: 88200, bpm: 120 };
  const inSong = renderSynth2Channels({ ...song, notes: [{ bar: 1, beat: 0, beats: 1, pitch: 69, velocity: 96 }], seed: renderSeed('synth', 7, 'b0') });
  assert.equal(made[0].reduce((most, v, i) => Math.max(most, Math.abs(v - inSong.left[i])), 0), 0, 'the key is not the sound of the build');
  assert.equal(preview.schedule(ctx, thing(), { ...note, duration: 0.5 }, 0, 120), true);
  assert.equal(preview.choice.kind, 'synth2');
  assert.deepEqual(sent.filter((m) => m.voice === 'ample-synth'), []);
});

test('a humanize draws for the notes in the order they are written, as the build does', async () => {
  const rows = [67, 60, 64].map((pitch, index) => ({ index, at: 0, length: 1000, pitch, velocity: 90 }));   // a chord that is not written from low to high
  const preview = await roll(4, { tpl: 'midi-humanize', params: { velocity: '10', timing: '20' } }, { tpl: 'mda-piano', params: {} });
  const written = { notes: rows.map((n) => ({ bar: 1, beat: 0, beats: 1, pitch: n.pitch, velocity: n.velocity })) };
  const build = humanizeMidiEvents(written, playedNode({ tpl: 'midi-humanize', params: { velocity: '10', timing: '20' } }, { ample: 4 }).params, '7').notes;
  assert.equal(new Set(build.map((n) => n.velocity)).size, 3, 'the three draws are the same: this proves nothing');
  assert.deepEqual(preview.transform(rows).map((n) => [n.pitch, n.velocity]), build.map((n) => [n.pitch, n.velocity]));
  // the pieces of a tied note come back in the order of the text too, with the higher voice written first
  const two = [...tied.map((n) => ({ ...n, pitch: 72, tie: 2 })), ...tied].map((n, index) => ({ ...n, index }));
  assert.deepEqual((await roll(4, { tpl: 'sampler', params: {} })).transform(two).map((n) => [n.pitch, n.length, n.index]), [[72, 2000, 0], [60, 2000, 2]]);
});

const pcm = (frames) => {
  const bytes = Buffer.alloc(44 + frames * 2);
  bytes.write('RIFF', 0); bytes.writeUInt32LE(36 + frames * 2, 4); bytes.write('WAVEfmt ', 8); bytes.writeUInt32LE(16, 16); bytes.writeUInt16LE(1, 20); bytes.writeUInt16LE(1, 22);
  bytes.writeUInt32LE(44100, 24); bytes.writeUInt32LE(88200, 28); bytes.writeUInt16LE(2, 32); bytes.writeUInt16LE(16, 34); bytes.write('data', 36); bytes.writeUInt32LE(frames * 2, 40);
  for (let i = 0; i < frames; i++) bytes.writeInt16LE(Math.round(Math.sin(i * 0.05) * 12000), 44 + i * 2);
  return bytes;
};
for (const [tpl, first, later] of [['synth', 'osc 1 { wave sine }', 'osc 1 { wave saw }'],
  ['sampler', 'zone 1 { file a.wav  keys 0-127  root 60 }', 'zone 1 { file a.wav  keys 0-127  root 72 }']]) {
  test(`a key of a ${tpl} with sections that waits for its turn has the sound of the text it was asked for`, async () => {
    const outside = globalThis.fetch;
    globalThis.fetch = async (url) => (String(url).includes('a.wav') ? new Response(pcm(20000)) : outside(url));
    try {
      const sections = JSON.parse(readFileSync(new URL(`spec/templates/${tpl}.json`, root), 'utf8')).sections;
      const text = (line) => `composition "s" { ample 4  tempo 120 }\n${tpl} b0 {\n  ${line}\n  amp { attack 5 ms  release 50 ms }\n}\n`;
      const open = async (line) => {
        const preview = await roll(4, { tpl, params: {}, hasSections: true });
        Object.assign(S, { tpl: { [tpl]: { sections } } });
        Object.assign(S.doc, { text: text(line), blocks: [{ name: 'b0', line: 1 }] });
        return preview;
      };
      const ctx = Object.assign(context(), { createBuffer: (channels, frames) => {
        const data = []; return { numberOfChannels: channels, length: frames, data, copyToChannel: (d) => data.push(d) };
      } });
      const key = (pitch) => ({ pitch, velocity: 96, length: 1000 });
      const apart = (a, b) => a.data[0].reduce((most, v, i) => Math.max(most, Math.abs(v - (b.data[0][i] ?? 0))), 0);
      const wanted = await (await open(first)).warm(ctx, key(64), 120), other = await (await open(later)).warm(ctx, key(64), 120);
      assert.ok(wanted && other && apart(wanted, other) > 0.05, 'the two texts give the same sound: this proves nothing');
      const preview = await open(first), jobs = [60, 62, 64].map((pitch) => preview.warm(ctx, key(pitch), 120));   // two are made, the third waits
      S.doc.text = text(later);
      const made = (await Promise.all(jobs))[2];
      assert.equal(apart(made, wanted), 0, 'the key has the sound of the later text');
      S.doc.text = text(first);   // undone: the kept key is that of this text
      assert.equal(preview.cached(ctx, key(64), 120), true);
    } finally { globalThis.fetch = outside; }
  });
}

// Who plays a block in the browser outside the board's own chain. A file that is new here takes its values from playedNode (or playedParams), or it says why not.
const PLAYERS = /\b(liveEffectGraph|playLivePreview|updateLivePreview|replaceLivePreviewImpulse|liveInstrumentOf|synthLive|pianoLive|physicalLive|llamaLive|masterAudioBuffer)\(/;
const WITHOUT = {
  'llama-live.js': 'a voice: it gets its values', 'physical-live.js': 'a voice: it gets its values',
  'piano-live.js': 'a voice: it gets its values', 'synth-live.js': 'a voice: it gets its values', 'player.js': 'the player: it passes the values on',
  'studio/preview/audio.js': 'the effects: they get their values', 'live-parity.js': 'plays the references of the current version',
  'keys-chain.js': 'the values come from live-chain.js (liveParamsOf)',
};
test('every player of a block in web/app takes its values as the build plays them', () => {
  const files = execFileSync('git', ['ls-files', 'web/app/*.js'], { cwd: fileURLToPath(root), encoding: 'utf8' }).trim().split('\n');
  const players = files.map((file) => ({ name: file.replace('web/app/', ''), text: readFileSync(new URL(file, root), 'utf8') })).filter((f) => PLAYERS.test(f.text));
  assert.ok(players.length >= 14, `only ${players.length} players found`);
  const raw = players.filter((f) => !WITHOUT[f.name] && !/\b(playedNode|playedParams)\(/.test(f.text)).map((f) => f.name);
  assert.deepEqual(raw, [], 'these play the values as written: take them from playedNode(node, project)');
  for (const name of Object.keys(WITHOUT)) assert.ok(players.some((f) => f.name === name), `${name} is on the list and plays no block`);
  // the values as written next to a player, in the forms this fault had
  const written = players.flatMap((f) => f.text.split('\n').map((line, i) => [f.name, i + 1, line]))
    .filter(([, , line]) => /liveEffectGraph\([^\n]*\b(state\.liveParams|node\.params|n\.params),/.test(line) || /updateLivePreview\((state\.liveParams|params)\)/.test(line));
  assert.deepEqual(written.filter(([name]) => !WITHOUT[name]).map(([name, line]) => `${name}:${line}`), []);
});
