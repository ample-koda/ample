// Files, texts and songs that mean harm, or that are only broken: nothing throws, nothing goes on for ever (HostileTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { TrackerPlayer, limits, trackerDependencies, trackerFormats, trackerNotes, trackerText, trackerTimeline } from '../tracker/index.mjs';
import { TrackerFormat, TrackerSeverity } from '../tracker/model/enums.mjs';
import { TrackerControlKind } from '../tracker/model/notes.mjs';
import { ExtraPlace, trackerPlugin } from '../tracker/model/plugin.mjs';
import { Bytes } from '../tracker/formats/bytes.mjs';
import { itCompressionPack, itCompressionUnpack } from '../tracker/formats/it-compression.mjs';
import { Box } from '../tracker/formats/mptm-container.mjs';
import { trackerPlayOptions } from '../tracker/playing/options.mjs';
import { TrackerEnd } from '../tracker/playing/plan.mjs';
import { bytesOf, contextOf, files } from './tracker-fixtures.mjs';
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
      const made = itCompressionUnpack(contextOf(block), 0, 1_000_000, 1, wide, true);
      assert.ok(made.cut && made.data.length <= block.length * 8);
    }
    assert.ok(itCompressionUnpack(contextOf(new Uint8Array(64)), 0, 400, 1, wide, false).cut);
  }
});

// an IT file with nothing in it but tables of places, and room behind them
const itFile = (patterns, samples, room) => {
  const file = new Uint8Array(0xC0 + (patterns + samples) * 4 + room), view = new DataView(file.buffer);
  file.set(Buffer.from('IMPM'));
  view.setUint16(0x24, samples, true);
  view.setUint16(0x26, patterns, true);
  view.setUint32(0x28, 0x02140214, true);
  file[0x32] = 6;
  file[0x33] = 125;
  return { file, view };
};

for (const [mark, channels, fits] of [['STPM', 128, false], ['STPM', 4, true], ['', 0, true]]) {
  test(`KS-03 the cells are counted with the channels the song ends with: ${channels}`, () => {
    // three patterns of 1024 rows that name one channel, at one place in the file, and behind them the extension with the channels of the song
    const { file, view } = itFile(3, 0, 8 + (mark ? 12 : 0)), at = file.length - 8 - (mark ? 12 : 0);
    for (let p = 0; p < 3; p++) view.setUint32(0xC0 + p * 4, at, true);
    view.setUint16(at + 2, 1024, true);
    if (mark) {
      file.set(Buffer.from(`${mark}...C`), at + 8);
      view.setUint16(at + 16, 2, true);
      view.setUint16(at + 18, channels, true);
    }
    const made = read(file, limits.of({ maxCells: 100_000 }));
    assert.equal(made.module !== null, fits, JSON.stringify(made.issues));
    if (fits) assert.ok(made.module.patterns.every((p) => p.cells.length === 1024 * Math.max(1, channels)));
    else assert.ok(made.issues.some((i) => i.code === 'AMP7047' && i.message.startsWith('393216 cells')));
  });
}

test('KS-05 an empty packed block ends the channel', () => {
  const good = itCompressionPack(new Int16Array(0x8000), 0, 1, 0x8000, false, false, null);
  const r = contextOf(Uint8Array.from([...good, 0, 0, ...good]));
  assert.ok(itCompressionUnpack(r, 0, 0x18000, 1, false, false).cut);
  assert.equal(r.packedBytes, good.length + 2);
  const nothing = contextOf(new Uint8Array(1 << 20));
  assert.ok(itCompressionUnpack(nothing, 0, 1 << 22, 2, false, false).cut);
  assert.equal(nothing.packedBytes, 4);
});

test('KS-05 samples that all read the same packed data have a limit together', () => {
  const song = (samples) => {
    const { file, view } = itFile(0, samples, samples * 80 + 0x10000);
    const data = file.length - 0x10000, heads = data - samples * 80;
    for (let s = 0; s < samples; s++) {
      const at = heads + s * 80;
      view.setUint32(0xC0 + s * 4, at, true);
      file[at + 0x12] = 9;   // there is data, and it is packed
      file[at + 0x2E] = 1;
      view.setUint32(at + 0x30, 1000, true);
      view.setUint32(at + 0x3C, 8363, true);
      view.setUint32(at + 0x48, data, true);
    }
    file.fill(0xFF, data + 2);
    view.setUint16(data, 0xFFFE, true);
    return file;
  };
  assert.ok(read(song(8)).module !== null);   // samples may share their data
  const many = read(song(60));
  assert.equal(many.module, null);
  assert.ok(many.issues.some((i) => i.code === 'AMP7047' && i.message.includes('again and again')));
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

// 3,990 orders of 1,024 rows, each played 16 times by a pattern loop: 65 million rows in a text of 8 KB (HostileTests.LongWalk)
const longWalk = (tempo) => moduleOfText(`tracker 1\nformat mptm\n${tempo}channel 1 pan 128\nsample 1 empty\npattern 0 rows 1024 {\n  0 1 ... .. ... SB0\n`
  + `  1023 1 ... .. ... SBF\n}\nsequence 1 { ${Array(3990).fill(0).join(' ')} } speed 1\n`, 'walk');

test('KS-08 a small module that asks for millions of ticks is cut with a message, at the frame of C#', () => {
  const plan = planOf(longWalk('tempo 1000\ntempo-mode modern\nrows-per-beat 255\n'), cut(), limits.default);
  assert.equal(plan.end, TrackerEnd.LimitReached);
  assert.equal(plan.songFrames, 10_376_470);
  assert.ok(plan.issues.some((i) => i.code === 'AMP5800' && i.message.includes('1000000 ticks')));
});

test('KS-08 at the fastest tempo of the old formats a song is as long as the frames allow', () => {
  assert.equal(planOf(longWalk('tempo 255\n'), cut(), limits.default).songFrames, 2 ** 28);
});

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

for (const name of ['s3m-cut-opl', 'it-cut-opl']) {
  test(`KS-04 ${name}: an FM sound that is cut off can still be played`, () => {
    const made = read(bytesOf(name)).module;
    assert.deepEqual(made.samples.filter((s) => s.opl).map((s) => s.opl.bytes.length), [12]);
    const song = moduleOfText('tracker 1\nformat it\nchannel 1\nsample 1 opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00 rate 8363 volume 64\n'
      + 'pattern 0 rows 4 {\n  0 1 C-5 01\n}\nsequence 1 { 0 } speed 6\n', 'fm');
    const sound = wholeOf(planOf({ ...song, samples: [{ ...song.samples[0], opl: made.samples[0].opl }] }, cut()));
    assert.ok(sound.length > 0 && sound.every(Number.isFinite));
  });
}

const ways = (plugins, channel) => ({ ...textPlan('tracker 1\nformat it\nchannel 1 plugin 1\nsample 1 empty\npattern 0 rows 1 { }\nsequence 1 { 0 } speed 6\n').module,
  plugins, ...(channel ? {} : { channels: [] }) });

test('KS-08 many ways through the plugin slots are walked once', () => {
  // every slot twice, every slot to the next one: 2 to the power 90 ways. The list counts how often it is walked, and stops a walk that never ends.
  let walked = 0;
  class Counted extends Array {
    * [Symbol.iterator]() {
      if (++walked > 20_000) throw new Error('the slots are walked again for every way');
      for (let i = 0; i < this.length; i++) yield this[i];
    }
  }
  const slots = new Counted();
  for (let slot = 1; slot <= 90; slot++) for (let n = 0; n < 2; n++) slots.push(trackerPlugin(slot, 0x56737450, 1, { name: `p${slot}`, output: slot + 1 }));
  const module = ways(slots, true);
  assert.equal(planOf(module, cut()).issues.filter((i) => i.code === 'AMP7051').length, 180);
  assert.deepEqual(trackerDependencies.plugins(module).map((p) => p.uses), Array.from(slots, (p) => p.slot === 1 ? 1 : 2));
});

test('KS-08 the uses of a slot are counted as before', () => {
  const uses = (module, slot) => module.channels.filter((c) => c.plugin === slot).length + module.instruments.filter((i) => i.plugin === slot).length
    + module.plugins.filter((p) => p.slot === slot && (p.routing & 1)).length
    + module.plugins.filter((p) => p.output === slot && p.slot < slot && uses(module, p.slot) > 0).length;
  let random = 1;
  const next = (most) => (random = (Math.imul(random, 1664525) + 1013904223) >>> 0) % 65521 % most;
  for (let round = 0; round < 300; round++) {
    const plugins = Array.from({ length: 1 + next(9) }, () => trackerPlugin(1 + next(7), 0x56737450, 1, { output: next(9), routing: next(4) === 0 ? 1 : 0, name: 'x' }));
    const module = ways(plugins, round % 3 > 0);
    assert.deepEqual(trackerDependencies.plugins(module).map((p) => p.uses), plugins.map((p) => uses(module, p.slot)));
    const told = planOf(module, cut()).issues.filter((i) => i.code === 'AMP7051').map((i) => Number(/^Slot (\d+)/.exec(i.message)[1]));
    assert.deepEqual(told, plugins.map((p) => p.slot).filter((slot) => uses(module, slot) > 0));
  }
});
