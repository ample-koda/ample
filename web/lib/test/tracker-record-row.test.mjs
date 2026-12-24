// What is played along with the song while it is not known yet which row sounds (the song is still walked): it waits, and lands on the row that was heard.
// The twin of TrackerRowsHeldTests.cs. The player is one of the test, so nothing depends on how fast a machine is.
import test from 'node:test';
import assert from 'node:assert/strict';
import { moduleOfText, songText } from './tracker-songs.mjs';
import { gridState } from '../tracker-host/grid-model.mjs';
import { trackerEdit } from '../tracker/index.mjs';
import { cellCodec } from '../tracker/text/facade.mjs';

class FakeElement {
  constructor() { this.style = { setProperty() {} }; this.classList = { add() {} }; }
  append() {}
  setAttribute() {}
  removeAttribute() {}
  addEventListener() {}
}
Object.assign(globalThis, {
  document: { createElement: () => new FakeElement(), activeElement: null },
  localStorage: { getItem: () => JSON.stringify({ hear: false, recordOff: true }), setItem() {} },
  requestAnimationFrame: () => 1, cancelAnimationFrame() {},
});
const { TrackerTransport } = await import('../../app/tracker/view-play.js');

const ROW = 5292, RATE = 44100;
const ROWS = Array.from({ length: 16 }, (_, row) => ({ frame: row * ROW, order: 0, pattern: 0, row, speed: 6, tempoTenThousandths: 1250000 }));

// a view that plays at row 3 with the cursor on row 12 of channel 4; known: up to which frame the music is walked
function playing({ known = 0, told = true } = {}) {
  let text = songText('tiny').split('\n').filter((l) => !/^\s+\d+ {2}/.test(l)).join('\n');
  const said = [], steps = [], now = { version: 1, frame: 3 * ROW + 100, known, told };
  const controller = {
    module: moduleOfText(text).module, editable: true, grid: gridState({ row: 12, channel: 4, record: true, follow: true }),
    set(make) { this.grid = make(this.grid); },
    run(command) {
      const made = trackerEdit.apply(text, command, () => null);
      assert.ok(made.patches.length > 0, made.issues.map((i) => i.message).join());
      text = trackerEdit.patched(text, made.patches);
      steps.push(command.op);
      this.module = moduleOfText(text).module;
    },
    do(make) {
      const step = make(this.grid, this.module);
      if (!step) return;
      this.grid = step.next;
      if (step.status) said.push(step.status);
      if (step.command) this.run(step.command);
    },
  };
  const view = { controller, host: {}, page: {}, heads: { levels() {} }, say: (line) => said.push(line), showPlaying() {}, allowed: () => true, settings() {}, lineOfCursor() {} };
  const transport = new TrackerTransport(view, async () => null);
  const player = {
    playing: true, versions: new Map([[1, now]]), keyUp() {}, keysUp() {}, close() {},
    rowsAt(version, frame) { const v = this.versions.get(version); return !v || (v.known !== null && frame >= v.known) ? null : v.rows ?? ROWS; },
    heard() { return this.playing && now.told ? { version: now.version, frame: now.frame, rows: this.rowsAt(now.version, now.frame) ?? [], pattern: -1, rate: RATE, levels: [] } : null; },
    stop() { this.playing = false; },
  };
  transport.player = player;
  const notes = () => {
    const { cells, channels } = controller.module.patterns[0], all = [];
    cells.forEach((c, i) => { if (c.note) all.push(`${Math.floor(i / channels)}:${(i % channels) + 1} ${cellCodec.noteName(c.note)}`); });
    return all;
  };
  // the walk goes on: a key up of another key is the moment that the transport looks again here, as the frame of the screen is in the page
  const walked = (frame = null) => { now.known = frame; transport.piano(99, false); };
  return { transport, player, controller, now, said, steps, notes, walked };
}

test('W-UI-22 a key while the rows are known lands on the row that is heard, and the cursor stays', () => {
  const p = playing({ known: null });
  p.transport.piano(0, true);
  assert.deepEqual(p.notes(), ['3:4 C-4']);
  assert.equal(p.controller.grid.row, 12);
  p.now.frame = 6 * ROW;
  p.transport.piano(0, false);
  assert.deepEqual(p.notes(), ['3:4 C-4', '6:4 ===']);
});

test('W-UI-22 a key while the rows are not known yet waits and lands on the row that was heard, in one step', () => {
  const p = playing();
  p.transport.piano(0, true);
  assert.deepEqual([p.notes(), p.steps, p.said], [[], [], []], 'nothing is written at the cursor');
  p.now.frame = 6 * ROW;
  p.transport.piano(0, false);
  p.now.frame = 9 * ROW;   // it is known later than it was heard
  p.walked();
  assert.deepEqual(p.notes(), ['3:4 C-4', '6:4 ===']);
  assert.deepEqual(p.steps, ['set', 'set']);
  assert.equal(p.controller.grid.row, 12);
});

test('W-UI-22 what was played stays in its order, with the octave and channel of its moment', () => {
  const p = playing();
  p.transport.piano(0, true);
  p.controller.set((g) => ({ ...g, channel: 3, octave: 5 }));
  p.now.frame = 5 * ROW;
  p.transport.piano(4, true);
  p.walked(4 * ROW);   // the first is known, the second is not
  assert.deepEqual(p.notes(), ['3:4 C-4']);
  p.walked();
  assert.deepEqual(p.notes(), ['3:4 C-4', '5:3 E-5']);
});

test('W-UI-22 a sound that just began and was not told of yet is not "nothing plays"', () => {
  const p = playing({ known: null, told: false });
  p.transport.piano(0, true);
  assert.deepEqual(p.notes(), []);
  p.now.told = true;
  p.walked();
  assert.deepEqual(p.notes(), ['3:4 C-4']);
});

for (const known of [null, 0]) {
  test(`W-UI-22 a chord of a MIDI keyboard goes to the row that is heard, ${known === null ? 'known' : 'not known yet'}`, () => {
    const p = playing({ known });
    p.controller.set((g) => ({ ...g, channel: 1 }));
    for (const pitch of [48, 52, 55]) p.transport.midi('on', pitch, 127);
    p.transport.midi('off', 48, 0);
    if (known === 0) assert.deepEqual(p.notes(), []);
    p.walked();
    assert.deepEqual(p.notes(), ['3:1 C-4', '3:2 E-4', '3:3 G-4']);
    assert.deepEqual(p.steps, ['set-many']);
    p.transport.close();
  });
}

test('W-UI-22 when the music stops before the row is known, that is said and nothing is written', () => {
  const p = playing();
  p.transport.piano(0, true);
  p.transport.stop();
  p.walked();
  assert.deepEqual(p.notes(), []);
  assert.deepEqual(p.said, ['The note was not written: the music stopped before it was known which row sounded.']);
});

test('W-UI-22 when the row is gone from the music, that is said and nothing is written', () => {
  const p = playing();
  p.transport.piano(0, true);
  p.controller.run({ op: 'pattern-resize', pattern: 0, rows: 2 });
  p.walked();
  assert.deepEqual(p.notes(), []);
  assert.match(p.said.join(), /the row that sounded is not in the music any more/);
});

test('W-UI-22 when the music goes over to a changed text, its rows are asked of the version that sounds now', () => {
  const p = playing();
  p.transport.piano(0, true);
  p.player.versions.set(1, { known: 0 });
  p.player.versions.set(2, p.now);
  p.now.version = 2;
  p.walked();
  assert.deepEqual(p.notes(), ['3:4 C-4']);
});

test('W-UI-22 without Follow, or when nothing plays, the cursor is the place', () => {
  for (const change of [(p) => p.controller.set((g) => ({ ...g, follow: false })), (p) => { p.player.playing = false; }]) {
    const p = playing();
    change(p);
    p.transport.piano(0, true);
    assert.deepEqual(p.notes(), ['12:4 C-4']);
  }
});
