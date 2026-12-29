import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { FREE_WITHOUT_LICENCE, batches, baseOf, defaultPacksFolder, inside, licenceIsFree, midiOf, noteName, planSet, safeName, sfzText, wavFrames } from './fetch-audio-packs.mjs';


/** The one sentence every public text of a pack without a licence text carries (packs.json, the catalog, THIRD-PARTY-NOTICES.md). */
const ADVICE = 'AMPLE does not give legal advice: check the terms yourself before you use or release music with these samples.';
const tool = path.join(path.dirname(fileURLToPath(import.meta.url)), 'fetch-audio-packs.mjs');
const names = (set, tree) => planSet(tree, set).files.map((f) => f.name);

test('plain rules behave as before: first match wins, captures lower-cased', () => {
  const set = { files: [{ from: 'a/(K)ick\\.flac', to: '$1' }, { from: 'a/Kick\\.flac', to: 'kick' }, { from: 'a/(K)ick\\.flac', to: '$1' }] };
  assert.deepEqual(names(set, ['a/Kick.flac']), ['k', 'kick']);
});

test('layers and round robins are sorted and re-indexed 1-based, whatever the source numbers or order', () => {
  const tree = ['k_vl6_rr3.flac', 'k_vl4_rr9.flac', 'k_vl4_rr2.flac', 'k_vl6_rr1.flac', 'k_vl1_rr1.flac'];
  const set = { files: [{ from: 'k_vl(\\d+)_rr(\\d+)\\.flac', to: 'kick{vl}{rr}', vlGroup: 1, rrGroup: 2 }] };
  const plan = planSet(tree, set);
  assert.deepEqual(plan.files.map((f) => `${f.name}=${f.file}`).sort(), [
    'kick=k_vl1_rr1.flac', 'kick_v2=k_vl4_rr2.flac',
    'kick_v2_r2=k_vl4_rr9.flac', 'kick_v3=k_vl6_rr1.flac', 'kick_v3_r2=k_vl6_rr3.flac',
  ].sort());
  assert.deepEqual(plan.meta, { layersOffered: 3, layersTaken: 3, roundRobinsTaken: 2 });
  assert.deepEqual(planSet([...tree].reverse(), set).files, plan.files);
});

test('layerMap picks source layers, rrTake caps round robins, offers is kept', () => {
  const tree = ['k_vl1_rr1.flac', 'k_vl2_rr1.flac', 'k_vl2_rr2.flac', 'k_vl3_rr1.flac'];
  const set = { offers: { layers: 6 }, files: [{ from: 'k_vl(\\d+)_rr(\\d+)\\.flac', to: 'kick{vl}{rr}', vlGroup: 1, rrGroup: 2, layerMap: [3, 2], rrTake: 1 }] };
  const plan = planSet(tree, set);
  assert.deepEqual(plan.files.map((f) => f.name), ['kick', 'kick_v2']);
  assert.deepEqual(plan.files.map((f) => f.file), ['k_vl2_rr1.flac', 'k_vl3_rr1.flac']);
  assert.equal(plan.meta.layersOffered, 6);
});

test('licence guard and batching', () => {
  assert.ok(licenceIsFree('CC0 1.0 (public domain dedication)'));
  assert.ok(licenceIsFree('Public Domain'));
  assert.ok(!licenceIsFree('Creative Commons Attribution 4.0'));
  assert.ok(!licenceIsFree(undefined));
  assert.ok(!licenceIsFree('No licence text', 'some-pack'));
  assert.ok(licenceIsFree('No licence text', 'tr-808'));
  const b = batches(Array.from({ length: 100 }, (_, i) => `path/to/file-${i}.flac`), 200);
  assert.ok(b.length > 5 && b.every((x) => x.join('   ').length <= 200) && b.flat().length === 100);
});

test('the default destination is the user-level AMPLE audio-packs folder', () => {
  const localAppData = ['C:', 'Users', 'Test', 'AppData', 'Local'].join('\\');   // a Windows-style example folder, written in parts
  assert.equal(defaultPacksFolder({ LOCALAPPDATA: localAppData }, 'win32'), path.join(localAppData, 'ample', 'audio-packs'));
  for (const platform of ['win32', 'linux', 'darwin']) {
    assert.equal(defaultPacksFolder({ AMPLE_HOME: 'custom-home', LOCALAPPDATA: 'C:\\ignored', HOME: '/srv/t' }, platform), path.join('custom-home', 'audio-packs'));
  }
});

test('on Linux and a Mac the destination is the folder where .NET, and so AMPLE, looks', () => {
  const tail = path.join('ample', 'audio-packs');
  assert.equal(defaultPacksFolder({ HOME: '/srv/t' }, 'linux'), path.join('/srv/t', '.local', 'share', tail));
  assert.equal(defaultPacksFolder({ HOME: '/srv/t', XDG_DATA_HOME: '/data' }, 'linux'), path.join('/data', tail));
  assert.equal(defaultPacksFolder({ HOME: '/srv/t', XDG_DATA_HOME: 'relative' }, 'linux'), path.join('/srv/t', '.local', 'share', tail));
  assert.equal(defaultPacksFolder({ HOME: '/srv/t' }, 'darwin'), path.join('/srv/t', 'Library', 'Application Support', tail));
});

test('the SoundFont goes to the same folder as the packs', () => {
  const env = { PATH: process.env.PATH, SystemRoot: process.env.SystemRoot, HOME: '/nowhere', AMPLE_HOME: fs.mkdtempSync(path.join(os.tmpdir(), 'ample-home-')) };
  try {
    const script = path.join(path.dirname(tool), 'fetch-gm-soundfont.mjs');
    assert.throws(() => execFileSync(process.execPath, [script, '--verify'], { env, stdio: 'pipe' }), /required asset is missing/);
    assert.ok(fs.existsSync(path.join(env.AMPLE_HOME, 'audio-packs', 'licensed', 'musescore-general', 'fetch-gm-soundfont-metrics.tsv')));
  } finally {
    fs.rmSync(env.AMPLE_HOME, { recursive: true, force: true });
  }
});

test('every entry of the real packs.json is structurally sound (no network: catches typos before a fetch attempt)', () => {
  const manifestPath = path.join(path.dirname(tool), '..', 'audio-packs', 'packs.json');
  const manifest = JSON.parse(fs.readFileSync(manifestPath, 'utf8'));
  assert.ok(Array.isArray(manifest.packs) && manifest.packs.length > 0, 'packs.json must list at least one pack');
  const ids = new Set();
  for (const pack of manifest.packs) {
    const where = `pack "${pack.id ?? '(no id)'}"`;
    assert.ok(pack.id && typeof pack.id === 'string', `${where}: id is required`);
    assert.ok(!ids.has(pack.id), `${where}: id is not unique`);
    ids.add(pack.id);
    assert.ok(['free', 'licensed', 'unverified'].includes(pack.tier), `${where}: tier must be free, licensed or unverified`);
    assert.ok(pack.title && pack.repo && pack.url && pack.author && pack.note, `${where}: title, repo, url, author and note are required`);
    assert.ok(pack.license && typeof pack.license === 'string', `${where}: license text is required`);
    if (pack.tier === 'free') {
      assert.ok(licenceIsFree(pack.license, pack.id), `${where}: tier free but the license does not say CC0 or public domain (or FREE_WITHOUT_LICENCE) - move it`);
    }
    assert.ok(['cc0', 'free', 'credit'].includes(pack.licenseKind), `${where}: licenseKind must be cc0, free or credit`);
    assert.equal(pack.licenseKind === 'credit', pack.tier === 'licensed', `${where}: licenseKind credit is the tier licensed`);
    if (pack.licenseKind === 'cc0') assert.ok(licenceIsFree(pack.license), `${where}: licenseKind cc0 needs a CC0 or public domain licence text`);
    // FREE_WITHOUT_LICENCE is the only way in for a free pack without a CC0 text: licenseKind free and that list go together
    assert.equal(FREE_WITHOUT_LICENCE.includes(pack.id), pack.licenseKind === 'free', `${where}: licenseKind free goes with FREE_WITHOUT_LICENCE`);
    if (pack.licenseKind === 'free') assert.ok(pack.license.includes(ADVICE), `${where}: a pack without a licence text carries the sentence of no legal advice`);
    assert.ok(pack.licenseFile && typeof pack.licenseFile === 'string', `${where}: licenseFile is required`);
    assert.ok(Array.isArray(pack.sets) && pack.sets.length > 0, `${where}: at least one set is required`);
    const setNames = new Set();
    for (const set of pack.sets) {
      const setWhere = `${where}, set "${set.name ?? '(no name)'}"`;
      assert.ok(set.name && typeof set.name === 'string', `${setWhere}: name is required`);
      assert.ok(!setNames.has(set.name), `${setWhere}: set name is not unique within the pack`);
      setNames.add(set.name);
      assert.ok(Array.isArray(set.files) && set.files.length > 0, `${setWhere}: at least one file rule is required`);
      for (const rule of set.files) {
        const ruleWhere = `${setWhere}, rule "${rule.from}"`;
        assert.ok(rule.from && typeof rule.from === 'string', `${setWhere}: every rule needs "from"`);
        assert.doesNotThrow(() => new RegExp(`^${rule.from}$`), `${ruleWhere}: "from" is not a valid regular expression`);
        assert.ok(rule.to && typeof rule.to === 'string', `${ruleWhere}: "to" is required`);
      }
    }
  }
});

test('dry run against a local git repository: counts, sizes, maxMB refusal, free-tier licence refusal, nothing written', () => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-fetch-'));
  const src = path.join(tmp, 'src');
  fs.mkdirSync(src);
  for (const f of ['k_vl1_rr1', 'k_vl2_rr1', 'k_vl2_rr2']) fs.writeFileSync(path.join(src, `${f}.flac`), Buffer.alloc(1048576 / 2));
  const git = (...a) => execFileSync('git', ['-c', 'user.name=t', '-c', 'user.email=t' + String.fromCharCode(64) + 'example.test', ...a], { cwd: src, stdio: 'pipe' });
  git('init', '-q');
  git('add', '.');
  git('commit', '-q', '-m', 'x');
  const pack = (over) => ({ id: 'p', tier: 'free', title: 'T', repo: 'src', url: 'u', license: 'CC0 1.0', author: 'a', note: 'n', sets: [{ name: 's', files: [{ from: 'k_vl(\\d+)_rr(\\d+)\\.flac', to: 'kick{vl}{rr}', vlGroup: 1, rrGroup: 2 }] }], ...over });
  const run = (p, ...args) => {
    const json = path.join(tmp, 'packs.json');
    fs.writeFileSync(json, JSON.stringify({ packs: [p] }));
    const env = { ...process.env, AMPLE_PACKS_JSON: json, AMPLE_PACK_BASE: `${tmp}${path.sep}`, AMPLE_PACK_CACHE: path.join(tmp, 'cache'), AMPLE_PACK_OUT: path.join(tmp, 'out') };
    try { return { code: 0, out: execFileSync('node', [tool, '--dry-run', ...args], { env, stdio: 'pipe' }).toString() }; }
    catch (e) { return { code: e.status, out: `${e.stdout}${e.stderr}` }; }
  };
  const ok = run(pack({}));
  assert.equal(ok.code, 0, ok.out);
  assert.match(ok.out, /3 files, about 1\.5 MB/);
  assert.match(ok.out, /s: 3 source files planned/);
  assert.match(ok.out, /dry run, nothing written/);
  const over = run(pack({ maxMB: 1 }));
  assert.equal(over.code, 1);
  assert.match(over.out, /over maxMB 1/);
  const lic = run(pack({ license: 'CC BY 4.0' }));
  assert.equal(lic.code, 1);
  assert.match(lic.out, /refused, tier free/);
  assert.equal(run(pack({ tier: 'licensed', license: 'CC BY 4.0' }), '--no-sizes').out.includes('size unknown'), true);
  assert.equal(fs.existsSync(path.join(tmp, 'out')), false);
  fs.rmSync(tmp, { recursive: true, force: true });
});

test('a gain of a set goes into its set.json numbers, and a set without one has none', () => {
  const files = [{ from: 'a/kick\.flac', to: 'kick' }];
  assert.equal(planSet(['a/kick.flac'], { files, gain: 10 }).meta.gain, 10);
  assert.equal('gain' in planSet(['a/kick.flac'], { files }).meta, false);
});

test('the Big Rusty kit gets its gain when it plays, not in the pack set (its samples are recorded about 37 LUFS)', async () => {
  // a gain in packs.json would go into set.json and override the 13 dB the engine gives the kit (DrumKits.RustyGainDb, drum-sample-set.mjs)
  const manifest = JSON.parse(fs.readFileSync(path.join(path.dirname(tool), '..', 'audio-packs', 'packs.json'), 'utf8'));
  const pack = manifest.packs.find((p) => p.id === 'big-rusty-drums');
  assert.equal('gain' in pack.sets.find((s) => s.name === 'kit'), false);
  const { RUSTY_GAIN_CENTI_DB } = await import('../web/lib/drum-sample-set.mjs');
  assert.equal(RUSTY_GAIN_CENTI_DB, 1300);
});

test('note names: midiOf reads what noteName writes, flats included, and refuses anything else', () => {
  for (let m = 12; m < 128; m++) assert.equal(midiOf(noteName(m)), m);
  assert.equal(midiOf('bb3'), 58);
  assert.equal(midiOf('A#3'), 58);
  for (const bad of ['h3', 'c', 'c44', '', 'kick', 'c#4_v2']) assert.equal(midiOf(bad), null, bad);
  assert.equal(baseOf('a3_v2_r2'), 'a3');
  assert.equal(baseOf('c#4_r2'), 'c#4');
  assert.equal(baseOf('g3'), 'g3');
});

test('shift renames notes named an octave low, vlNames turns named layers into numbers', () => {
  const tree = ['spic/X_G2_v1_rr1.wav', 'spic/X_G2_v1_rr2.wav', 'spic/X_G2_v2_rr1.wav', 'spic/X_C6_v2_rr2.wav'];
  const set = { files: [{ from: 'spic/X_([A-G][0-9])_v([12])_rr([12])\\.wav', to: '$1{vl}{rr}', vlGroup: 2, rrGroup: 3, shift: 12 }] };
  // layers and round robins are re-indexed per note: a note with only layer 2, round robin 2 becomes the plain name
  assert.deepEqual(names(set, tree).sort(), ['c7', 'g3', 'g3_r2', 'g3_v2']);
  const arco = { files: [{ from: 'Y_([A-G][0-9])_([pf])\\.wav', to: '$1{vl}', vlGroup: 2, vlNames: ['p', 'f'] }] };
  const plan = planSet(['Y_A3_f.wav', 'Y_A3_p.wav', 'Y_A3_mf.wav', 'Y_C4_p.wav'], arco);
  assert.deepEqual(plan.files.map((f) => `${f.name}=${f.file}`).sort(), ['a3=Y_A3_p.wav', 'a3_v2=Y_A3_f.wav', 'c4=Y_C4_p.wav']);
  assert.equal(plan.meta.layersTaken, 2);
});

test('names that would leave the pack folder are refused, every spelling', () => {
  const folder = path.join(os.tmpdir(), 'ample-inside-test', 'set');
  for (const ok of ['a3.wav', 'c#4_v2_r2.wav', 'violin.sfz', 'set.json']) assert.equal(inside(folder, ok), path.join(folder, ok), ok);
  const bad = ['..', '.', '../a3.wav', '..\\a3.wav', 'sub/a3.wav', 'sub\\a3.wav', '/etc/x', 'C:\\x.wav', 'C:x.wav', '%2e%2e', 'a3.wav\u0000', '', 'x'.repeat(65), null, 3];
  for (const b of bad) { assert.equal(inside(folder, b), null, String(b)); assert.equal(safeName(b), false, String(b)); }
});

test('a WAV header gives its frame count, mono and stereo; other files give null', () => {
  const wav = (channels, frames, bits = 16) => {
    const data = Buffer.alloc(frames * channels * (bits / 8));
    const h = Buffer.alloc(44);
    h.write('RIFF', 0, 'latin1'); h.writeUInt32LE(36 + data.length, 4); h.write('WAVE', 8, 'latin1');
    h.write('fmt ', 12, 'latin1'); h.writeUInt32LE(16, 16); h.writeUInt16LE(1, 20); h.writeUInt16LE(channels, 22); h.writeUInt32LE(44100, 24);
    h.writeUInt32LE(44100 * channels * bits / 8, 28); h.writeUInt16LE(channels * bits / 8, 32); h.writeUInt16LE(bits, 34);
    h.write('data', 36, 'latin1'); h.writeUInt32LE(data.length, 40);
    return Buffer.concat([h, data]);
  };
  assert.equal(wavFrames(wav(1, 1000)), 1000);
  assert.equal(wavFrames(wav(2, 1000)), 1000);
  assert.equal(wavFrames(wav(2, 1000, 24)), null);
  assert.equal(wavFrames(Buffer.from('not a wav at all, just text')), null);
});

test('the SFZ of a set: halfway key split, layers by velocity, round robins, tune, and a loop only when it fits the converted file', () => {
  const files = ['g3', 'g3_v2', 'a3', 'a3_v2', 'c4', 'c4_r2', 'e4'].map((name) => {
    const m = /_v(\d)/.exec(name);
    const r = /_r(\d)/.exec(name);
    return { name, vl: m ? Number(m[1]) : 1, rr: r ? Number(r[1]) : 1 };
  });
  const set = {
    name: 's',
    sfz: {
      file: 's.sfz', global: { ampeg_release: 0.8 }, velocity: [[0, 62], [63, 127]], keys: { below: 0, above: 4 }, layerVolume: [3, 0],
      regions: {
        g3: { frames: 1000, tune: -4, loop: [300, 900, 100] },
        g3_v2: { frames: 1000, loop: [300, 900, 100] },   // the converted file has 999 frames: left out
        a3: { frames: 1000, loop: [50, 900, 100] },   // the crossfade needs 100 frames before the start: left out
        a3_v2: { frames: 1000, loop: [300, 1001, 100] },   // past the end: left out
        c4: { frames: 1000, volume: -2 },
      },
    },
  };
  const { text, problems } = sfzText(set, files, (name) => (name === 'g3_v2' ? 999 : 1000));
  const regions = text.split('<region>').slice(1).map((r) => Object.fromEntries(r.trim().split('\n').map((l) => l.split('='))));
  const by = Object.fromEntries(regions.map((r) => [r.sample.replace('.wav', ''), r]));
  assert.deepEqual([by.g3.lokey, by.g3.hikey, by.a3.lokey, by.a3.hikey, by.c4.lokey, by.c4.hikey, by.e4.lokey, by.e4.hikey], ['55', '55', '56', '58', '59', '61', '62', '68']);
  assert.deepEqual([by.g3.lovel, by.g3.hivel, by.g3_v2.lovel, by.g3_v2.hivel], ['0', '62', '63', '127']);
  assert.deepEqual([by.c4.lovel, by.c4.hivel, by.c4.seq_length, by.c4.seq_position, by.c4_r2.seq_position], ['0', '127', '2', '1', '2']);
  assert.equal(by.e4.lovel + by.e4.hivel, '0127', 'a note with one layer covers every velocity');
  assert.equal(by.g3.tune, '-4');
  assert.equal(by.g3.volume, '3');
  assert.equal(by.c4.volume, '1');
  assert.deepEqual([by.g3.loop_mode, by.g3.loop_start, by.g3.loop_end, by.g3.loop_crossfade], ['loop_continuous', '300', '900', (100 / 44100).toFixed(6)]);
  assert.equal(Math.round(Number(by.g3.loop_crossfade) * 44100), 100, 'the crossfade in seconds reads back as the same frames');
  for (const n of ['g3_v2', 'a3', 'a3_v2', 'c4', 'e4']) assert.equal(by[n].loop_mode, undefined, n);
  assert.equal(problems.length, 3, problems.join('\n'));
  assert.match(text, /^\/\/ .*\n<global>\nampeg_release=0\.8\n/);
});

test('dry run refuses a pack whose names would leave its folder, and one with too many files', () => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-fetch-'));
  const src = path.join(tmp, 'src');
  fs.mkdirSync(src);
  for (const f of ['a3', 'b3', 'c4']) fs.writeFileSync(path.join(src, `${f}.flac`), Buffer.alloc(1000));
  const git = (...a) => execFileSync('git', ['-c', 'user.name=t', '-c', 'user.email=t' + String.fromCharCode(64) + 'example.test', ...a], { cwd: src, stdio: 'pipe' });
  git('init', '-q');
  git('add', '.');
  git('commit', '-q', '-m', 'x');
  const run = (over, setOver = {}) => {
    const set = { name: 's', files: [{ from: '([a-g][0-9])\\.flac', to: '$1' }], ...setOver };
    const p = { id: 'p', tier: 'free', title: 'T', repo: 'src', url: 'u', license: 'CC0 1.0', author: 'a', note: 'n', sets: [set], ...over };
    const json = path.join(tmp, 'packs.json');
    fs.writeFileSync(json, JSON.stringify({ packs: [p] }));
    const env = { ...process.env, AMPLE_PACKS_JSON: json, AMPLE_PACK_BASE: `${tmp}${path.sep}`, AMPLE_PACK_CACHE: path.join(tmp, 'cache'), AMPLE_PACK_OUT: path.join(tmp, 'out') };
    try { return { code: 0, out: execFileSync('node', [tool, '--dry-run', '--no-sizes'], { env, stdio: 'pipe' }).toString() }; }
    catch (e) { return { code: e.status, out: `${e.stdout}${e.stderr}` }; }
  };
  assert.equal(run({}).code, 0);
  for (const to of ['../$1', '..\\$1', 'sub/$1']) {
    const r = run({}, { files: [{ from: '([a-g][0-9])\\.flac', to }] });
    assert.equal(r.code, 1, to);
    assert.match(r.out, /refused, names that would leave the pack folder/);
  }
  for (const [name, sfz] of [['..', undefined], ['s', { file: '../x.sfz' }]]) {
    const r = run({}, { name, sfz });
    assert.equal(r.code, 1, `${name} ${sfz?.file}`);
    assert.match(r.out, /refused, names that would leave the pack folder/);
  }
  const many = run({ maxFiles: 2 });
  assert.equal(many.code, 1);
  assert.match(many.out, /3 files is over maxFiles 2/);
  assert.equal(fs.existsSync(path.join(tmp, 'out')), false);
  fs.rmSync(tmp, { recursive: true, force: true });
});

test('the VSCO 2 CE solo violin sets: free licence, every recorded note, measured regions that fit their files', () => {
  const manifest = JSON.parse(fs.readFileSync(path.join(path.dirname(tool), '..', 'audio-packs', 'packs.json'), 'utf8'));
  const pack = manifest.packs.find((p) => p.id === 'vsco-2-ce');
  assert.equal(pack.tier, 'free');
  assert.ok(licenceIsFree(pack.license));
  // the file names of the source (sgossner/VSCO-2-CE, Strings/Solo Violin), with the folders around them that must not be taken
  const arcoNotes = ['G3', 'A3', 'C4', 'E4', 'G4', 'A4', 'C5', 'E5', 'G5', 'A5', 'C6', 'E6', 'G6', 'A6', 'C7'];
  const spicNotes = ['G2', 'A2', 'C3', 'E3', 'G3', 'A3', 'C4', 'E4', 'G4', 'A4', 'C5', 'E5', 'G5', 'A5', 'C6'];   // named an octave low in the source
  const tree = [
    ...arcoNotes.flatMap((n) => ['p', 'f'].map((d) => `Strings/Solo Violin/Arco Vib/LLVln_ArcoVib_${n}_${d}.wav`)),
    ...spicNotes.flatMap((n) => ['1', '2'].flatMap((v) => ['1', '2'].map((r) => `Strings/Solo Violin/spic/LLVln_spic_${n}_v${v}_rr${r}.wav`))),
    'Strings/Solo Violin/Pizz/LLVln_Pizz_A3_f_RR1.wav', 'Strings/Solo Violin/Trem/LLVln_trem_A3_v1_rr1.wav', 'Strings/Violin Section/susVib/x_A3_p.wav',
  ];
  const expectedKeys = arcoNotes.map((n) => midiOf(n)).sort((a, b) => a - b);
  for (const [setName, count, rrs, looped] of [['violin', 30, 1, true], ['violin-short', 60, 2, false]]) {
    const set = pack.sets.find((s) => s.name === setName);
    assert.equal(set.channels, 2, `${setName}: stereo`);
    const plan = planSet(tree, set);
    assert.equal(plan.files.length, count, `${setName}: every recorded note, layer and round robin`);
    assert.deepEqual([plan.meta.layersTaken, plan.meta.roundRobinsTaken], [2, rrs], setName);
    assert.deepEqual([...new Set(plan.files.map((f) => midiOf(baseOf(f.name))))].sort((a, b) => a - b), expectedKeys, `${setName}: G3 to C7 (spiccato shifted up an octave)`);
    assert.ok(plan.files.every((f) => !/Pizz|Trem|Section/.test(f.file)), setName);
    const regions = set.sfz.regions;
    assert.deepEqual(Object.keys(regions).sort(), plan.files.map((f) => f.name).sort(), `${setName}: a measured region for every file, and no other`);
    for (const [name, r] of Object.entries(regions)) {
      assert.ok(Number.isInteger(r.frames) && r.frames > 44100 * 0.5, `${setName}/${name}: frames`);
      if (r.tune != null) assert.ok(Number.isInteger(r.tune) && Math.abs(r.tune) <= 30, `${setName}/${name}: tune ${r.tune} cents`);
      if (!looped) { assert.equal(r.loop, undefined, `${setName}/${name}: a short note has no loop`); continue; }
      const [start, end, xf] = r.loop;
      assert.ok(xf > 0 && xf <= start && start < end && end <= r.frames && end - start >= 2 * xf, `${setName}/${name}: loop ${r.loop} inside ${r.frames} frames`);
      assert.ok(end - start >= 44100, `${setName}/${name}: a loop of at least a second, so the repetition is not heard as a pulse`);
    }
    const { text, problems } = sfzText(set, plan.files, (name) => regions[name].frames);
    assert.deepEqual(problems, [], setName);
    assert.equal(text.split('<region>').length - 1, count);
    assert.equal((text.match(/loop_mode=loop_continuous/g) ?? []).length, looped ? count : 0);
    // every key from G3 to C7 + 4 is played by exactly one region per layer and round robin
    const per = new Map();
    for (const r of text.split('<region>').slice(1)) {
      const o = Object.fromEntries(r.trim().split('\n').map((l) => l.split('=')));
      for (let k = Number(o.lokey); k <= Number(o.hikey); k++) {
        const id = `${k}/${o.lovel}/${o.seq_position ?? 1}`;
        per.set(id, (per.get(id) ?? 0) + 1);
      }
    }
    for (let k = 55; k <= 100; k++) for (const vel of ['0', '63']) for (let rr = 1; rr <= rrs; rr++) assert.equal(per.get(`${k}/${vel}/${rr}`), 1, `${setName}: key ${k} velocity ${vel} rr ${rr}`);
  }
  assert.ok(pack.maxMB >= 1 && pack.maxFiles >= 124, 'caps for the untrusted download');
});

test('the sentence of no legal advice is the same in packs.json, the catalog and the notices', () => {
  const repo = path.join(path.dirname(tool), '..');
  const read = (p) => fs.readFileSync(path.join(repo, p), 'utf8');
  for (const id of FREE_WITHOUT_LICENCE) {
    assert.ok(JSON.parse(read('audio-packs/packs.json')).packs.find((p) => p.id === id).license.includes(ADVICE), 'packs.json');
    assert.ok(JSON.parse(read('audio-packs/packs-index.json')).find((p) => p.id === id).license.includes(ADVICE), 'packs-index.json');
    assert.ok(read('THIRD-PARTY-NOTICES.md').includes(ADVICE), 'THIRD-PARTY-NOTICES.md');
  }
});
