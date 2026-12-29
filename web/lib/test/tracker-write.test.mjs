// Writing module files in JavaScript: the same cases as WriteTests.cs.
import test from 'node:test';
import assert from 'node:assert/strict';
import { assertExpect, bytesOf, contextOf, corpusJson, files, moduleOf } from './tracker-fixtures.mjs';
import { trackerFormats } from '../tracker/formats/facade.mjs';
import { writePlannerMake } from '../tracker/formats/write-planner.mjs';
import { itCompressionPack, itCompressionUnpack } from '../tracker/formats/it-compression.mjs';
import { trackerText } from '../tracker/text/facade.mjs';
import { TrackerFormat, trackerWriteOptions } from '../tracker/model/enums.mjs';
import { moduleDifferenceFind } from '../tracker/model/difference.mjs';

const writes = corpusJson('writes.json'), sounds = corpusJson('text.json').files;
const caseOf = (name) => writes.cases.find((c) => c.name === name);
const formatOf = (word) => TrackerFormat[word[0].toUpperCase() + word.slice(1)];
const isRules = (what) => what.startsWith('The module is played by the rules of') || what.startsWith('Rules of the old program that');
const same = (a, b) => Buffer.from(a.buffer, a.byteOffset, a.byteLength).equals(Buffer.from(b.buffer, b.byteOffset, b.byteLength));
const bytesOfBase64 = (text) => new Uint8Array(Buffer.from(text, 'base64'));

function readText(text) {
  const read = trackerText.parse(text, (path) => (path in sounds ? { wav: bytesOfBase64(sounds[path]), sha256: '' } : null));
  assert.ok(read.module, read.issues.map((i) => `${i.place.line}: ${i.code} ${i.message}`).join('\n'));
  return read.module;
}

const back = (file) => {
  const read = trackerFormats.read(file);
  assert.ok(read.module, read.issues.map((i) => i.message).join('; '));
  return read.module;
};
const placeOf = (wanted, found) => Object.keys(wanted).map((k) => `${k} ${found[k] ?? ''}`).join(', ');
const wantedLine = ([what, count, heard, place]) => `${count} ${heard} ${placeOf(place, place)} ${what}`;
const foundLine = (l, place) => `${l.count} ${l.changesSound} ${placeOf(place, l.first)} ${l.what}`;

function checkLosses(one, plan) {
  const found = plan.losses.filter((l) => !isRules(l.what));
  for (const l of plan.losses) assert.equal(l.code, 'AMP7070');
  const said = plan.losses.filter((l) => isRules(l.what)).map((l) => l.what).join(' ');
  for (const word of one.rules ?? []) assert.ok(said.includes(word), `${word} is not in: ${said}`);
  for (const l of one.has ?? []) {
    const loss = found.filter((f) => f.what === l[0]);
    assert.equal(loss.length, 1, `${l[0]} is not among: ${found.map((f) => f.what).join(' / ')}`);
    assert.equal(foundLine(loss[0], l[3]), wantedLine(l));
  }

  if (!one.losses) return;
  assert.deepEqual(found.map((l) => l.what), one.losses.map((l) => l[0]));
  one.losses.forEach((l, i) => assert.equal(foundLine(found[i], l[3]), wantedLine(l)));
}

for (const one of writes.cases) {
  test(`KF-22 KF-23 KF-05 KF-20 KF-21 ${one.name}`, () => {
    const module = readText(one.text), options = { target: formatOf(one.target), flavour: one.flavour ?? 'auto', sequence: one.sequence ?? 0 };
    const plan = trackerFormats.planWrite(module, options);
    if (one.refusals) {
      assert.deepEqual(plan.refusals.map((r, i) => `${r.code} ${r.message} ${placeOf(one.refusals[i]?.[1] ?? {}, r.place)}`),
        one.refusals.map(([what, place]) => `AMP7071 ${what} ${placeOf(place, place)}`));
      assert.equal(plan.bytes, 0);
      assert.throws(() => trackerFormats.write(module, options, plan.planId), RangeError);
      return;
    }

    assert.deepEqual(plan.refusals.map((r) => `${r.code} ${r.message}`), []);
    checkLosses(one, plan);
    if (one.chosen) assert.equal(plan.flavour, one.chosen);
    const file = trackerFormats.write(module, options, plan.planId), again = back(file);
    assert.equal(file.length, plan.bytes);
    assert.equal(again.profile.format, options.target);
    assertExpect(one.expect ?? {}, again);
    for (const [at, hex] of Object.entries(one.bytes ?? {})) {
      const from = parseInt(at, 16);
      assert.equal(Buffer.from(file.subarray(from, from + hex.length / 2)).toString('hex').toUpperCase(), hex, `at ${at}`);
    }

    // a list of losses that says the same is not the same plan
    for (const name of one.not_plan_of ?? []) {
      const other = caseOf(name), seen = trackerFormats.planWrite(readText(other.text), { target: formatOf(other.target), sequence: other.sequence ?? 0 });
      assert.deepEqual(seen.losses.map((l) => [l.what, l.count, l.changesSound]), plan.losses.map((l) => [l.what, l.count, l.changesSound]));
      assert.throws(() => trackerFormats.write(module, options, seen.planId), RangeError);
    }

    if (one.same) {
      const other = moduleDifferenceFind(module, again).map((d) => d.what);
      assert.deepEqual(other.filter((w) => w !== 'made with' && w !== 'saved with' && !w.endsWith('way it is stored')), []);
    }
  });
}

const targets = [['mod', 'pt'], ['mod', 'multi'], ['s3m', 'st3'], ['s3m', 'modern'], ['xm', 'ft2'], ['xm', 'mpt'], ['it', 'it214'], ['it', 'it215'], ['it', 'mpt'], ['mptm', 'mpt']];
for (const [target, flavour] of targets) {
  test(`KF-20 every file as ${target} (${flavour}) and read back`, () => {
    const options = { target: formatOf(target), flavour };
    for (const { name } of files.files) {
      const module = moduleOf(name), plan = trackerFormats.planWrite(module, options);
      assert.ok(plan.refusals.every((r) => r.code === 'AMP7071'), `${name}: ${plan.refusals.map((r) => `${r.code} ${r.message}`).join('; ')}`);
      if (plan.refusals.length > 0) continue;
      const file = trackerFormats.write(module, options, plan.planId);
      const again = { ...back(file), original: new Uint8Array(0) }, second = trackerFormats.planWrite(again, options);
      assert.deepEqual(second.refusals.map((r) => r.message), [], name);
      assert.deepEqual(second.losses.filter((l) => l.changesSound).map((l) => l.what), [], name);
      assert.ok(same(file, trackerFormats.write(again, options, second.planId)), `${name}: the second file has other bytes`);
    }
  });
}

test('KF-25 an unedited module is its own file', () => {
  for (const { name } of files.files) {
    const module = moduleOf(name), options = { target: module.profile.format }, plan = trackerFormats.planWrite(module, options);
    assert.deepEqual(plan.losses, [], name);
    assert.ok(same(bytesOf(name), trackerFormats.write(module, options, plan.planId)), name);
    assert.ok(same(bytesOf(name), module.original), name);
  }
});

for (const name of ['it-extended', 'mptm-everything', 'mod-tail']) {
  test(`KF-21 what AMPLE does not know stays after an edit: ${name}`, () => {
    const module = moduleOf(name), edited = { ...module, title: 'x' }, options = { target: module.profile.format };
    assert.ok(module.extras.length > 0);
    const made = back(trackerFormats.write(edited, options, trackerFormats.planWrite(edited, options).planId));
    assert.equal(made.title, 'x');
    for (const e of module.extras.filter((x) => !['.FSM', '0', 'current sequence'].includes(x.id)))
      assert.ok(made.extras.some((b) => b.id === e.id && b.place === e.place && same(b.data, e.data)), e.id);
  });
}

test('KF-22 only the plan that was seen is written', () => {
  const module = readText(caseOf('16 bits become 8').text), options = { target: TrackerFormat.Mod }, plan = trackerFormats.planWrite(module, options);
  assert.equal(plan.planId.length, 16);
  assert.equal(trackerFormats.planWrite(module, options).planId, plan.planId);
  assert.throws(() => trackerFormats.write(module, options, ''), RangeError);
  assert.throws(() => trackerFormats.write(module, { target: TrackerFormat.Xm }, plan.planId), RangeError);
  assert.throws(() => trackerFormats.write({ ...module, title: 'x' }, options, plan.planId), RangeError);
});

test('KF-22 the untouched file and one that is written again are two plans', () => {
  const module = moduleOf('it-214'), copy = { target: module.profile.format }, plan = trackerFormats.planWrite(module, copy);
  const again = { ...copy, flavour: plan.flavour }, other = trackerFormats.planWrite(module, again);
  assert.deepEqual([other.flavour, other.losses], [plan.flavour, plan.losses]);
  assert.ok(!same(trackerFormats.write(module, copy, plan.planId), trackerFormats.write(module, again, other.planId)));
  assert.throws(() => trackerFormats.write(module, again, plan.planId), RangeError);
});

test('KF-24 a file that is not the song is not given', () => {
  const module = readText(caseOf('a period between two notes').text), options = trackerWriteOptions(TrackerFormat.Mod);
  assert.equal(writePlannerMake(module, options, -1, null).plan.refusals.length, 0);
  // The last byte of the first cell: its C20 becomes C21.
  const broken = writePlannerMake(module, options, 1087, null);
  assert.deepEqual(broken.plan.refusals.map((r) => r.code), ['AMP7079']);
  assert.equal(broken.bytes.length, 0);
});

const value = {
  noise: (i, top, seed) => ((seed >>> 16) % (2 * top + 2)) - top - 1,
  silence: () => 0,
  saw: (i, top) => ((i * 5) % (2 * top + 2)) - top - 1,
  extremes: (i, top) => (i % 3 === 0 ? top : -top - 1),
};
for (const kind of Object.keys(value)) {
  test(`KF-16 unpacking a packed sample gives the sample: ${kind}`, () => {
    for (const frames of [1, 2, 1000, 0x4000, 0x4001, 0x8000, 0x8001]) {
      for (const wide of [false, true]) {
        for (const channels of [1, 2]) {
          const data = new Int16Array(frames * channels), top = wide ? 32767 : 127;
          for (let i = 0, seed = 7; i < data.length; i++) {
            seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
            data[i] = value[kind](i, top, seed);
          }

          for (const twice of [false, true]) {
            const parts = [];
            for (let c = 0; c < channels; c++) parts.push(Buffer.from(itCompressionPack(data, c, channels, frames, wide, twice, null)));
            const packed = new Uint8Array(Buffer.concat(parts));
            const made = itCompressionUnpack(contextOf(packed), 0, frames, channels, wide, twice);
            assert.ok(same(data, made.data), `${frames} frames, ${channels} channels, wide ${wide}, twice ${twice}`);
          }
        }
      }
    }
  });
}

test('KF-20 a file of AMPLE names the program whose rules it has', () => {
  for (const [format, profile] of [['s3m', 'scream-tracker-3-gus'], ['s3m', 's3m-openmpt'], ['it', 'schism'], ['mptm', 'openmpt-legacy'], ['xm', 'milkytracker']]) {
    const module = readText(`tracker 1\nformat ${format}\nprofile ${profile}\nchannel 1\nsample 1 file "s/small.wav" rate 8363 volume 64\n`
      + 'pattern 0 rows 64 { 0 1 C-5 01 }\nsequence 1 { 0 }\n');
    const options = { target: module.profile.format }, file = trackerFormats.write(module, options, trackerFormats.planWrite(module, options).planId);
    assert.equal(back(file).profile.name, profile);
    assert.equal(trackerFormats.sniff(file).profile, profile);
  }
});

test('KF-22 a plugin slot stands in the file as OpenMPT writes it', () => {
  const module = readText('tracker 1\nformat it\nchannel 1 plugin 1\nsample 1 file "s/small.wav" rate 8363 volume 64\n'
    + 'plugin 1 "wave" {\n  id 54504D4F 204F464C\n  data { AQID }\n  dry 0.5\n  program 3\n}\n'
    + 'pattern 0 rows 64 { 0 1 C-5 01 }\nsequence 1 { 0 }\n');
  const options = { target: TrackerFormat.It }, file = Buffer.from(trackerFormats.write(module, options, trackerFormats.planWrite(module, options).planId));
  // SaveMixPlugins (Load_it.cpp 2126-2168): 128 bytes, the length of the data and the data, and then the length of the parts that follow before those
  const slot = file.subarray(file.indexOf('FX00', 0, 'latin1'));
  assert.equal(slot.readUInt32LE(4), 128 + 4 + 3 + 4 + 16);
  // sample-compare-ok: the bytes of one slot
  assert.deepEqual([...slot.subarray(8 + 128, 8 + 155)], [3, 0, 0, 0, 1, 2, 3, 16, 0, 0, 0, ...Buffer.from('DWRT'), 0, 0, 0, 0x3F, ...Buffer.from('PROG'), 3, 0, 0, 0]);
});

test('KF-20 a file of AMPLE is not put right as one of an old OpenMPT', () => {
  for (const [format, profile] of [['it', 'it-openmpt'], ['mptm', 'openmpt']]) {
    const module = readText(`tracker 1\nformat ${format}\nprofile ${profile}\nchannel 1\nsample 1 file "s/small.wav" rate 8363 volume 64\n`
      + 'pattern 0 rows 64 { 0 1 C-5 01 }\nsequence 1 { 0 }\n');
    const options = { target: module.profile.format }, file = trackerFormats.write(module, options, trackerFormats.planWrite(module, options).planId);
    // sample-compare-ok: the quirk words
    assert.deepEqual([...back(file).profile.quirks.bits], [...module.profile.quirks.bits]);
    assert.equal(back(file).profile.mix, module.profile.mix);
  }
});
