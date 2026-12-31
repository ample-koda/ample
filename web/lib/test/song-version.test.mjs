import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { songVersionOf } from '../statements.mjs';
import { versionOf } from '../line-actions.mjs';

const { rows } = JSON.parse(readFileSync(new URL('../../../spec-tests/song-version/cases.json', import.meta.url), 'utf8'));

for (const row of rows) {
  test(`the version of a song: ${row.id}`, () => {
    const song = [...row.song, 'volume v { gain 1 dB }'];
    assert.equal(versionOf(song.join('\n')), row.stated);
    assert.equal(songVersionOf(song), row.stated);
  });
}
