// Readers of the tracker formats in JavaScript, over the same files as ReaderTests.cs.
import test from 'node:test';
import assert from 'node:assert/strict';
import { assertExpect, bytesOf, files } from './tracker-fixtures.mjs';
import { formatReaderRead, formatReaderSniff } from '../tracker/formats/format-reader.mjs';
import { CodePage, textCodecByteOf, textCodecCharOf, textCodecDecode, textCodecEncode } from '../tracker/formats/text-codec.mjs';
import { effectLettersAll, effectLettersEffectOf, effectLettersLetterOf } from '../tracker/formats/effect-letters.mjs';
import { sampleCodingRead, sampleCodingWrite } from '../tracker/formats/sample-coding.mjs';
import { itCompressionPack, itCompressionUnpack } from '../tracker/formats/it-compression.mjs';
import { Bytes } from '../tracker/formats/bytes.mjs';
import { TrackerFormat, TrackerSeverity } from '../tracker/model/enums.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { SampleStorage, sampleSource } from '../tracker/model/sample.mjs';

for (const file of files.files) {
  test(`${file.ids} ${file.name} is read as it was made`, () => {
    const bytes = bytesOf(file.name);
    const read = formatReaderRead(bytes, TrackerLimitsK.Default, null, null);
    assert.ok(read.module, read.issues.map((i) => `${i.code} ${i.message}`).join('; '));
    assertExpect(file.expect, read.module);
    for (const code of file.issues ?? []) assert.ok(read.issues.some((i) => i.code === code), code);
    assert.ok(!read.issues.some((i) => i.severity === TrackerSeverity.Error));
    assert.equal(formatReaderSniff(bytes).title, read.module.title);
    assert.equal(formatReaderSniff(bytes).format, read.module.profile.format);
  });
}

for (const file of files.refused) {
  test(`KF-04 ${file.name} is refused with a reason`, () => {
    const read = formatReaderRead(bytesOf(file.name), TrackerLimitsK.Default, null, null);
    assert.equal(read.module, null);
    const errors = read.issues.filter((i) => i.severity === TrackerSeverity.Error);
    assert.deepEqual(errors.map((i) => i.code), [file.code]);
    assert.ok(errors[0].message.includes(file.says ?? ''));
  });
}

test('every character of a code page comes back', () => {
  for (const page of [CodePage.Latin1, CodePage.Dos, CodePage.Windows]) {
    for (let b = 1; b < 256; b++) assert.equal(textCodecByteOf(textCodecCharOf(b, page), page), b);
  }
  assert.equal(textCodecDecode(Uint8Array.of(128, 130, 0, 32), CodePage.Dos), 'Çé');
  const cut = textCodecEncode('a€b', CodePage.Dos, 2);
  assert.equal(String([...cut.data]), '97,63');
  assert.equal(cut.lost, 2);
});

test('letters and numbers of effects go both ways', () => {
  for (const format of Object.values(TrackerFormat)) {
    for (const letter of effectLettersAll(format)) assert.equal(effectLettersLetterOf(format, effectLettersEffectOf(format, letter, 1)), letter);
  }
  assert.equal(effectLettersAll(TrackerFormat.Mod), '0123456789ABCDEF');
});

test('samples go into a file and come out the same', () => {
  const wide = Int16Array.of(0, 1, -1, 32767, -32768, 1234, -4321, 77), small = Int16Array.of(0, 1, -1, 127, -128, 12, -43, 77);
  for (const storage of [SampleStorage.Raw, SampleStorage.Delta]) {
    for (let kind = 0; kind < 16; kind++) {
      const is16 = (kind & 1) !== 0, channels = (kind & 2) !== 0 ? 2 : 1, data = is16 ? wide : small;
      const source = sampleSource(storage, (kind & 4) !== 0, (kind & 8) !== 0 && is16);
      const bytes = sampleCodingWrite(data, 8 / channels, channels, is16, source);
      const back = sampleCodingRead(new Bytes(bytes, bytes.length), 0, 8 / channels, channels, is16, source);
      assert.equal(String([...back.data]), String([...data]));
    }
  }
});

test('KF-16 packed samples come back and are smaller', () => {
  const wide = Int16Array.from({ length: 0x4000 * 2 + 77 }, (_, i) => i % 1000 < 500 ? (i % 63) * 500 - 15000 : i % 7);
  const small = Int16Array.from({ length: 0x8000 + 5 }, (_, i) => i % 4000 < 3000 ? Math.trunc(i / 100) % 90 : (i * 91) << 24 >> 24);
  for (let kind = 0; kind < 8; kind++) {
    const is16 = (kind & 1) !== 0, twice = (kind & 2) !== 0, channels = (kind & 4) !== 0 ? 2 : 1, data = is16 ? wide : small;
    const frames = Math.trunc(data.length / channels), packed = [];
    for (let c = 0; c < channels; c++) for (const b of itCompressionPack(data, c, channels, frames, is16, twice, null)) packed.push(b);
    assert.ok(packed.length < data.length * (is16 ? 2 : 1));
    const back = itCompressionUnpack(new Bytes(Uint8Array.from(packed), packed.length), 0, frames, channels, is16, twice);
    assert.equal(back.cut, false);
    assert.equal(back.used, packed.length);
    assert.equal(back.data.findIndex((v, i) => v !== data[i]), -1, `kind ${kind}`);
  }
});
