import test from 'node:test';
import assert from 'node:assert/strict';
import { readEmbedded, sequencePart } from '../embedded-seq.mjs';

// how a page reads a sequence that is kept in the song; the edits are the `kept.*` cases of spec-tests/song-edits/kept.json
const song = `sequencer a {
  lanes lane1=kick
  sequence {
    sequencer 1
    channel kick drum

    pattern v bars=1
      kick x...
  }
}
sequencer b {
  file x.ampleseq
}
`;

test('the sequence of a block is read as the text of a file', () => {
  assert.equal(readEmbedded(song, 0), 'sequencer 1\nchannel kick drum\n\npattern v bars=1\n  kick x...');
  assert.equal(readEmbedded(song.replaceAll('\n', '\r\n'), 0), 'sequencer 1\nchannel kick drum\n\npattern v bars=1\n  kick x...');
  assert.equal(readEmbedded(song, 10), null);
});

test('the place of the sequence and the end of its block are known', () => {
  const part = sequencePart(song, 0);
  assert.deepEqual([part.open, part.close, part.blockEnd], [2, 8, 9]);
  assert.deepEqual([sequencePart(song, 10).open, sequencePart(song, 10).blockEnd], [-1, 12]);
});
