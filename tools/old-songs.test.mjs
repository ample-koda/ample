// The old-song corpus (#2518): the manifest and the folder agree, and the PCM hash reads only the data chunk. The render itself runs in check-all.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { MANIFEST, readManifest, songs, pcmHash } from './old-songs.mjs';

test('every song of the corpus has one row with its provenance, and every row a song', () => {
  const rows = readManifest(readFileSync(MANIFEST, 'utf8'));
  assert.deepEqual(rows.map((r) => r.song).sort(), songs());
  for (const r of rows) {
    assert.match(r.pcm_sha256, /^[0-9a-f]{64}$/, r.song);
    assert.match(r.asset_sha256, /^[0-9a-f]{64}$/, r.song);
    assert.match(r.release, /^ample-v[0-9]+\.[0-9]+\.[0-9]+$/, r.song);
    assert.ok(r.asset && r.platform && r.command, r.song);
  }
});

test('the songs state their version, and none is newer than the release that rendered it reads', () => {
  for (const song of songs()) {
    const text = readFileSync(new URL(`../spec-tests/old-songs/${song}`, import.meta.url), 'utf8');
    const version = /\{ ample ([0-9]+) /.exec(text)?.[1];
    assert.ok(version, `${song}: no ample N`);
    assert.ok(song.includes(`-a${version}`), `${song}: the name does not say ample ${version}`);
    assert.ok(Number(version) <= 2, `${song}: ample-v0.2.2 reads ample 1 and 2 only`);
  }
});

test('the hash covers the samples only: another header field gives the same hash', () => {
  const wav = (rate) => {
    const b = Buffer.alloc(44 + 4);
    b.write('RIFF', 0); b.writeUInt32LE(40, 4); b.write('WAVE', 8); b.write('fmt ', 12); b.writeUInt32LE(16, 16); b.writeUInt16LE(1, 20); b.writeUInt16LE(1, 22);
    b.writeUInt32LE(rate, 24); b.writeUInt32LE(rate * 2, 28); b.writeUInt16LE(2, 32); b.writeUInt16LE(16, 34); b.write('data', 36); b.writeUInt32LE(4, 40);
    b.writeInt16LE(1000, 44); b.writeInt16LE(-1000, 46);
    return b;
  };
  const samples = Buffer.alloc(4); samples.writeInt16LE(1000, 0); samples.writeInt16LE(-1000, 2);
  assert.equal(pcmHash(wav(44100)), createHash('sha256').update(samples).digest('hex'));
  assert.equal(pcmHash(wav(44100)), pcmHash(wav(48000)));
  assert.throws(() => pcmHash(Buffer.from('RIFF....WAVEjunk')), /no data chunk/);
});
