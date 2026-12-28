// The browser twin of the SoundFont player against the build (spec-tests/sf2-twin/corpus.json, made by tests/Ample.Engine.Tests/Sf2TwinCorpusTests.cs):
// every case is planned and rendered here and the SHA-256 of its 16-bit samples (audio, send, chorus) must be the build's, bit for bit. The cases of the
// MuseScore General pack run where the pack is installed (as the C# side); elsewhere they are skipped with a message.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync, existsSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { homedir } from 'node:os';
import { fileURLToPath } from 'node:url';
import { readSf2 } from '../sf2-twin-font.mjs';
import { planGm, renderGm, Sf2TakeStream } from '../sf2-twin-render.mjs';
import { midiBarBeats } from '../midi-meter.mjs';
import { CURRENT_VERSION } from '../drum-grid.mjs';
import { heapGrowth } from './heap-growth.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const corpusDir = join(root, 'spec-tests', 'sf2-twin');
const corpus = JSON.parse(readFileSync(join(corpusDir, 'corpus.json'), 'utf8'));

/** Where the MuseScore General pack is installed (AmpleHome: AMPLE_HOME, else ~/.local/share/ample), or null. */
export function packPath() {
  const homes = [process.env.AMPLE_HOME, join(homedir(), '.local', 'share', 'ample')].filter(Boolean);
  for (const home of homes) {
    const file = join(home, 'audio-packs', 'licensed', 'musescore-general', 'MuseScore_General.sf2');
    if (existsSync(file)) return file;
  }
  return null;
}

const fonts = new Map();
export function fontOf(name) {
  if (!fonts.has(name)) {
    const file = name === 'pack' ? packPath() : name === 'piano.sf2' ? join(root, 'web', 'remix', 'assets', 'piano-sf2', 'piano.sf2')
      : join(corpusDir, 'fonts', name);
    fonts.set(name, file ? readSf2(new Uint8Array(readFileSync(file))) : null);
  }
  return fonts.get(name);
}

// the digest of the C# side: the samples interleaved as 16-bit little-endian; a mono output of silence is ''
function digest(channels) {
  if (!channels) return { sha256: '', channels: 1, peak: 0 };
  const n = channels[0].length, k = channels.length, bytes = Buffer.alloc(n * k * 2);
  let peak = 0;
  for (let i = 0; i < n; i++) {
    for (let c = 0; c < k; c++) { const v = channels[c][i]; bytes.writeInt16LE(v, 2 * (i * k + c)); peak = Math.max(peak, Math.abs(v)); }
  }
  if (peak === 0 && k === 1) return { sha256: '', channels: 1, peak: 0 };
  return { sha256: createHash('sha256').update(bytes).digest('hex'), channels: k, peak };
}

// a meter case (#2554) has its own bar and version: the beats of its notes count in the bar MidiMeter gives its block
export const timingOf = (c) => ({
  rate: corpus.rate, samplesPerBar: c.samplesPerBar ?? corpus.samplesPerBar, firstBar: 1, barCount: c.bars,
  barBeats: midiBarBeats(c.params?.meter, c.ample || CURRENT_VERSION, c.beatsPerBar ?? 4),
});

for (const c of corpus.cases) {
  test(`sf2 twin: ${c.name} is the build bit for bit`, (t) => {
    const font = fontOf(c.font);
    if (!font) { t.skip(`the ${c.pack} pack is not installed here`); return; }
    const plan = planGm(font, c.params, c.input, c.events, timingOf(c));
    const made = renderGm(plan);
    for (const role of ['audio', 'send', 'chorus']) assert.deepEqual(digest(made[role]), c[role], `${c.name}: ${role}`);
  });
}

test('sf2 twin: the subset of a font plays what the whole font plays', () => {
  const whole = corpus.cases.find((c) => c.name === 'rich-controls'), subset = corpus.cases.find((c) => c.name === 'rich-subset');
  assert.equal(subset.audio.sha256, whole.audio.sha256);
  assert.equal(subset.send.sha256, whole.send.sha256);
});

test('sf2 twin: the take played a frame at a time (Sf2TakeStream) is the rendered take, also after a jump', () => {
  for (const name of ['rich-controls', 'rich24', 'piano-controls', 'rich-expressive']) {
    const c = corpus.cases.find((x) => x.name === name), plan = planGm(fontOf(c.font), c.params, c.input, c.events, timingOf(c));
    const [left, right] = renderGm(plan).audio, stream = new Sf2TakeStream(planGm(fontOf(c.font), c.params, c.input, c.events, timingOf(c)));
    const outL = new Float32Array(plan.length), outR = new Float32Array(plan.length);
    for (let at = 0; at < plan.length; at += 128) stream.render(outL.subarray(at), outR.subarray(at), Math.min(128, plan.length - at));
    for (let i = 0; i < plan.length; i++) {
      assert.equal(outL[i] * 32768, left[i], `${name}: left at ${i}`);
      if (right) assert.equal(outR[i] * 32768, right[i], `${name}: right at ${i}`);
    }
    const from = Math.trunc(plan.length * 0.4) + 3, tailL = new Float32Array(plan.length - from), tailR = new Float32Array(plan.length - from);
    stream.skipTo(from);
    stream.render(tailL, tailR, tailL.length);
    for (let i = 0; i < tailL.length; i++) assert.equal(tailL[i] * 32768, left[from + i], `${name}: after the jump at ${from + i}`);
  }
});

test('sf2 twin: a live note is struck, held and let go without a click', () => {
  const c = corpus.cases.find((x) => x.name === 'piano'), plan = planGm(fontOf(c.font), c.params, { notes: [] }, [], timingOf(c));
  const stream = new Sf2TakeStream(plan), l = new Float32Array(44100), r = new Float32Array(44100);
  assert.equal(stream.noteOn(60, 100), true);
  stream.render(l.subarray(0, 22050), r.subarray(0, 22050), 22050);
  stream.noteOff(60);
  stream.render(l.subarray(22050), r.subarray(22050), 22050);
  let peak = 0, jump = 0;
  for (let i = 1; i < l.length; i++) { peak = Math.max(peak, Math.abs(l[i])); jump = Math.max(jump, Math.abs(l[i] - l[i - 1])); }
  assert.ok(peak > 0.01, 'the note sounds');
  assert.ok(jump < 0.25, `no step of more than a quarter of full scale between two samples (${jump})`);
  assert.equal(l[l.length - 1], 0, 'the let-go note has faded out');
  assert.equal(stream.liveState().notes, 0, 'and left its place');
});

test('sf2 twin loader: the preset of a block, one request per file and presets, a failed load is tried again', async () => {
  const { presetOf, subsetUrl, loadSubset } = await import('../sf2-twin-load.mjs');
  assert.equal(presetOf({ program: '24' }), '0:24');
  assert.equal(presetOf({ channel: '9', program: '0' }), '128:0', 'a drum channel with bank 0 plays the kit bank');
  assert.equal(presetOf({ bank: '8', channel: '9', program: '3' }), '8:3');
  assert.equal(subsetUrl('pack:musescore-general', ['0:24', '128:0', '0:24']), '/api/soundfont/subset?file=pack%3Amusescore-general&presets=0%3A24%2C128%3A0');
  const bytes = readFileSync(join(root, 'web', 'remix', 'assets', 'piano-sf2', 'piano.sf2'));
  let calls = 0, fail = true;
  const fetcher = async (url, init) => {
    calls++;
    assert.equal(init.headers['X-Ample-Token'], 't');
    if (fail) return { ok: false, status: 500 };
    return { ok: true, arrayBuffer: async () => bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length) };
  };
  await assert.rejects(loadSubset('fonts/x.sf2', ['0:0'], 't', fetcher));
  fail = false;
  const font = await loadSubset('fonts/x.sf2', ['0:0'], 't', fetcher);
  assert.ok(font.presets.length > 0);
  assert.equal(await loadSubset('fonts/x.sf2', ['0:0'], 't', fetcher), font);
  assert.equal(calls, 2, 'the failed load was tried again once, the good one is kept');
});


const BLOCK = 128, SECOND = 44100;
const playSecond = (stream, l, r) => { for (let at = 0; at < SECOND; at += BLOCK) stream.render(l, r, BLOCK); };

test('sf2 twin: 16 held notes play with no garbage once warm (the gate of an AudioWorklet)', async () => {
  for (const name of ['piano.sf2', 'pack']) {
    const font = fontOf(name);
    if (!font) continue;
    const notes = Array.from({ length: 16 }, (_, v) => ({ bar: 1, beat: 0, beats: 4 * 14, pitch: 36 + ((v * 5) % 60), velocity: 100 }));
    const stream = new Sf2TakeStream(planGm(font, { program: '0' }, { notes }, [], { rate: 44100, samplesPerBar: 88200, firstBar: 1, barCount: 15 }));
    const l = new Float32Array(BLOCK), r = new Float32Array(BLOCK);
    const { grown, collections } = await heapGrowth(() => playSecond(stream, l, r), 2, 3, 4096);
    assert.equal(collections, 0, `${name}: no collection while it plays`);
    assert.ok(grown < 4096, `${name}: the heap grew ${grown} bytes in 3 s of 16 notes (only the measuring may allocate)`);
  }
});

test('sf2 twin: striking and letting go of live keys makes at most 2 KB a strike once warm, and nothing while notes sound', async () => {
  for (const name of ['piano.sf2', 'pack']) {
    const font = fontOf(name);
    if (!font) continue;
    const stream = new Sf2TakeStream(planGm(font, { program: '0' }, { notes: [] }, [], { rate: 44100, samplesPerBar: 88200, firstBar: 1, barCount: 1 }));
    const made = performance.now();
    stream.prepareLive();
    const ready = performance.now() - made;
    // test-pattern-ok: prepareLive takes 75 to 215 ms alone; 5 s is a 23x margin, a bound on a prepare that never finishes
    assert.ok(ready < 5000, `${name}: prepareLive took ${ready.toFixed(0)} ms`);
    const l = new Float32Array(BLOCK), r = new Float32Array(BLOCK), keys = [48, 52, 55, 60, 64, 67, 72, 76];
    // a second: every key struck, held half a second, let go
    const playKeys = () => {
      for (const k of keys) stream.noteOn(k, 90);
      for (let at = 0; at < SECOND / 2; at += BLOCK) stream.render(l, r, BLOCK);
      for (const k of keys) stream.noteOff(k);
      for (let at = 0; at < SECOND / 2; at += BLOCK) stream.render(l, r, BLOCK);
    };
    const strikes = 3 * keys.length;
    const { grown, collections } = await heapGrowth(playKeys, 10, 3, 2048 * strikes);   // about 10 s of keys first
    assert.equal(collections, 0, `${name}: no collection while keys are played`);
    // measured once warm (node 22, load 50): about 1.1 KB a strike, in the note set-up (Sf2Voice.assign and reset, the envelope set-up), nothing while
    // the notes sound; not yet zero (open, plan/findings.md). The bound of 2 KB a strike keeps it from growing
    assert.ok(grown < 2048 * strikes, `${name}: the heap grew ${grown} bytes for ${strikes} strikes in 3 s`);
  }
});

test('sf2 twin: past the cap of live voices the oldest notes are stolen with a fade, not cut', async () => {
  const { MAX_LIVE_VOICES } = await import('../sf2-twin-render.mjs');
  const font = fontOf('pack') ?? fontOf('piano.sf2');
  const stream = new Sf2TakeStream(planGm(font, { program: '0' }, { notes: [] }, [], { rate: 44100, samplesPerBar: 88200, firstBar: 1, barCount: 1 }));
  const l = new Float32Array(BLOCK), r = new Float32Array(BLOCK);
  let jump = 0, last = 0, most = 0;
  for (let k = 0; k < 48; k++) {
    stream.noteOn(30 + k, 100);
    for (let at = 0; at < 2048; at += BLOCK) {
      stream.render(l, r, BLOCK);
      for (let i = 0; i < BLOCK; i++) { jump = Math.max(jump, Math.abs(l[i] - last)); last = l[i]; }
      most = Math.max(most, stream.liveState().voices);
    }
  }
  assert.ok(most <= MAX_LIVE_VOICES + 8, `at most the cap and the voices of the newest note while the stolen ones fade (${most})`);
  assert.ok(stream.liveState().voices <= MAX_LIVE_VOICES, 'after the fades the cap holds');
  assert.ok(jump < 0.25, `no step of more than a quarter of full scale (${jump})`);
});

test('sf2 twin: the kept filter values are the direct formula, for both maths, every cent and two rates (#2744)', async () => {
  const { filterG, filterQ } = await import('../sf2-twin-voice.mjs');
  const { EXACT, PLATFORM } = await import('../sample-math.mjs');
  for (const math of [EXACT, PLATFORM]) {
    for (let cb = 0; cb <= 960; cb++) assert.equal(filterQ(math, cb), math.pow(10, ((cb / 10.0) - 3.01) / 20), `q ${cb}`);
    for (const rate of [44100, 22050]) {
      for (let cents = -24000; cents <= 14000; cents += 7) {
        const hz = 8.176 * math.pow(2, cents / 1200.0), off = cents >= 13500 || hz >= rate * 0.45;
        assert.equal(filterG(math, rate, cents), off ? -1 : math.tan(Math.PI * hz / rate), `${rate} Hz, ${cents} cents`);
      }
      assert.equal(filterG(math, rate, -30000), math.tan(Math.PI * 8.176 * math.pow(2, -25) / rate));   // below the table: the direct call
    }
  }
});

test('sf2 twin: a table whose numbers go up and down is refused before its records are made (issue 3275)', () => {
  // 400 zones that name record 0 and record 2000 in turn: 400,000 records from a file of 40 KB
  const zones = 400, records = 2000;
  const upAndDown = (font, kind, column) => {
    const bag = Buffer.alloc((zones + 1) * 4);
    for (let z = 0; z <= zones; z++) bag.writeUInt16LE(z % 2 === 0 ? 0 : records, z * 4 + column);
    const [heads, size, at] = kind === 'i' ? ['inst', 22, 20] : ['phdr', 38, 24];
    const where = font.indexOf(heads), head = Buffer.from(font.subarray(where + 8, where + 8 + font.readUInt32LE(where + 4)));
    for (let i = 1; i * size < head.length; i++) head.writeUInt16LE(zones, i * size + at);
    const tables = [[`${kind}bag`, bag], [`${kind}mod`, Buffer.alloc((records + 1) * 10)], [`${kind}gen`, Buffer.alloc((records + 1) * 4)], [heads, head]];
    return tables.reduce(withTable, font);
  };
  const withTable = (font, [id, data]) => {
    const list = font.lastIndexOf('pdta') - 8, at = font.indexOf(id, list), old = font.readUInt32LE(at + 4);
    const made = Buffer.concat([font.subarray(0, at + 8), data, font.subarray(at + 8 + old)]);
    made.writeUInt32LE(data.length, at + 4);
    for (const size of [4, list + 4]) made.writeUInt32LE(made.readUInt32LE(size) + data.length - old, size);
    return made;
  };
  const plain = readFileSync(join(corpusDir, 'fonts', 'plain.sf2'));
  assert.ok(readSf2(new Uint8Array(withTable(plain, ['shdr', Buffer.alloc(46)]))).presets.length > 0, 'the font with an own table is a font');
  for (const kind of ['i', 'p']) {
    assert.throws(() => readSf2(new Uint8Array(upAndDown(plain, kind, 0))), /generator index not ascending/);
    assert.throws(() => readSf2(new Uint8Array(upAndDown(plain, kind, 2))), /modulator index not ascending/);
  }
});
