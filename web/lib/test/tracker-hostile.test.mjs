// Files, texts and songs that mean harm, or that are only broken: nothing throws, nothing goes on for ever (HostileTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { TrackerPlayer, limits, trackerDependencies, trackerFormats, trackerNotes, trackerText, trackerTimeline } from '../tracker/index.mjs';
import { TrackerFormat, TrackerSeverity } from '../tracker/model/enums.mjs';
import { TrackerControlKind } from '../tracker/model/notes.mjs';
import { ExtraPlace, trackerPlugin } from '../tracker/model/plugin.mjs';
import { Bytes } from '../tracker/formats/bytes.mjs';
import { itCompressionUnpack } from '../tracker/formats/it-compression.mjs';
import { Box } from '../tracker/formats/mptm-container.mjs';
import { trackerPlayOptions } from '../tracker/playing/options.mjs';
import { TrackerEnd } from '../tracker/playing/plan.mjs';
import { bytesOf, files } from './tracker-fixtures.mjs';
import { differs, isHeard, isStopped, nextOf, optionsOf, planOf, songPlan, songs, textPlan, wholeOf } from './tracker-play.mjs';
import { moduleOfText } from './tracker-tracer.mjs';

const read = (bytes, most = limits.default) => trackerFormats.read(bytes, most);
const isAnswer = (made, where) => assert.ok(made.module !== null || made.issues.some((i) => i.severity === TrackerSeverity.Error), `${where}: no module and no reason`);
const cut = (init = {}) => trackerPlayOptions({ tail: 0, ...init });

for (const { name } of files.files) {
  test(`KS-01 ${name}: a file that is cut anywhere gives a module or a reason`, () => {
    const whole = bytesOf(name), step = Math.max(1, Math.trunc(whole.length / 512));
    for (let length = 0; length < whole.length; length += step) isAnswer(read(whole.slice(0, length)), `${name}, ${length} bytes`);
  });
}

// 20,000 seeds in C#; here enough to meet every reader with wrong bytes
for (const name of ['mod-sample', 's3m-instruments', 'xm-104', 'it-214', 'mptm-everything']) {
  test(`KS-02 ${name}: a file with wrong bytes can still be planned`, () => {
    const whole = bytesOf(name), few = limits.of({ maxSampleBytes: 2 ** 24, maxTicks: 20_000 });
    for (let seed = 1; seed <= 2000; seed++) {
      const wrong = whole.slice();
      let random = Math.imul(seed, 2654435761) >>> 0;
      for (let n = 0; n <= seed % 4; n++) {
        random = (Math.imul(random, 1664525) + 1013904223) >>> 0;
        wrong[random % wrong.length] = random >>> 24;
      }
      const made = read(wrong, few);
      isAnswer(made, `${name}, seed ${seed}`);
      if (made.module === null || seed % 10 !== 0) continue;
      const plan = planOf(made.module, trackerPlayOptions({ sampleRate: 8000, tailSeconds: 0 }), few);
      assert.ok(nextOf(new TrackerPlayer(plan), 2000).every(Number.isFinite), `${name}, seed ${seed}`);
    }
  });
}

test('KS-03 a head that promises too much is refused', () => {
  const small = bytesOf('it-214').slice(0, 300);
  small[0x24] = 255;
  small[0x25] = 255;
  const made = read(small);
  assert.equal(made.module, null);
  assert.ok(made.issues.some((i) => i.code === 'AMP7041' || i.code === 'AMP7047'));
});

test('F-13 a sample of an XM that is over the limit is silent, and the rest plays', () => {
  const whole = read(bytesOf('xm-104')).module, big = whole.samples.findIndex((s) => s.frames > 0);
  const all = whole.samples.reduce((sum, s) => sum + s.frames * s.channels * 2, 0);
  const made = read(bytesOf('xm-104'), limits.of({ maxSampleBytes: all - 1 }));
  assert.ok(made.module, JSON.stringify(made.issues));
  assert.ok(made.issues.some((i) => i.code === 'AMP7052'));
  assert.equal(made.module.samples.length, whole.samples.length);
  assert.ok(big >= 0 && made.module.samples.some((s) => s.missing));
  assert.ok(made.module.samples.filter((s) => !s.missing).every((s) => s.frames === whole.samples[made.module.samples.indexOf(s)].frames));
});

for (const [end, left] of [[3, 3], [4000, -1], [-1, -1]]) {
  test(`KS-03 more orders than a sequence has, with an end mark at ${end}`, () => {
    const file = new Uint8Array(0xC0 + 4500), view = new DataView(file.buffer);
    file.set([0x49, 0x4D, 0x50, 0x4D]);
    view.setUint16(0x20, 4500, true);
    view.setUint32(0x28, 0x02140214, true);
    file[0x32] = 6;
    file[0x33] = 125;
    if (end >= 0) file[0xC0 + end] = 255;
    const made = read(file), codes = made.issues.map((i) => i.code);
    if (left < 0) {
      assert.equal(made.module, null);
      assert.ok(codes.includes('AMP7047'));
      return;
    }
    assert.ok(codes.includes('AMP7048'));
    assert.equal(made.module.sequences[0].orders.length, left);
    assert.equal(made.module.extras.length, 1);
    assert.equal(made.module.extras[0].place, ExtraPlace.Orders);
    assert.equal(made.module.extras[0].data.length, 4500 - end);
  });
}

test('KS-05 a packed block with an impossible width ends', () => {
  for (const wide of [false, true]) {
    for (const fill of [0x00, 0xFF, 0x80, 0x01]) {
      const block = new Uint8Array(66).fill(fill, 2);
      block[0] = 64;
      const made = itCompressionUnpack(new Bytes(block, block.length), 0, 1_000_000, 1, wide, true);
      assert.ok(made.cut && made.data.length <= block.length * 8);
    }
    assert.ok(itCompressionUnpack(new Bytes(new Uint8Array(64), 64), 0, 400, 1, wide, false).cut);
  }
});

test('KS-06 a container that points at itself or counts to a billion ends', () => {
  // the widest form of a number: two bits of the first byte say 8 bytes
  const number = (value) => {
    const made = Buffer.alloc(8);
    made.writeBigUInt64LE((value << 2n) | 3n);
    return [...made];
  };
  for (const count of [3n, 1n << 31n, (1n << 62n) - 1n]) {
    const bytes = [...Buffer.from('228'), 4, ...Buffer.from('mptm'), 1 | 4 | 8, 0, ...number(count), ...number(60n)];
    while (bytes.length < 60) bytes.push(0);
    for (let i = 0; i < 50; i++) bytes.push(120, ...number(1n), ...number(1n << 40n));
    const box = Box.open(new Bytes(Uint8Array.from(bytes), bytes.length), 0, bytes.length, 'mptm');
    assert.ok(box !== null);
    assert.equal(box.entries.length, 0);
  }
});

for (const path of ['\\\\host\\share\\x.wav', '../../x.wav', 'C:\\x.wav']) {
  test(`KS-07 ${path} is told and never opened`, () => {
    const asked = [];
    const { module } = trackerText.parse(`tracker 1\nformat it\nsample 1 "x" external "${path.replaceAll('\\', '\\\\')}"\n`, (p) => { asked.push(p); return null; });
    assert.equal(asked.length, 0);
    const samples = trackerDependencies.samples(module);
    assert.equal(samples.length, 1);
    assert.equal(samples[0].path, path);
    assert.ok(!['/', '\\', ':', '..'].some((bad) => samples[0].safeName.includes(bad)), samples[0].safeName);
  });
}

const rounds = [
  ['0 1 ... .. ... SB0 | 2 ... .. ... SB0\n  1 1 ... .. ... SB3 | 2 ... .. ... SB2\n  2 1 ... .. ... SB1', '', 6],
  ['0 1 ... .. ... B00', '', 6],
  ['0 1 ... .. ... C00 | 2 ... .. ... B00', '', 6],
  ['0 1 ... .. ... SEF | 2 ... .. ... S6F\n  1 1 ... .. ... SEF', 'tempo 1\n', 255],
];
rounds.forEach(([rows, head, speed], i) => test(`KS-08 a song that goes round in itself ends, ${i + 1}`, () => {
  const module = moduleOfText(`tracker 1\nformat it\n${head}channel 1 pan 128\nchannel 2 pan 128\nsample 1 empty\npattern 0 rows 4 {\n  ${rows}\n}\n`
    + `sequence 1 { 0 } speed ${speed}\n`, rows);
  const plan = planOf(module, cut(), limits.of({ maxTicks: 1_000_000 }));
  assert.ok(plan.lengthFrames >= 1 && plan.lengthFrames <= 2 ** 28);
  assert.ok([TrackerEnd.LoopsBack, TrackerEnd.LimitReached, TrackerEnd.Finished].includes(plan.end));
}));

test('KS-09 every long function stops when it is told to', () => {
  const stop = AbortSignal.abort(), module = songs.get('it'), plan = songPlan('it'), text = trackerText.format(module);
  isStopped(() => TrackerPlayer.prepare(module, optionsOf(), limits.default, stop));
  isStopped(() => trackerText.parse(text, () => null, limits.default, stop));
  isStopped(() => trackerTimeline.rows(plan, stop));
  isStopped(() => trackerNotes.project(plan, {}, stop));
  isStopped(() => trackerNotes.controls(plan, { kind: TrackerControlKind.Row }, stop));
  isStopped(() => trackerFormats.planWrite(module, { target: TrackerFormat.It }, stop));
});

test('KS-10 a text that is absurd gives errors and no harm', () => {
  const few = limits.of({ maxFileBytes: 4 * 2 ** 20 });
  const codes = (text) => {
    const { issues } = trackerText.parse(text, () => null, few);
    assert.ok(issues.length <= few.maxIssues + 1);
    return issues.filter((i) => i.severity === TrackerSeverity.Error).map((i) => i.code);
  };
  assert.ok(codes('tracker 1\nformat it\ntempo 1234567890123456789012345678901234567890\n').includes('AMP7003'));
  assert.ok(codes(`tracker 1\n${'instrument 1 {\n'.repeat(100_000)}`).length > 0);
  assert.ok(codes(`tracker 1\n${'{'.repeat(100_000)}`).length > 0);
  assert.ok(codes(`tracker 1\ntitle "${'x'.repeat(10 * 2 ** 20)}"\n`).includes('AMP7030'));
  assert.ok(codes('tracker 1\nformat it\nplugin 1 "x" {\n  id 44584D4F EF3E932C\n  data { ?not-base64? }\n}\n').includes('AMP7026'));
});

test('KS-11 a sample that is too long to turn round stays as it is', () => {
  const module = moduleOfText('tracker 1\nformat mod\nprofile protracker-2.3\nchannel 1\nsample 1 file "s/long.wav" bits 8 rate 8363 volume 64 loop 0..64\n'
    + 'pattern 0 rows 4 {\n  0 1 C-5 01 ... EFF\n}\nsequence 1 { 0 } speed 6\n', 'turn');
  const turned = planOf(module, cut()), plain = planOf(module, cut(), limits.of({ maxMutatedBytes: 1000 }));
  assert.ok(!turned.issues.some((i) => i.code === 'AMP5800') && plain.issues.some((i) => i.code === 'AMP5800'));
  assert.equal(plain.lengthFrames, turned.lengthFrames);
  assert.ok(isHeard(wholeOf(plain)) && differs(wholeOf(turned), wholeOf(plain)));
});

for (const id of [0xEFE6629C, 0xEF011F79, 0xEF3E932C, 0xDAFD8210, 0xEF985E71, 0x87FC0268, 0x120CED89]) {
  test(`KS-12 numbers that are no numbers never reach the sound of ${id.toString(16)}`, () => {
    const { module } = textPlan('tracker 1\nformat it\nchannel 1 pan 60 plugin 1\nsample 1 file "s/loop.wav" rate 8363 volume 64 loop 0..64\n'
      + 'plugin 1 "x" {\n  id 44584D4F EF3E932C\n}\npattern 0 rows 8 {\n  0 1 C-5 01\n}\nsequence 1 { 0 } speed 6\n');
    for (const bad of [NaN, Infinity, -Infinity, 1e38, -5]) {
      const data = Buffer.alloc(4 + 14 * 4);
      for (let i = 0; i < 14; i++) data.writeFloatLE(bad, 4 + i * 4);
      const plugin = trackerPlugin(1, module.plugins[0].magic, id, { data: new Uint8Array(data), dryWet: Number.isFinite(bad) ? 0.5 : bad });
      assert.ok(wholeOf(planOf({ ...module, plugins: [plugin] }, cut())).every(Number.isFinite), `${bad}`);
    }
  });
}
