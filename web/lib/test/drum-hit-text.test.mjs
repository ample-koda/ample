// One hit of a drums block as a song text for the server (drum-hit-text.mjs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { drumHitText } from '../drum-hit-text.mjs';

const song = `composition "t" { ample 3 tempo 120 master-seed 1 }

drums beat pinned@1.0 at 1 for 8, 17 for 8 as "drop" lock freeze plan {
  kit "a { kit"   # not a brace {
  pattern "kick:x...
    snare:..x."
  song "verse*2"
  humanize 20
  voice kick {
    pattern-of 3
    level -3 dB
  }
  from seq.sequence -> sequence
  choke "hat:open"
}

mixer mix {
  from beat.audio -> audio1
}`;

test('the block plays one hit in two bars, with its kit and voices', () => {
  assert.equal(drumHitText(song, 'beat', 'snare', 8), `composition "t" { ample 3 tempo 120 master-seed 1 }

drums beat pinned@1.0 at 1 for 2 {
  kit "a { kit"   # not a brace {
  voice kick {
    pattern-of 3
    level -3 dB
  }
  choke "hat:open"
  pattern "snare:X......."
}

mixer mix {
  from beat.audio -> audio1
}`);
});

test('a block that is not there or is not closed is refused, and one on one line is read', () => {
  assert.equal(drumHitText(song, 'beats', 'kick'), null);
  assert.equal(drumHitText('drums d { kit 808 }', 'd', 'kick'), drumHitText('drums d {\n  kit 808\n}', 'd', 'kick'));
  assert.equal(drumHitText('drums d {\n  kit 808\n', 'd', 'kick'), null);   // no end
});

test('sixteen steps in a bar of four beats', () => {
  assert.match(drumHitText('drums d {\n}', 'd', 'kick'), /pattern "kick:X\.{15}"/);
});
