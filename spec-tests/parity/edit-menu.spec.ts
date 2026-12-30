import { test, expect, type Page } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { api, emptySpot, freshServerPerTest, node, openApp, ownServer } from '../../web/tests/support';

// Edit: Cut, Copy, Paste, Delete, Select all and Undo go to the editor that is in use; the menu bar, the menu of a block and the keys do the same thing.
const SONG = 'composition "beats" { ample 1  tempo 100  master-seed 3 }\nmidi-clip chords at 1 for 4 {\n  notes 1:0:1:45:96\n}\n'
  + 'bass low at 1 for 4 {\n  from chords.notes -> notes\n}\n';
freshServerPerTest({ song: SONG });
const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');

test.beforeEach(async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await openApp(page, { reset: false });
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
});

// the song as the Studio has it, replaced as a whole
const setSong = async (file: string, text: string) => api('/api/doc', { method: 'PUT', body: { path: file, text, baseVersion: (await api(`/api/doc?path=${file}`)).version } });
const songText = async () => String((await api('/api/doc?path=song.amplet')).text);
const edit = async (page: Page, row: RegExp) => {
  await page.locator('#menubar [data-menu="edit"]').click();
  await page.locator('#menu').getByRole('menuitem', { name: row }).click();
};

test('several blocks are copied and pasted together, linked among themselves, and one Undo takes all back', async ({ page }) => {
  await page.keyboard.press('Control+a');
  await page.keyboard.press('Control+c');
  await page.keyboard.press('Control+v');
  await expect(node(page, 'low-2')).toBeVisible();
  await expect(node(page, 'chords-2')).toBeVisible();
  await expect.poll(songText).toMatch(/bass low-2 [^{]*\{\n {2}from chords-2\.notes -> notes/);
  await expect(page.locator('.node.sel')).toHaveCount(2);
  await page.keyboard.press('Control+z');
  await expect(node(page, 'low-2')).toHaveCount(0);
  await expect(node(page, 'chords-2')).toHaveCount(0);
});

test('Cut from the Edit menu takes the blocks away in one step, and Paste brings them back under their names', async ({ page }) => {
  await node(page, 'chords').click({ position: { x: 20, y: 12 } });
  await node(page, 'low').click({ position: { x: 20, y: 12 }, modifiers: ['Control'] });
  await edit(page, /^Cut/);
  await expect(node(page, 'chords')).toHaveCount(0);
  await expect(node(page, 'low')).toHaveCount(0);
  await edit(page, /^Paste(?! special)/);
  await expect(node(page, 'low')).toBeVisible();
  await expect.poll(songText).toMatch(/from chords\.notes -> notes/);
});

test('what was copied is pasted, also after the block is gone from the song', async ({ page }) => {
  await node(page, 'chords').click({ button: 'right', position: { x: 20, y: 36 } });
  await page.locator('#menu').getByRole('menuitem', { name: /^Copy/ }).click();
  await node(page, 'chords').click({ position: { x: 20, y: 12 } });
  await page.keyboard.press('Control+Delete');
  await page.waitForTimeout(500);
  await expect(node(page, 'chords')).toHaveCount(0);
  const spot = await emptySpot(page);
  await page.mouse.click(spot.x, spot.y, { button: 'right' });
  await page.locator('#menu').getByRole('menuitem', { name: /^Paste/ }).click();
  await expect(node(page, 'chords')).toBeVisible();
  await expect.poll(songText).toMatch(/midi-clip chords at 1 for 4 \{\n {2}notes 1:0:1:45:96/);
});

test('with the piano roll open, the Edit menu works on the notes and leaves the blocks alone', async ({ page }) => {
  await node(page, 'chords').locator('.nh .t').click();
  await page.getByRole('button', { name: /AMPLE Jam/ }).click();
  const roll = page.locator('dialog.mls-panel');
  await expect(roll).toBeVisible();
  await roll.locator('canvas.mls-grid').focus();
  await edit(page, /^Select all/);
  await edit(page, /^Delete/);
  await expect.poll(songText).not.toMatch(/1:0:1:45:96/);
  expect(await songText()).toMatch(/midi-clip chords /);
  expect(await songText()).toMatch(/bass low /);
});

const openSource = async (page: Page) => {
  await page.locator('#vs-source').click();
  await expect(page.locator('#se-cm .cm-content')).toContainText('midi-clip chords');
};
// the name of the block on the second line, chosen as a person would: a double click on the word
const chooseWord = (page: Page) => page.locator('#se-cm .cm-content').getByText('chords', { exact: true }).first().dblclick();
// the editor keeps its text on the element, which Playwright's own inputValue does not see
const source = (page: Page) => page.evaluate(() => (document.querySelector('#se-ta') as HTMLTextAreaElement).value);

test('a song with errors locks its blocks, not its text: Cut and Paste in Source work to repair it', async ({ page }) => {
  await openSource(page);
  await page.locator('#se-cm .cm-content').click();
  await page.keyboard.press('Control+End');
  await page.keyboard.type('nonsense {');
  await page.keyboard.press('Control+Enter');
  await chooseWord(page);
  await edit(page, /^Cut/);
  await page.waitForTimeout(800);
  await expect.poll(() => source(page)).not.toMatch(/midi-clip chords /);
  await edit(page, /^Paste(?! special)/);
  await expect.poll(() => source(page)).toMatch(/midi-clip chords /);
});

test('looking at history, the source cannot be cut or pasted', async ({ page }) => {
  await openSource(page);
  await chooseWord(page);
  await page.evaluate(async () => { const store = '/app/store.js'; (await import(store)).S.peek = { id: 'old' }; });
  await page.locator('#menubar [data-menu="edit"]').click();
  for (const name of [/^Cut/, /^Paste(?! special)/, /^Delete/]) {
    await expect(page.locator('#menu').getByRole('menuitem', { name })).toHaveAttribute('aria-disabled', 'true');
    await expect(page.locator('#menu').getByRole('menuitem', { name })).toHaveAttribute('title', /history/);
  }
  await expect(page.locator('#menu').getByRole('menuitem', { name: /^Copy/ })).not.toHaveAttribute('aria-disabled', 'true');
});

test('a clipboard answer that comes after the selection moved changes nothing', async ({ page }) => {
  await openSource(page);
  await chooseWord(page);
  await page.evaluate(() => { navigator.clipboard.readText = () => new Promise((resolve) => setTimeout(() => resolve('LATE'), 1500)); });
  await edit(page, /^Paste(?! special)/);
  await page.keyboard.press('Control+End');
  await expect(page.locator('#toast')).toContainText('nothing was changed');
  expect(await source(page)).not.toContain('LATE');
});


test('a file that cannot be edited is not cut or pasted into in Source', async ({ page }) => {
  fs.writeFileSync(path.join(ownServer()!.folder, 'ample.lock'), '{}\n');
  await openSource(page);
  await page.evaluate(async () => { const source = '/app/source.js'; (await import(source)).openProjectTextFile('ample.lock', () => true); });
  await expect.poll(() => page.evaluate(() => (document.querySelector('#se-ta') as HTMLTextAreaElement).readOnly)).toBe(true);
  await page.locator('#se-cm .cm-content').click();
  await page.locator('#menubar [data-menu="edit"]').click();
  for (const name of [/^Cut/, /^Paste(?! special)/, /^Delete/]) {
    await expect(page.locator('#menu').getByRole('menuitem', { name })).toHaveAttribute('aria-disabled', 'true');
    await expect(page.locator('#menu').getByRole('menuitem', { name })).toHaveAttribute('title', /ample\.lock cannot be edited/);
  }
});

// the links of the pasted blocks: no line of a copy reads one of the originals
const addedReads = async (before: string, originals: string[]) => {
  const added = (await songText()).split('\n').filter((line) => !before.split('\n').includes(line));
  return added.filter((line) => originals.some((name) => new RegExp(`(^|[^\\w-])${name}\\.[a-z]`).test(line)));
};

test('copied blocks that read each other inside an expression read the copies', async ({ page }) => {
  const song = 'composition "m" { ample 3  tempo 100  master-seed 3 }\nmidi-clip riff at 1 for 4 {\n  notes 1:0:1:45:96\n}\n'
    + 'midi-clip twice at 1 for 8 {\n  notes riff.notes |> shift(0bars) |> merge(riff.notes |> shift(4bars))\n}\n';
  await setSong('song.amplet', song);
  await openApp(page, { reset: false });
  await expect(node(page, 'twice')).toBeVisible();
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await page.keyboard.press('Control+a');
  await page.keyboard.press('Control+c');
  await page.keyboard.press('Control+v');
  await expect(node(page, 'twice-2')).toBeVisible();
  expect(await addedReads(song, ['riff', 'twice'])).toEqual([]);
  await page.keyboard.press('Control+z');
  await expect.poll(songText).toBe(song);
});

test('the whole demo song, copied and pasted, has no copy that reads an original', async ({ page }) => {
  const demo = fs.readFileSync(path.join(repo, 'spec/demo/demo.amplet'), 'utf8').replace(/\r\n/g, '\n');
  await setSong('song.amplet', demo);
  await openApp(page, { reset: false });
  await expect(node(page, 'piano_notes')).toBeVisible();
  const names = [...demo.matchAll(/^[a-z][a-z-]* ([\w-]+) (?:at [^{]*)?\{/gm)].map((m) => m[1]).filter((name) => name !== 'out');
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await page.keyboard.press('Control+a');
  await page.keyboard.press('Control+c');
  await page.keyboard.press('Control+v');
  await expect(node(page, 'piano_notes-2')).toBeVisible();
  expect(await addedReads(demo, names)).toEqual([]);
  await page.keyboard.press('Control+z');
  await expect.poll(songText).toBe(demo);
});

test('blocks copied in one song are pasted into another with what they need', async ({ page }) => {
  await node(page, 'low').click({ position: { x: 20, y: 12 } });
  await page.keyboard.press('Control+c');
  await expect(page.locator('#toast')).toContainText('Copied low');
  await api('/api/doc/save-as', { method: 'POST', body: { path: 'song.amplet', name: 'other' } });
  const empty = 'composition "other" { ample 1  tempo 100  master-seed 3 }\n';
  await setSong('other.amplet', empty);
  await page.evaluate(async () => { const store = '/app/store.js'; await (await import(store)).openDoc('other.amplet'); });
  await expect(page.locator('.node')).toHaveCount(0);
  await page.keyboard.press('Control+v');
  await expect(node(page, 'low')).toBeVisible();
  await expect(node(page, 'chords')).toBeVisible();   // the clip it reads comes along
  await page.keyboard.press('Control+z');
  await expect(page.locator('.node')).toHaveCount(0);
});

// the line with the id of a copy is for a paste on the board: it never becomes part of the song
test('blocks copied on the board and pasted in Source bring no id line with them, by key and by menu', async ({ page }) => {
  await node(page, 'chords').click({ position: { x: 40, y: 12 } });
  await page.keyboard.press('Control+c');
  await expect.poll(() => page.evaluate(() => navigator.clipboard.readText())).toMatch(/^# ample-copy [0-9a-f]{32}\r?\n/);
  await openSource(page);
  await page.locator('#se-cm .cm-content').click();
  await page.keyboard.press('Control+End');
  await page.keyboard.press('Control+v');
  await expect.poll(() => source(page)).toMatch(/midi-clip chords [^]*midi-clip chords /);
  expect(await source(page)).not.toContain('ample-copy');
  await edit(page, /^Paste(?! special)/);
  await expect.poll(() => source(page)).toMatch(/(midi-clip chords [^]*){3}/);
  expect(await source(page)).not.toContain('ample-copy');
});
