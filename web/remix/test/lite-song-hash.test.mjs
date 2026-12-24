import test from 'node:test';
import assert from 'node:assert/strict';
import { remixHref } from '../../../docs-site/lib/md.mjs';
import { songFromHash, songInHash } from '../lite-song-hash.mjs';

const song = 'composition "Pluck é" { ample 3  tempo 96  master-seed 7 }\n\nsynth s at 1 for 2 {\n  wave saw   # a | and & stay\n}\n';

test('a docs Remix link carries its song, so it opens without the share (it never expires)', () => {
  const href = remixHref(song, 'A pluck & a pad');
  assert.match(href, /^https:\/\/remix\.ample-koda\.dev\/mix\/[0-9A-F]{8}#song=[A-Za-z0-9_-]+&title=/);
  const hash = href.slice(href.indexOf('#'));
  assert.equal(songInHash(hash), true);
  assert.deepEqual(songFromHash(hash), { text: song, title: 'A pluck & a pad' });
});

test('a hash without a song is not taken for one', () => {
  for (const hash of ['', '#', '#manage=ABC', '#demo=x', '#song=']) assert.equal(songInHash(hash), false, hash);
  assert.equal(songFromHash('#manage=ABC'), null);
});

test('a Windows line ending in the docs is the same song as a Unix one', () => {
  const crlf = remixHref(song.replace(/\n/g, '\r\n'));
  assert.equal(crlf, remixHref(song));
  assert.equal(songFromHash(crlf.slice(crlf.indexOf('#'))).text, song);
});
