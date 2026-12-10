import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { parseGrid, parseGridLenient, levelOf, mergeGrid, upgradeGrids, playParams, songVersion, chokeWithoutSelf } from '../drum-grid.mjs';

// The shared tables of the drum grid (NT11); tests/Ample.Language.Tests/DrumStepGridTests.cs reads the same files.
const read = (name) => JSON.parse(readFileSync(new URL(`../../../spec-tests/drum-grid/${name}`, import.meta.url), 'utf8'));
const shape = (s) => [s.text, s.base, s.strength, s.nudge, s.roll, s.chance, s.extra, levelOf(s), s.rollStep ?? 0];

test('every strict row of the shared table reads the same', () => {
  for (const row of read('steps.json').strict) {
    const r = parseGrid(row.grid);
    if (row.error) { assert.equal(r.steps, null, row.grid); assert.ok(r.error, row.grid); continue; }
    assert.equal(r.error, null, row.grid);
    assert.deepEqual(r.steps.map(shape), row.steps, row.grid);
  }
});

test('the lenient reading keeps what the older grids meant', () => {
  for (const row of read('steps.json').lenient) assert.equal(parseGridLenient(row.grid).map(levelOf).join(''), row.levels, row.grid);
});

test('an editor that changes one step writes only that step back', () => {
  for (const [grid, cells, expected] of read('edits.json').cases) {
    const tokens = parseGrid(grid).steps.map((s) => s.text);
    const text = mergeGrid(cells, tokens);
    assert.equal(text, expected, `${grid} -> ${cells}`);
    assert.equal(parseGrid(text).steps.map(levelOf).join(''), cells, `${text} reads back as the cells`);
  }
});

test('a click in the web step editor writes the same text as Serendipity and keeps every other step', async () => {
  const { parseDrums, cycleCell, formatDrums, DRUM_CYCLE, VELOCITY_CYCLE } = await import('../stepseq-model.js');
  const table = read('editor.json');
  for (const [pattern, voice, step, cycle, expected] of table.cases) {
    const parsed = parseDrums(pattern, table.width);
    assert.equal(parsed.error, null, pattern);
    const voices = parsed.voices.map((v, i) => (i === voice ? { ...v, steps: cycleCell(v.steps, step, cycle === 'drum' ? DRUM_CYCLE : VELOCITY_CYCLE, table.width) } : v));
    assert.equal(formatDrums(voices, table.width), expected, `${pattern} voice ${voice} step ${step}`);
  }
});

// issue 1837: ample 1 reads a digit after x X o f as a step of its own; the upgrade writes the same steps for ample 2 (DrumStepGridTests reads the same rows)
test('in an ample 1 song a digit after a hit is a step of its own', () => {
  for (const row of read('steps.json').ample1) {
    assert.equal(parseGridLenient(row.grid, 1).map(levelOf).join(''), row.levels, row.grid);
    assert.equal(parseGrid(row.grid, 1).steps !== null, row.strict, row.grid);
  }
  assert.equal(parseGrid('x7').steps.length, 1);
});

test('the upgrade writes the same steps and levels for ample 2', () => {
  const feel = (s) => [levelOf(s), s.nudge, s.chance, s.extra, s.roll];
  for (const [old, expected] of read('steps.json').upgrade) {
    assert.equal(upgradeGrids(old), expected, old);
    for (const lane of old.split(/[ ;]/).filter((l) => l.includes(':'))) {
      const grid = lane.slice(lane.indexOf(':') + 1).split('@')[0];
      assert.deepEqual(parseGridLenient(upgradeGrids('v:' + grid).slice(2)).map(feel), parseGridLenient(grid, 1).map(feel), lane);
    }
  }
});

test('an editor writes an ample 1 grid with plain digits', () => {
  for (const [grid, cells, expected] of read('edits.json').ample1) {
    const text = mergeGrid(cells, parseGrid(grid, 1).steps.map((s) => s.text), 1);
    assert.equal(text, expected, `${grid} -> ${cells}`);
    assert.equal(parseGrid(text, 1).steps.map(levelOf).join(''), cells);
  }
});

test('the browser plays an ample 1 song with the grids of its migration', async () => {
  const { kitHits } = await import('../drum-kits.mjs');
  assert.equal(songVersion(null), 1);
  assert.equal(songVersion({ ample: 2 }), 2);
  const old = { kit: 'ample-circuit', pattern: 'kick:x7..X9..o3..x7.. snare:....x7......x...', tempo: 120 };
  // the migration also writes the name of the kit that ample 1 played (classic); kick and snare are the same in every name
  const migrated = { kit: 'ample-circuit classic', pattern: 'kick:xx7..Xx9..ox3..xx7.. snare:....xx7......x...', tempo: 120 };
  assert.deepEqual(playParams(old, 1), migrated);
  assert.equal(playParams(migrated, 2), migrated);
  // the kit the browser plays itself (the built-in sound of 0.1.32 plays only beat-A and beat-B in the browser; grids are built by the server)
  const hits = (params) => kitHits({ kit: 'ample-circuit', params, seed: '7', sampleRate: 44100, firstBar: 1, bars: 1, activeBars: [1] }).hits;
  const made = hits(playParams(old, 1));
  assert.equal(made.length, 11);   // 8 kicks and 3 snares
  assert.deepEqual(made, hits(migrated));
  assert.notDeepEqual(hits(old), made);   // read as ample 2, x7 is one step: the rhythm moves
});

test('a click in an ample 1 song writes digits as steps of their own, in the web as in Serendipity', async () => {
  const { parseDrums, cycleCell, formatDrums, DRUM_CYCLE, VELOCITY_CYCLE } = await import('../stepseq-model.js');
  const table = read('editor.json');
  for (const [pattern, voice, step, cycle, expected] of table.ample1) {
    const parsed = parseDrums(pattern, table.width, 1);
    assert.equal(parsed.error, null, pattern);
    const voices = parsed.voices.map((v, i) => (i === voice ? { ...v, steps: cycleCell(v.steps, step, cycle === 'drum' ? DRUM_CYCLE : VELOCITY_CYCLE, table.width) } : v));
    assert.equal(formatDrums(voices, table.width, 1), expected, `${pattern} voice ${voice} step ${step}`);
  }
});

test('a drums block of an ample 1 song that names no kit plays the kit of 0.1.32, as its migration writes', () => {
  assert.equal(playParams({ pattern: 'beat-A' }, 1).kit, 'ample-legacy-v0.1.32');
  assert.equal(playParams({ pattern: 'beat-A', kit: '808' }, 1).kit, '808 classic');   // the name of the kit in ample 1
  assert.equal(playParams({ pattern: 'beat-A', set: 'samples/kit' }, 1).kit, undefined);
  assert.equal(playParams({ pattern: 'beat-A' }, 2).kit, undefined);   // ample 2: ample-circuit (AMP1127)
});

// the twin of DrumChoke.WithoutSelf and of the ample 1 step (tests/Ample.Language.Tests/DrumSelfChokeStepTests.cs has the same rows)
test('an ample 1 kit leaves a self name out of choke; the sound of 0.1.32 and ample 2 keep it', () => {
  const rows = [['crash:crash', '""'], ['crash:crash,hat', 'crash:hat'], ['Crash:CRASH,hat', 'Crash:hat'], ['"open:hat; crash:crash"', '"open:hat"'],
    ['"open:hat,open; crash:ride"', '"open:hat; crash:ride"'], ['open:hat', 'open:hat'], ['nothing', 'nothing'], ['', '']];
  for (const [written, expected] of rows) assert.equal(chokeWithoutSelf(written), expected, written);
  for (const kit of [{ kit: '808' }, { kit: 'samples/kit' }, { set: 'samples/kit' }, { kit: 'ample-legacy-v0.1.32', set: 'samples/kit' }]) {
    assert.equal(playParams({ ...kit, choke: 'crash:crash,hat' }, 1).choke, 'crash:hat', JSON.stringify(kit));
  }
  for (const kit of [{}, { kit: 'ample-legacy-v0.1.32' }, { kit: 'builtin' }, { kit: 'kit/tape' }]) {
    assert.equal(playParams({ ...kit, choke: 'crash:crash,hat' }, 1).choke, 'crash:crash,hat', JSON.stringify(kit));
  }
  assert.equal(playParams({ kit: 'samples/kit', choke: 'crash:crash,hat' }, 2).choke, 'crash:crash,hat');
});
