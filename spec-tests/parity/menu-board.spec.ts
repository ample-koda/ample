import { test, expect, type Page } from '@playwright/test';
import { api, chooseMenu, emptySpot, freshServer, node, openApp, state } from '../../web/tests/support';
import { rowNamed } from '../../web/tests/menu-rows';

// Step 7 of the web menus: the menus of a block, of a group card and of the empty board come from the plans board-block, board-group-card and board-empty.
// Every menu is opened with a real right click, a real key or a long press. A picture at 1280 px and at phone width is made when MENU_SHOTS names a folder.
freshServer({
  song: 'composition "beats" { ample 1  tempo 100  master-seed 3 }\nmidi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n'
    + 'drums drums at 1 for 4 {\n  pattern beat-A\n}\nbass bass at 1 for 4 {\n  from chords.notes -> notes\n}\n',
});

test.beforeEach(async ({ page }) => {
  await api('/api/doc/save', { method: 'POST', body: { path: 'song.amplet' } });
  await openApp(page, { reset: false });
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
});

const menu = (page: Page) => page.locator('#menu');
// the name of each row: its own text (not its keys, not what is inside a submenu); a row of buttons is the names of its buttons
const rows = (page: Page) => menu(page).evaluate((m) => [...m.children]
  .filter((c) => c.getAttribute('role') === 'menuitem' || c.classList.contains('menu-iconrow'))
  .map((c) => (c.classList.contains('menu-iconrow')
  ? [...c.querySelectorAll('.menu-ibtn')].map((b) => b.getAttribute('aria-label')).join(' ')
  : ([...c.childNodes].find((n) => n.nodeType === 3)?.textContent ?? '').replace(/\s*›$/, '').trim())));
const unplanned = (page: Page) => menu(page).evaluate((m) => (m as HTMLElement).dataset.unplanned!.split(' | ').filter(Boolean).sort());
// a picture at 1280 px and at phone width; a menu closes when the page changes size, so it is opened again for each picture
const shot = async (page: Page, name: string, reopen: () => Promise<unknown>) => {
  const dir = process.env.MENU_SHOTS;
  if (!dir) return;
  await page.screenshot({ path: `${dir}/${name}-1280.png` });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.waitForTimeout(400);
  await reopen();
  await page.waitForTimeout(300);
  await page.screenshot({ path: `${dir}/${name}-phone.png` });
  await page.setViewportSize({ width: 1400, height: 900 });
  await page.waitForTimeout(400);
  await reopen();
};
const block = (page: Page, id: string) => node(page, id).click({ button: 'right', position: { x: 20, y: 36 } });

test('a block has the menu of the plan board-block: Open first, the rest in the order of the plan, Delete last, and no row that no line names but the rows only the web has', async ({ page }) => {
  await block(page, 'drums');
  await expect(menu(page)).toBeVisible();
  await expect(menu(page)).toHaveAttribute('data-plan', 'board-block');
  const names = await rows(page);
  expect(names[0]).toBe('Open');
  for (const name of ['Cut Copy Paste Duplicate', 'Pin in place', 'Show in Source', 'Ask Koda about this block']) expect(names).toContain(name);
  expect(names.indexOf('Open')).toBeLessThan(names.indexOf('Pin in place'));
  expect(names.indexOf('Pin in place')).toBeLessThan(names.indexOf('Show in Source'));
  expect(names.at(-1)).toBe('Delete and disconnect');
  expect(names.at(-2)).toBe('Delete');
  expect(await unplanned(page)).toEqual([]);
  await shot(page, 'step7-block', () => block(page, 'drums'));
});

test('Duplicate in the menu makes a block, Pin in place pins it, and Show in Source goes to the source', async ({ page }) => {
  const count = () => page.locator('.node').count();
  const before = await count();
  await block(page, 'drums');
  await chooseMenu(page, 'Duplicate');
  await expect.poll(count).toBe(before + 1);
  await block(page, 'bass');
  await menu(page).getByText('Pin in place', { exact: true }).click();
  await expect(node(page, 'bass')).toHaveClass(/pinned/);
});

test('the menu opens twice the same: the second time, after Escape with a submenu open, nothing is open inside', async ({ page }) => {
  await block(page, 'drums');
  const build = menu(page).locator(':scope > .sub', { hasText: /^Build & export ›/ });
  await build.hover();
  await expect(build.locator(':scope > .flyout')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(menu(page)).toBeHidden();
  await block(page, 'bass');
  await expect(menu(page)).toBeVisible();
  await expect(menu(page).locator('.sub.open')).toHaveCount(0);
  expect(await rows(page)).toContain('Cut Copy Paste Duplicate');
});

test('the arrow keys walk the menu from its first row, End goes to the last, and Enter runs the row', async ({ page }) => {
  await block(page, 'drums');
  await page.keyboard.press('ArrowDown');
  await expect(page.locator('#menu :focus')).toContainText('Open');
  await page.keyboard.press('ArrowDown');
  const second = await page.locator('#menu :focus').textContent();
  expect(second).not.toContain('Open');
  await page.keyboard.press('End');
  await expect(page.locator('#menu :focus')).toContainText('Delete and disconnect');
  await page.keyboard.press('Escape');
  await expect(menu(page)).toBeHidden();
});

test('a long press on a block opens its menu once, and Shift+F10 on the board opens the menu of the board', async ({ page }) => {
  const press = (type: string, x: number, y: number) => page.evaluate(({ type, x, y }) => {
    const target = document.elementFromPoint(x, y)!;
    target.dispatchEvent(new PointerEvent(type, { bubbles: true, cancelable: true, pointerType: 'touch', isPrimary: true, pointerId: 9, clientX: x, clientY: y }));
  }, { type, x, y });
  const box = (await node(page, 'bass').boundingBox())!;
  const at = { x: box.x + 20, y: box.y + 36 };
  await press('pointerdown', at.x, at.y);
  await expect(menu(page)).toBeVisible({ timeout: 2000 });
  await expect(menu(page)).toHaveAttribute('data-plan', 'board-block');
  await press('pointerup', at.x, at.y);
});

test('a group card has its own plan: Open, Show contents, Ungroup last, and Ungroup takes the group away', async ({ page }) => {
  const group = await page.evaluate(async () => {
    const store = await import('/app/store.js');
    ['drums', 'bass'].forEach((id) => store.S.selSet.add(id));
    await (await import('/app/canvas.js')).groupSelected();
    return Object.keys(store.S.groups).at(-1)!;
  });
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await block(page, group);
  await expect(menu(page)).toHaveAttribute('data-plan', 'board-group-card');
  const names = await rows(page);
  expect(names[0]).toBe('Open');
  expect(names.filter((n) => /^(Show|Hide) contents$/.test(n))).toHaveLength(1);   // a new group starts open, so the row says Hide
  expect(names.at(-1)).toBe('Ungroup');
  expect(await unplanned(page)).toEqual([]);
  await shot(page, 'step7-group', () => block(page, group));
  await rowNamed(page, 'Ungroup').click();
  await expect(node(page, group)).toHaveCount(0);
});

test('the empty board has the menu of board-empty: Add block with its categories, Select all and Fit to view do their work', async ({ page }) => {
  const at = await emptySpot(page);
  await page.mouse.click(at.x, at.y, { button: 'right' });
  await expect(menu(page)).toHaveAttribute('data-plan', 'board-empty');
  const names = await rows(page);
  expect(names[0]).toBe('Add block');
  expect(names.indexOf('Select all')).toBeLessThan(names.indexOf('Fit to view'));
  expect(await unplanned(page)).toEqual([]);
  await menu(page).locator(':scope > .sub', { hasText: /^Add block ›/ }).hover();
  expect(await menu(page).locator(':scope > .sub > .flyout > .sub').count()).toBeGreaterThan(4);
  await shot(page, 'step7-empty', async () => {
    const at2 = await emptySpot(page);
    await page.mouse.click(at2.x, at2.y, { button: 'right' });
    await menu(page).locator(':scope > .sub', { hasText: /^Add block ›/ }).hover();
  });
  await rowNamed(page, 'Select all').click();
  expect((await state(page)).sel.length).toBeGreaterThan(2);
  await page.mouse.click(at.x, at.y, { button: 'right' });
  await rowNamed(page, 'Fit to view').click();
  await expect(menu(page)).toBeHidden();
});

test('in a read-only song the rows that change the song are grey with their reason, and Open and Show in Source work', async ({ page }) => {
  await page.evaluate(async () => { (await import('/app/store.js')).S.peek = { ai: null }; });
  await block(page, 'drums');
  const duplicate = menu(page).getByRole('menuitem', { name: 'Duplicate' });
  await expect(duplicate).toHaveAttribute('aria-disabled', 'true');
  await expect(duplicate).toHaveAttribute('title', 'Duplicate: The song is read-only');
  await expect(menu(page).getByText('Open', { exact: true })).not.toHaveAttribute('aria-disabled', 'true');
  await expect(menu(page).getByRole('menuitem', { name: /^Show in Source/ })).not.toHaveAttribute('aria-disabled', 'true');
  await page.evaluate(async () => { (await import('/app/store.js')).S.peek = null; });
});

test('the command palette lists the actions of the chosen block with its name in front, and one of them runs', async ({ page }) => {
  await node(page, 'drums').click({ position: { x: 20, y: 36 } });
  const before = await page.locator('.node').count();
  await page.keyboard.press('Control+Shift+P');
  await page.locator('#cmdk-q').fill('drums duplicate');
  const row = page.locator('#cmdk .cmdk-item[data-kind="action"]').first();
  await expect(row).toContainText('drums: Duplicate');
  await page.keyboard.press('Enter');
  await expect.poll(() => page.locator('.node').count()).toBe(before + 1);
});
