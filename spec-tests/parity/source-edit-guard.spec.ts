import { test, expect, type Page } from '@playwright/test';
import { api, freshServerPerTest, openApp, setSrc } from '../../web/tests/support';

// Cut, Copy, Paste, Delete and Select all in the Source view: a slow clipboard writes only onto the text it started from, and Find and Replace of the
// editor are fields of their own, whose acts never reach the song.
const SONG = 'composition "beats" { ample 1  tempo 100  master-seed 3 }\nmidi-clip chords at 1 for 4 {\n  notes 1:0:1:45:96\n}\n'
  + 'bass low at 1 for 4 {\n  from chords.notes -> notes\n}\n';
freshServerPerTest({ song: SONG });

test.beforeEach(async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await openApp(page, { reset: false });
  await page.locator('#vs-source').click();
  await expect(page.locator('#se-cm .cm-content')).toContainText('midi-clip chords');
});

const source = (page: Page) => page.evaluate(() => (document.querySelector('#se-ta') as HTMLTextAreaElement).value);
const songText = async () => String((await api('/api/doc?path=song.amplet')).text);
const edit = async (page: Page, row: RegExp) => {
  await page.locator('#menubar [data-menu="edit"]').click();
  await page.locator('#menu').getByRole('menuitem', { name: row }).click();
};
// the clipboard of the browser answers after a while; the page notes when it did
const slowClipboard = (page: Page) => page.evaluate(() => {
  const late = <T>(value: T) => new Promise<T>((resolve) => setTimeout(() => { (window as any).clipboardAnswered = true; resolve(value); }, 1500));
  navigator.clipboard.writeText = () => late(undefined);
  navigator.clipboard.readText = () => late('LATE');
});

test('a slow Cut in Source takes nothing away when the text changed under the same selection', async ({ page }) => {
  await page.locator('#se-cm .cm-content').getByText('chords', { exact: true }).first().dblclick();
  const [start, end] = await page.evaluate(() => { const ta = document.querySelector('#se-ta') as HTMLTextAreaElement; return [ta.selectionStart, ta.selectionEnd]; });
  await slowClipboard(page);
  await edit(page, /^Cut/);
  // another text of the same length: the selection keeps its offsets, but holds other words now
  const changed = (await source(page)).replace('midi-clip chords', 'midi-clip voices');
  await setSrc(page, changed);
  await page.evaluate(([s, e]) => (document.querySelector('#se-ta') as HTMLTextAreaElement).setSelectionRange(s, e), [start, end]);
  await expect.poll(() => page.evaluate(() => (window as any).clipboardAnswered === true)).toBe(true);
  await page.evaluate(() => new Promise(requestAnimationFrame));
  expect(await source(page)).toBe(changed);
  await expect(page.locator('#toast')).toContainText('nothing was changed');
});

test('a slow Cut in a text field takes nothing away when its text changed under the same selection', async ({ page }) => {
  await page.locator('#se-cm .cm-content').click();
  await page.keyboard.press('Control+f');
  const find = page.locator('#se-cm .cm-search input[name=search]');
  await expect(find).toBeVisible();
  await find.fill('chords');
  await find.selectText();
  await slowClipboard(page);
  await edit(page, /^Cut/);
  await find.evaluate((input: HTMLInputElement) => { input.value = 'voices'; input.setSelectionRange(0, 6); });
  await expect(page.locator('#toast')).toContainText('nothing was changed');
  await expect(find).toHaveValue('voices');
});

test('Cut, Copy, Paste, Delete and Select all in Find and Replace of the source change the fields, never the song', async ({ page }) => {
  await page.locator('#se-cm .cm-content').click();
  // a selection in the song that a wrong owner would cut
  await page.locator('#se-cm .cm-content').getByText('chords', { exact: true }).first().dblclick();
  await page.keyboard.press('Control+f');
  const find = page.locator('#se-cm .cm-search input[name=search]'), replace = page.locator('#se-cm .cm-search input[name=replace]');
  await expect(find).toBeVisible();
  await find.fill('chords');
  await find.selectText();
  await edit(page, /^Copy/);
  await expect.poll(() => page.evaluate(() => navigator.clipboard.readText())).toBe('chords');
  await edit(page, /^Cut/);
  await expect(find).toHaveValue('');
  await replace.click();
  await edit(page, /^Paste(?! special)/);
  await expect(replace).toHaveValue('chords');
  await edit(page, /^Select all/);
  await edit(page, /^Delete/);
  await expect(replace).toHaveValue('');
  // the paste of the browser itself in a field of the editor stays in that field, also with the line of a copy of blocks
  await page.evaluate(() => navigator.clipboard.writeText('# ample-copy 0123456789abcdef0123456789abcdef\nmidi-clip x at 1 for 1 {\n}\n'));
  await find.click();
  await page.keyboard.press('Control+v');
  await expect(find).toHaveValue(/ample-copy/);
  expect(await source(page)).toBe(SONG);
  expect(await songText()).toBe(SONG);
});
