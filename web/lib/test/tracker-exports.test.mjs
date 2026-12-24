// What AMPLE writes, against what libopenmpt makes of it: stored numbers, so that a reader and a writer that share a mistake are caught without the other player.
import test from 'node:test';
import assert from 'node:assert/strict';
import { corpusJson } from './tracker-fixtures.mjs';
import { exportApart, exportFile, exportMeasure, exportNames, exportSound, exportSource, EXPORT_FORMATS } from './tracker-exports.mjs';

const stored = corpusJson('exports.json');

for (const name of exportNames) {
  test(`KF-22 the files of ${name} sound here as in libopenmpt`, () => {
    const module = exportSource(name);
    for (const format of EXPORT_FORMATS) {
      const one = stored.files.find((f) => f.name === name && f.format === format), { bytes } = exportFile(module, format);
      assert.equal(bytes === null, one === undefined, `${name} as ${format}`);
      if (bytes === null) continue;
      const own = exportMeasure(exportSound(bytes, format)), [level, cents] = exportApart(own, one.halves);
      assert.ok(own.length <= one.halves.length && own.length >= one.halves.length - 1, `${name} as ${format}: ${own.length} halves of a second, not ${one.halves.length}`);
      assert.ok(level <= one.apart[0] && cents <= one.apart[1], `${name} as ${format}: ${level.toFixed(2)} dB and ${cents.toFixed(1)} cents apart`);
    }
  });
}

test('KF-22 no sample in an S3M has a rate over 16 bits', () => {
  const song = exportSource('signal-lamp');
  for (const rate of [65535, 65536, 65537, 131071, 131072, 176400, 16777215]) {
    const { bytes } = exportFile({ ...song, samples: song.samples.map((s) => ({ ...s, c5Rate: rate })) }, 'S3m'), view = new DataView(bytes.buffer, bytes.byteOffset);
    const heads = 0x60 + view.getUint16(0x20, true), count = view.getUint16(0x22, true);
    assert.equal(count, 8);
    for (let i = 0; i < count; i++) {
      const written = view.getUint32(view.getUint16(heads + i * 2, true) * 16 + 0x20, true);
      assert.ok(written >= 32768 && written <= 65535, `${rate} is written as ${written}`);
    }
  }
});
