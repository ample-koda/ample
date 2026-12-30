// A block type is named in many tables that nothing ties together. The tracker is the sister of the sequencer (files, lanes, a live twin, an editor), so a line that names the
// sequencer names the tracker close by, or stands here with the reason why it is not about the tracker. The twin for C#: NewBlockTypeCoverageTests.cs.
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import test from 'node:test';

const WEB = new URL('../../', import.meta.url), NEAR = 4;
// the file, how many lines of it name the sequencer alone, and why the tracker does not belong there
const ALONE = {
  'app/clientside-preview.js': [1, 'the branch of the sequencer; the tracker has its own a few lines further'],
  'app/keymap.js': [1, 'a search word of the command of the rack; the command of the tracker comes next'],
  'app/live-local.js': [3, 'the branch of the sequencer, and its form on the clock of a song with later tempos; the tracker has its own a few lines further and plays that clock in the tracker host'],
  'app/panels.js': [1, 'the button of the sequencer; that of the tracker comes next'],
  'app/performance-view.js': [1, 'the patterns of a sequence; those of a tracker come next'],
  'app/pattern-player.js': [1, 'PAT plays one pattern of a sequence; a tracker plays from its own window'],
  'app/playlist.js': [1, 'the patterns of a sequence on the Playlist'],
  'app/rack.js': [5, 'the rack edits the channels of a sequence; a tracker is a row that opens its own window'],
  'app/roll-views.js': [1, 'the roll of a channel of a sequence; the notes of a tracker are cells'],
  'app/sequencer-gestures.js': [1, 'the gestures of the editor of the sequencer'],
  'app/sequencer.js': [6, 'the editor of the sequencer itself'],
  'lib/ample-steps.mjs': [5, 'old readings and the math word: a tracker is ample 4 only, always exact, and plays no SFZ file'],
  'lib/block-activity.mjs': [1, 'the tracker is with the instruments of the same table'],
  'lib/clock-instruments.mjs': [1, 'the sequencer on the clock of a song with later tempos or meters; the tracker is made on that clock by the tracker host (plan/tracker/LIVE-TEMPO.md)'],
  'lib/clock-preview.mjs': [2, 'the sequencer on the clock of a song with later tempos or meters, and the level of its tones; the tracker is made on that clock by the tracker host'],
  'lib/clientside-sequencer.mjs': [1, 'the renderer of the sequencer itself'],
  'lib/dsp-song-render.mjs': [1, 'a conformance song of the sequencer, with the older words of its version; the tracker has its own vectors'],
  'lib/curve-parameters.mjs': [1, 'a generated table in alphabetical order; the tracker has its own row'],
  'lib/pattern-choice.mjs': [1, 'the blocks PAT plays; a tracker plays from its own window'],
  'lib/rack-model.mjs': [3, 'the channels of a sequence; a tracker is a row that opens its own window'],
  'lib/roll-target.mjs': [1, 'F7 on a sequencer opens its channel; the notes of a tracker are cells'],
  'lib/sequencer-lanes.mjs': [1, 'words of the text of a sequence'],
  'lib/tempo-map-references.mjs': [6, 'the conformance songs of the sequencer on that clock; the tracker has its own vectors in the tracker host'],
  'lib/tied-bends.mjs': [1, 'the notes of a sequence; a tracker has slides, no tied notes'],
};

function aloneIn(text) {
  const lines = text.split(/\r?\n/), alone = [];
  lines.forEach((line, i) => {
    if (!/["'`]sequencer["'`]/.test(line) || /^\s*(?:\/\/|\*)/.test(line)) return;
    if (!lines.slice(Math.max(0, i - NEAR), i + NEAR + 1).some((l) => /tracker/i.test(l))) alone.push(i + 1);
  });
  return alone;
}

test('where the sequencer is named the tracker is too', () => {
  const found = new Map();
  for (const folder of ['lib', 'app', 'remix']) {
    for (const name of readdirSync(new URL(`${folder}/`, WEB), { recursive: true })) {
      const file = `${folder}/${String(name).replaceAll('\\', '/')}`;
      if (!/\.m?js$/.test(file) || /\/(?:test|demos|node_modules)\//.test(file)) continue;
      const lines = aloneIn(readFileSync(new URL(file, WEB), 'utf8'));
      if (lines.length) found.set(file, lines);
    }
  }
  const wrong = [];
  for (const [file, lines] of found) {
    const allowed = ALONE[file]?.[0] ?? 0;
    if (lines.length > allowed) wrong.push(`${file}: 'sequencer' without the tracker close by at line ${lines.join(', ')} (${allowed} allowed)`);
  }
  for (const [file, [allowed]] of Object.entries(ALONE)) {
    if ((found.get(file)?.length ?? 0) < allowed) wrong.push(`${file}: ${allowed} allowed and ${found.get(file)?.length ?? 0} found: lower the number`);
  }
  assert.deepEqual(wrong, []);
});

test('a line far from the tracker is found and a comment is not', () => {
  assert.deepEqual(aloneIn("case 'sequencer':\n\n\n\n\ncase 'tracker':"), [1]);
  assert.deepEqual(aloneIn("case 'sequencer':\n\n\n\ncase 'tracker':"), []);
  assert.deepEqual(aloneIn("  // a 'sequencer'"), []);
});
