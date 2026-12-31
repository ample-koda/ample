// Where a clip gets no notes because of a gap in what gives them, the same table as NoteGapsTests (C#). Run: node --test web/lib/test/
import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import { noteGaps } from '../note-gaps.mjs';
import { derivePlaylist } from '../playlist-model.mjs';
import { documentOf, templates } from './twin-graph.mjs';

const { cases } = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/clip-placements/note-gaps.json', import.meta.url), 'utf8'));
for (const { name, song, instrument, clips } of cases) {
  test(`note gaps: ${name}`, () => {
    const doc = documentOf(song), blocks = new Map(doc.blocks.map((b) => [b.name, b]));
    for (const { at, length, silent } of clips) assert.deepEqual(noteGaps(blocks, song.version, instrument, at, length), silent);
  });
}

test('every clip of the Playlist says it, also when there is nothing to say', () => {
  const { song } = cases[0], doc = documentOf({ ...song, blocks: [...song.blocks, { name: 'out', type: 'master', from: ['lead.audio -> audio'] }] });
  assert.deepEqual(derivePlaylist(doc, templates).lines[0].clips.map((c) => c.silent), [[{ at: 2, length: 1, by: ['riff'] }]]);
  const older = { ...doc, project: { ample: 3 } };
  assert.deepEqual(derivePlaylist(older, templates).lines[0].clips.map((c) => c.silent), [[]]);
});
