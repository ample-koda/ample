import { test, expect, type Page } from '@playwright/test';
import { api, freshServerPerTest, node, openApp } from '../../web/tests/support';

// Cut, Copy, Paste and Duplicate of blocks wait for the server: their answer goes into the document they were asked in, at the version they were asked at,
// or nowhere. A copy that did not reach the clipboard of the computer stays the one that Paste takes, also after a reload.
const MODULE = `ample 3\nmodule generated-midi version 1.0
output audio mix.mix

midi-clip clip at 1 for 1 {
  notes 1:0:1:60:80
}
gm instrument at 1 for 1 {
  from clip.notes -> notes
  program 0
}
mixer mix {
  from instrument.audio -> audio1
  gains 0 0 0 0
}
`;
const SONG = 'composition "beats" { ample 3  tempo 100  master-seed 3 }\nmidi-clip chords at 1 for 4 {\n  notes 1:0:1:45:96\n}\n'
  + 'bass low at 1 for 4 {\n  from chords.notes -> notes\n}\nuse generated-midi@1.0 as imported {\n}\n';
freshServerPerTest({ song: SONG, files: { 'modules/generated-midi.module': MODULE } });

test.beforeEach(async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await openApp(page, { reset: false });
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
});

const text = async (file: string) => String((await api(`/api/doc?path=${file}`)).text);
const moduleText = async () => String((await api('/api/module/doc?path=modules/generated-midi.module')).text);
const undoSteps = (page: Page) => page.evaluate(() => (window as any).AMPLE_STATE.undo.length);
const open = (page: Page, file: string) => page.evaluate(async (f) => { const store = '/app/store.js'; await (await import(store)).openDoc(f); }, file);
// the answers of the block clipboard wait until the test lets them go
async function hold(page: Page) {
  let open = () => {};
  const gate = new Promise<void>((resolve) => { open = resolve; });
  await page.route('**/api/text/blocks', async (route) => { await gate; await route.continue(); });
  // lets the answers go and waits until the page said what it did with the last one (said: its words either way)
  return async (said: RegExp = /./) => {
    const answered = page.waitForResponse('**/api/text/blocks');
    open();
    await answered;
    await expect(page.locator('#toast')).toContainText(said);
  };
}
// a second song with the very same text
async function twin(page: Page) {
  await api('/api/doc/save-as', { method: 'POST', body: { path: 'song.amplet', name: 'other' } });
  expect(await text('other.amplet')).toBe(await text('song.amplet'));
}

test('a Cut answered after another song with the same text was opened changes neither song', async ({ page }) => {
  await twin(page);
  const release = await hold(page);
  await node(page, 'chords').click({ position: { x: 20, y: 12 } });
  await page.keyboard.press('Control+x');
  await open(page, 'other.amplet');
  await expect(node(page, 'chords')).toBeVisible();
  await release();
  expect(await text('other.amplet')).toBe(SONG);
  expect(await text('song.amplet')).toBe(SONG);
  expect(await undoSteps(page)).toBe(0);
  await expect(node(page, 'chords')).toBeVisible();
  await expect(page.locator('#toast')).toContainText('no longer open');
});

test('a Duplicate answered after another song with the same text was opened changes neither song', async ({ page }) => {
  await twin(page);
  await node(page, 'chords').click({ position: { x: 20, y: 12 } });
  await node(page, 'low').click({ position: { x: 20, y: 12 }, modifiers: ['Control'] });
  const release = await hold(page);
  await node(page, 'low').click({ button: 'right', position: { x: 20, y: 36 } });
  await page.locator('#menu').getByRole('menuitem', { name: /^Duplicate 2 blocks/ }).click();
  await open(page, 'other.amplet');
  await expect(node(page, 'chords')).toBeVisible();
  await release();
  expect(await text('other.amplet')).toBe(SONG);
  expect(await text('song.amplet')).toBe(SONG);
  await expect(node(page, 'chords-2')).toHaveCount(0);
  await expect(page.locator('#toast')).toContainText('no longer open');
});

test('a Paste that waits for a Copy goes into the song it was asked in, not into the song open when its turn comes', async ({ page }) => {
  await twin(page);
  const release = await hold(page);
  await node(page, 'chords').click({ position: { x: 20, y: 12 } });
  await page.keyboard.press('Control+c');
  await page.keyboard.press('Control+v');
  await open(page, 'other.amplet');
  await expect(node(page, 'chords')).toBeVisible();
  await release(/Pasted|no longer open/);
  expect(await text('other.amplet')).toBe(SONG);
  expect(await undoSteps(page)).toBe(0);
  await expect(node(page, 'chords-2')).toHaveCount(0);
  await expect(page.locator('#toast')).toContainText('no longer open');
});

test('a Paste asked in the song does not land in a module entered while it waited, nor does a Cut', async ({ page }) => {
  const module = await moduleText();
  const release = await hold(page);
  await node(page, 'chords').click({ position: { x: 20, y: 12 } });
  await page.keyboard.press('Control+c');
  await page.keyboard.press('Control+v');
  await node(page, 'imported').dblclick();
  await expect(node(page, 'clip')).toBeVisible();
  await release(/Pasted|no longer open/);
  expect(await moduleText()).toBe(module);
  expect(await text('song.amplet')).toBe(SONG);
  await expect(node(page, 'chords')).toHaveCount(0);
  await expect(page.locator('#toast')).toContainText('no longer open');

  // and back: a Cut asked in the module, answered after the song is shown again
  await page.unrouteAll({ behavior: 'wait' });
  const again = await hold(page);
  await node(page, 'clip').click({ position: { x: 20, y: 12 } });
  await page.keyboard.press('Control+x');
  await page.evaluate(async () => { const store = '/app/store.js'; await (await import(store)).setModuleLevel(0); });
  await expect(node(page, 'chords')).toBeVisible();
  await again();
  expect(await moduleText()).toBe(module);
  expect(await text('song.amplet')).toBe(SONG);
  await expect(page.locator('#toast')).toContainText('no longer open');
});

// the browser refuses to write the clipboard, which still holds something older; reading it works
const deniedClipboard = (page: Page) => page.addInitScript(() => {
  const no = () => Promise.reject(new DOMException('denied', 'NotAllowedError'));
  Object.defineProperty(navigator.clipboard, 'write', { value: no, configurable: true });
  Object.defineProperty(navigator.clipboard, 'writeText', { value: no, configurable: true });
  Object.defineProperty(navigator.clipboard, 'readText', { value: () => Promise.resolve('older text'), configurable: true });
});
const pasteFromMenu = async (page: Page) => {
  await page.locator('#menubar [data-menu="edit"]').click();
  await page.locator('#menu').getByRole('menuitem', { name: /^Paste(?! special)/ }).click();
};

test('a Cut whose clipboard cannot be written says so, and Paste brings the blocks back, not the older clipboard', async ({ page }) => {
  await deniedClipboard(page);
  await page.reload();   // the same address with another hash would not load the page again
  await page.waitForSelector('body[data-ready="1"]');
  await node(page, 'chords').click({ position: { x: 20, y: 12 } });
  await page.keyboard.press('Control+x');
  await expect(node(page, 'chords')).toHaveCount(0);
  const said = await page.locator('#toast').textContent();
  await pasteFromMenu(page);
  await expect(node(page, 'chords')).toBeVisible();
  expect(await text('song.amplet')).not.toContain('older text');
  expect(await text('song.amplet')).toMatch(/midi-clip chords at 1 for 4 \{\n {2}notes 1:0:1:45:96/);
  expect(said).toContain('could not be written');
});

test('after a reload, a Cut whose clipboard could not be written is still what Paste brings back', async ({ page }) => {
  await deniedClipboard(page);
  await page.reload();   // the same address with another hash would not load the page again
  await page.waitForSelector('body[data-ready="1"]');
  await node(page, 'chords').click({ position: { x: 20, y: 12 } });
  await page.keyboard.press('Control+x');
  await expect(node(page, 'chords')).toHaveCount(0);
  await expect.poll(async () => text('song.amplet')).not.toMatch(/midi-clip chords/);
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await expect(node(page, 'low')).toBeVisible();
  await expect(node(page, 'chords')).toHaveCount(0);
  await pasteFromMenu(page);
  await expect(node(page, 'chords')).toBeVisible();
  expect(await text('song.amplet')).not.toContain('older text');
});

test('a Copy whose clipboard could not be written gives way to text copied afterwards', async ({ page }) => {
  await deniedClipboard(page);
  await page.reload();   // the same address with another hash would not load the page again
  await page.waitForSelector('body[data-ready="1"]');
  await node(page, 'chords').click({ position: { x: 20, y: 12 } });
  await page.keyboard.press('Control+c');
  await expect(page.locator('#toast')).toContainText('could not be written');
  // something else is copied: the page's copy no longer goes first
  await page.evaluate(() => document.dispatchEvent(new ClipboardEvent('copy', { bubbles: true })));
  await pasteFromMenu(page);
  await expect(page.locator('#toast')).toContainText(/Paste did not work|older text|cannot/);
  await expect(node(page, 'chords-2')).toHaveCount(0);
});
