import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';
import { expectFresh, openTwice, rowsOf, walk } from '../../web/tests/menu-rows';

// Step 12 of plan/web-menus: the menus of a project file, a project folder (also the empty place of a folder and the + button) and several selected items are the plans project-file and
// project-folder, and the menu of a tab is the plan file-tab. Real right clicks; the rows that only the web has stand before the end.
freshServer({ files: { 'samples/storm.wav': 'RIFFfake', 'samples/rain.wav': 'RIFFfake', 'notes/idea.txt': 'one idea\n' } });
const menu = (page: Page) => page.locator('#menu');
const tile = (page: Page, text: string) => page.locator('.project-tile, tr[data-path]').filter({ hasText: text }).first();

test.beforeEach(async ({ page }) => {
  await openApp(page, { reset: false });
  await page.getByRole('button', { name: 'Project', exact: true }).click();
  await page.locator('.project-panel-tree [role=treeitem]', { hasText: 'samples' }).first().click();
  await expect(tile(page, 'storm.wav')).toBeVisible();
  await page.evaluate(() => { (window as any).__ctx = []; addEventListener('contextmenu', (e) => (window as any).__ctx.push(e), true); });
});

test('a sound file: the rows of the plan, its web rows before the end, and Delete last', async ({ page }) => {
  await tile(page, 'storm.wav').click({ button: 'right', position: { x: 4, y: 4 } });
  await expect(menu(page)).toBeVisible();
  expect(await page.evaluate(() => (window as any).__ctx.every((e: Event) => e.defaultPrevented))).toBe(true);
  const rows = (await rowsOf(page)).filter((r) => r !== '(find)');
  expect(rows).toContain('Open preview');   // a sound opens in its preview window
  expect(rows).toContain('Duplicate');
  expect(rows).toContain('Rename…');
  expect(rows).toContain('Move to folder…');
  expect(rows).toContain('Copy > Name, Path in the project, Full path');
  expect(rows).toContain('Show where used');
  expect(rows.at(-1)).toBe('Delete');
  expect(rows.some((r) => r.includes('...'))).toBe(false);
});

test('a folder: Add, Upload and Record are rows of the plan; a step of Add makes what it says', async ({ page }) => {
  await page.locator('.project-panel-tree [role=treeitem]', { hasText: 'notes' }).first().click();
  const box = (await page.locator('#project-panel-content').boundingBox())!;
  await page.mouse.click(box.x + box.width - 30, box.y + box.height - 12, { button: 'right' });   // an empty place of the folder
  await expect(menu(page)).toBeVisible();
  const rows = (await rowsOf(page)).filter((r) => r !== '(find)');
  expect(rows[0].startsWith('Add >')).toBe(true);
  expect(rows).toContain('Upload files…');
  expect(rows).toContain('Record audio here…');
  await menu(page).locator(':scope > .sub').first().hover();
  await menu(page).locator('.flyout div', { hasText: /^Folder$/ }).first().click();
  await expect(page.locator('dialog.new-file .new-name')).toBeVisible();
});

test('the menu of a file opens twice the same, also after it was closed with Copy open, and the arrow keys walk it', async ({ page }) => {
  await openTwice(page, () => tile(page, 'storm.wav').click({ button: 'right', position: { x: 4, y: 4 } }));
  const seen = await walk(page, 4);
  expect(seen.every((s) => s.length > 0)).toBe(true);
  await page.keyboard.press('Escape');
  await expect(menu(page)).toBeHidden();
});

test('Shift+F10 on a tile opens its menu, and a row of the menu works: Duplicate makes a copy', async ({ page }) => {
  await tile(page, 'storm.wav').focus();
  await page.keyboard.press('Shift+F10');
  await expectFresh(page);
  await expect(menu(page).locator('[role=menuitem]').first()).toBeFocused();
  await menu(page).getByText('Duplicate', { exact: true }).click();
  await page.locator('#dlg-btns button', { hasText: /^Duplicate$/ }).click();
  await expect.poll(async () => JSON.stringify(await api('/api/project/tree?path=samples&depth=0'))).toContain('samples/storm copy.wav');
});

test('several selected items: the count is in the names, and Delete stands last', async ({ page }) => {
  await tile(page, 'storm.wav').click({ position: { x: 4, y: 4 } });
  await tile(page, 'rain.wav').click({ position: { x: 4, y: 4 }, modifiers: ['Control'] });
  await tile(page, 'rain.wav').click({ button: 'right', position: { x: 4, y: 4 } });
  const rows = await rowsOf(page);
  expect(rows.some((r) => /^Move 2 items to folder…$/.test(r))).toBe(true);
  expect(rows.at(-1)).toBe('Delete 2 items');
});

test('the menu of a tab: the closing rows, Revert with its dots, the Project panel; Close others works', async ({ page }) => {
  await page.evaluate(() => document.dispatchEvent(new CustomEvent('ample:open-file', { detail: 'notes/idea.txt' })));
  const tab = page.locator('#tabbar .tab[data-path="notes/idea.txt"]');
  await expect(tab).toBeVisible();
  await tab.click({ button: 'right' });
  await expect(menu(page)).toBeVisible();
  const rows = await rowsOf(page);
  expect(rows).toEqual(expect.arrayContaining(['Close', 'Close others', 'Close all', 'Save', 'Revert…', 'Copy full path', 'Show in the Project panel']));
  expect(rows.indexOf('Close')).toBeLessThan(rows.indexOf('Save'));
  await openTwice(page, () => tab.click({ button: 'right' }));
  await menu(page).getByText('Close others', { exact: true }).click();
  await expect(page.locator('#tabbar .tab')).toHaveCount(1);
  await expect(tab).toBeVisible();
});
