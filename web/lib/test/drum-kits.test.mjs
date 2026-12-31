import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync, existsSync, statSync } from 'node:fs';
import { renderKitChannels, KIT_NAMES, folderNames, setName } from '../drum-kits.mjs';
import { kitOf, isFolderKit } from '../clientside-drums.mjs';
import { loadFolderData, parseName } from '../drum-sample-set.mjs';
import { sfzDrumKit, MissingFile } from '../sfz-twin.mjs';
import { songBlocks, neededFiles, synthRequests, sectionFolders, songOf } from '../drum-sources.mjs';
import { missingKit } from '../drum-kits.mjs';
import { playParams } from '../drum-grid.mjs';
import { CURRENT_AMPLE } from '../drum-kit-names.mjs';
import { synthAtNote } from '../drum-synth-sound.mjs';
import { deviationDb } from '../dsp-conformance.mjs';

// the vectors are made by the server (tools/gen-dsp-vectors.mjs): a song per kit and one case per feature of a drums block
const FIXTURES = new URL('../../../spec-tests/drum-kit-folders/', import.meta.url);
const SYNTH_SECTIONS = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8')).sections;

// the sample folder routes, read from the fixture folders: a project folder, or a pack: folder of the installed packs
async function fixtureSets(params, kit, rate, voices = []) {
  const sets = new Map();
  for (const folder of [...folderNames(params, kit && isFolderKit(kit) ? kit : null), ...sectionFolders(voices).map(setName)]) {
    if (folder.endsWith('.sfz')) {   // an SFZ kit of the project: the file route gives its text, includes and samples
      const files = {};
      for (let asked = 0; asked < 100; asked++) {
        try { sets.set(folder, sfzDrumKit({ files, rate }, folder)); break; } catch (error) {
          if (!(error instanceof MissingFile)) throw error;
          files[error.path] = new Uint8Array(readFileSync(new URL(`project/${error.path}`, FIXTURES)));
        }
      }
      continue;
    }
    if (folder.endsWith('.ampledrum')) {   // the voices route: the text of the file
      const file = new URL(`project/${folder}`, FIXTURES);
      if (existsSync(file)) sets.set(folder, { folder, voicesText: readFileSync(file, 'utf8') });
      continue;
    }
    const dir = new URL(folder.startsWith('pack:') ? `audio-packs/${folder.slice(5)}/` : `project/${folder}/`, FIXTURES);
    if (!existsSync(dir)) continue;   // a folder that is not there: the loader reports it and its lanes are silent
    const names = readdirSync(dir).filter((n) => n.endsWith('.wav')).map((n) => n.slice(0, -4)).sort((a, b) => (a + '.wav' < b + '.wav' ? -1 : 1));
    const settings = existsSync(new URL('set.json', dir)) ? readFileSync(new URL('set.json', dir), 'utf8') : null;
    const made = await loadFolderData(folder, { settings, names }, async (n) => new Uint8Array(readFileSync(new URL(`${n}.wav`, dir))), rate);
    sets.set(folder, made.data);
  }
  return sets;
}

// the parameters of a plain block of the song, as the server reads them: a line with a name and a value
function blockParams(text, name) {
  const block = songBlocks(text).get(name), lines = text.split('\n'), params = {};
  for (let i = block.header + 1; i < lines.length && lines[i].trim() !== '}'; i++) {
    const m = /^\s+([a-z][\w-]*)\s+(.+?)\s*$/.exec(lines[i]);
    if (m) params[m[1]] = m[2];
  }
  return params;
}

// what the song around the drums block gives the browser: the text, the voice sections, the files and the synth sounds at a note
async function contextOf(vector) {
  const text = songOf(vector), block = songBlocks(text).get('fx'), files = new Map(), synth = new Map();
  for (const path of neededFiles(text, { ...vector.params, kit: vector.kit }, block.voices)) {
    const file = new URL(`project/${path}`, FIXTURES);
    files.set(path, existsSync(file) ? readFileSync(file, 'utf8') : null);
  }
  for (const request of synthRequests(text, block.voices, vector.sampleRate)) {
    // a synth with sections (osc, amp ...) is the synth 2.0 of the twin, the others the plain synth
    const lines = text.split('\n'), header = songBlocks(text).get(request.block).header;
    const sections = lines.slice(header + 1).findIndex((l) => /^\s+(osc|amp)\s/.test(l)) >= 0 ? { lines, header, specs: SYNTH_SECTIONS } : null;
    const sound = synthAtNote({ block: { name: request.block, params: blockParams(text, request.block), sections }, pitch: request.pitch, frames: request.frames, rate: vector.sampleRate });
    synth.set(`${request.block}|${request.pitch}|${request.frames}`, sound);
  }
  return { text, voices: block.voices, files, synth, block: 'fx', version: vector.ample ?? CURRENT_AMPLE };   // as gen-dsp-vectors drumsSong writes it
}

// the synth twin is not sample for sample: a case that plays a synth block at a note may be this far from the server (dB of the difference against the server sound)
const SYNTH_LIMIT_DB = { 'drumkit:ample-circuit:voice-sections-synth-at-note': -82 };

async function compare(name, vector) {
  const bars = Array.from({ length: vector.bars }, (_, k) => 1 + k);
  const params = playParams({ ...vector.params, kit: vector.kit }, vector.ample ?? CURRENT_AMPLE), kit = kitOf(params);
  const context = await contextOf(vector);
  if (missingKit(kit, context)) {   // a kit made of voices that is not found: the engine plays silence (AMP1129)
    for (const channel of vector.channels) assert.ok(Buffer.from(channel, 'base64').every((b) => b === 0), `${name}: silence`);
    return;
  }
  const folderSets = await fixtureSets(params, kit, vector.sampleRate, context.voices);
  if (kit && isFolderKit(kit) && !folderSets.has(setName(kit))) {   // the kit is not found: the engine plays silence (AMP1129), the browser asks the server
    for (const channel of vector.channels) assert.ok(Buffer.from(channel, 'base64').every((b) => b === 0), `${name}: silence`);
    return;
  }
  const mine = renderKitChannels({ kit, folderSets, context, params, seed: vector.seed, sampleRate: vector.sampleRate, firstBar: 1, bars: vector.bars, activeBars: bars });
  assert.equal(mine.length, vector.channels.length, `${name}: channels`);
  mine.forEach((channel, c) => {
    const bytes = Buffer.from(vector.channels[c], 'base64'), server = new Int16Array(bytes.buffer, bytes.byteOffset, bytes.byteLength / 2);
    assert.equal(channel.length, server.length, name);
    if (SYNTH_LIMIT_DB[name] !== undefined) {
      const dB = deviationDb([Float32Array.from(server, (x) => x / 32768)], [Float32Array.from(channel, (x) => x / 32768)], vector.sampleRate);
      assert.ok(dB <= SYNTH_LIMIT_DB[name], `${name} channel ${c}: ${dB.toFixed(1)} dB from the server (limit ${SYNTH_LIMIT_DB[name]})`);
      return;
    }
    let differing = 0, worst = 0;
    for (let i = 0; i < channel.length; i++) if (channel[i] !== server[i]) { differing++; worst = Math.max(worst, Math.abs(channel[i] - server[i])); }
    assert.equal(differing, 0, `${name} channel ${c}: ${differing} samples differ from the server, by up to ${worst}`);
  });
}

test('every built-in kit plays the song of beat-A and beat-B sample for sample as the server renders it (conformance vectors)', async () => {
  const { loadVectors } = await import('../dsp-conformance.mjs');
  const sources = loadVectors().sources || {};
  const names = Object.keys(sources).filter((name) => name.startsWith('drumkit:') && name.endsWith(':song'));
  assert.deepEqual(names.map((n) => n.split(':')[1]).sort(), [...KIT_NAMES].sort());
  for (const name of names) await compare(name, sources[name]);
});

test('every feature of a drums block with a kit plays sample for sample as the server renders it (conformance vectors)', async () => {
  const { loadVectors } = await import('../dsp-conformance.mjs');
  const sources = loadVectors().sources || {};
  const { DRUM_KIT_FEATURES } = await import('../../../tools/gen-dsp-vectors.mjs');
  for (const feature of Object.keys(DRUM_KIT_FEATURES)) {
    const name = `drumkit:${DRUM_KIT_FEATURES[feature].kit}:${feature}`;
    assert.ok(sources[name], `${name} is missing: run node tools/vectors-sync.mjs`);
    await compare(name, sources[name]);
  }
});

test('a layer file without a round robin suffix is round robin 1 (SampleName.Parse)', () => {
  assert.deepEqual(parseName('snare_v2'), { name: 'snare', layer: 2, rr: 1 });
  assert.deepEqual(parseName('snare_v12'), { name: 'snare', layer: 12, rr: 1 });
  assert.deepEqual(parseName('snare_r2'), { name: 'snare', layer: 1, rr: 2 });
  assert.deepEqual(parseName('snare_v3_r2'), { name: 'snare', layer: 3, rr: 2 });
  assert.deepEqual(parseName('snare_v0'), { name: 'snare_v0', layer: 1, rr: 1 });
  assert.deepEqual(parseName('kick_r1000'), { name: 'kick_r1000', layer: 1, rr: 1 });
  assert.deepEqual(parseName('hat-open'), { name: 'hat-open', layer: 1, rr: 1 });
});
