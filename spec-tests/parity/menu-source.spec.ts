import { test, expect, type Page } from '@playwright/test';
import { freshServer, openApp, srcText } from '../../web/tests/support';
import { expectFresh, openTwice, rowsOf, walk } from '../../web/tests/menu-rows';

// Step 11 of plan/web-menus: the menu of the code editor is the one of the plan source-editor (a row of buttons Cut, Copy and Paste, then Select all), opened by a real right click and
// by Shift+F10, with a reason on a grey row; the messages list has its own menu (plan messages). The AI list is the one row only the web has.
freshServer();
const menu = (page: Page) => page.locator('#menu');
const content = (page: Page) => page.locator('#se-cm .cm-content');

test.beforeEach(async ({ page }) => {
  await openApp(page);
  await page.click('#vs-source');
  await expect(content(page)).toBeVisible();
  await expect.poll(() => srcText(page)).toMatch(/composition/);
  await page.evaluate(() => { (window as any).__ctx = []; addEventListener('contextmenu', (e) => (window as any).__ctx.push(e), true); });
});

test('a real right click opens the menu of the plan, and the browser menu is blocked', async ({ page }) => {
  await content(page).click({ button: 'right', position: { x: 60, y: 20 } });
  await expect(menu(page)).toBeVisible();
  expect(await page.evaluate(() => (window as any).__ctx.every((e: Event) => e.defaultPrevented))).toBe(true);
  const rows = await rowsOf(page);
  expect(rows.find((r) => r.endsWith('Cut Copy Paste'))).toBeTruthy();
  expect(rows).toContain('Select all');
  const ai = rows.findIndex((r) => r.startsWith('AI >'));
  expect(ai).toBeGreaterThan(rows.indexOf('Select all'));   // the one row only the web has stands after the rows of the plan, before the last line
  expect(rows.some((r) => /^(Delete|Remove)/.test(r))).toBe(false);
});

test('without a selection Cut, Copy and Ask Koda are grey and say why; a selection makes them work', async ({ page }) => {
  await content(page).click({ button: 'right', position: { x: 60, y: 20 } });
  const cut = menu(page).getByRole('menuitem', { name: 'Cut', exact: true });
  await expect(cut).toHaveAttribute('aria-disabled', 'true');
  await expect(cut).toHaveAttribute('title', /Select some text first/);
  const koda = menu(page).getByRole('menuitem', { name: 'Ask Koda about this' });
  await expect(koda).toHaveAttribute('aria-disabled', 'true');
  await expect(koda).toHaveAttribute('title', /Select some code first/);
  await page.keyboard.press('Escape');
  await page.locator('#se-ta').evaluate((e: HTMLTextAreaElement) => { e.focus(); e.setSelectionRange(0, 11); });
  await page.evaluate(() => document.querySelector('#se-ta')!.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 300, clientY: 300 })));
  await expect(menu(page).getByRole('menuitem', { name: 'Cut', exact: true })).not.toHaveAttribute('aria-disabled', 'true');
  await expect(menu(page).getByRole('menuitem', { name: 'Ask Koda about this' })).not.toHaveAttribute('aria-disabled', 'true');
});

test('Select all of the menu selects the whole text', async ({ page }) => {
  await content(page).click({ button: 'right', position: { x: 60, y: 20 } });
  await menu(page).getByText('Select all', { exact: true }).click();
  const [from, to, length] = await page.locator('#se-ta').evaluate((e: HTMLTextAreaElement) => [e.selectionStart, e.selectionEnd, e.value.length]);
  expect([from, to]).toEqual([0, length]);
});

test('the menu opens twice the same, also after it was closed with the AI list open, and the arrow keys walk it', async ({ page }) => {
  await openTwice(page, () => content(page).click({ button: 'right', position: { x: 60, y: 20 } }));
  const seen = await walk(page, 4);
  expect(seen.every((s) => s.length > 0)).toBe(true);
  await page.keyboard.press('Escape');
  await expect(menu(page)).toBeHidden();
});

test('Shift+F10 in the editor opens the same menu with the focus on its first row', async ({ page }) => {
  await content(page).click();
  await page.keyboard.press('Shift+F10');
  await expectFresh(page);
  // the focus is on the first row that can be chosen (Cut is grey without a selection)
  await expect(menu(page).locator('[role=menuitem]:focus')).toHaveCount(1);
  await expect(menu(page).locator('[role=menuitem]:focus')).not.toHaveAttribute('aria-disabled', 'true');
  await page.keyboard.press('Escape');
  await expect(menu(page)).toBeHidden();
});

test('a message of the problems list has a menu: where it is, its text, and the fix that writes into the source', async ({ page }) => {
  const song = [
    'composition "demo" { ample 1  tempo 92  master-seed 424242 }',
    'lyrics words {', '  lang nl', '}',
    'ai-voice lead at 9 for 8 as "chorus voice" lock {',
    '  voice anna', '  lm_seed 3297468772', '  guidance 1', '  from words.words -> lyrics', '}', '',
  ].join('\n');
  await content(page).fill(song);
  const diagnostic = page.locator('#se-prob [data-code="L009"]');
  await expect(diagnostic).toBeVisible();
  await diagnostic.click({ button: 'right' });
  await expect(menu(page)).toBeVisible();
  const rows = await rowsOf(page);
  expect(rows).toEqual(['Show in Source', 'Disable L009 for this block', '-', 'Copy', 'Copy all']);
  await menu(page).getByText('Show in Source', { exact: true }).click();
  await expect(menu(page)).toBeHidden();
  await diagnostic.click({ button: 'right' });
  await openTwice(page, () => diagnostic.click({ button: 'right' }));
  await menu(page).getByText('Disable L009 for this block', { exact: true }).click();
  await expect(content(page)).toContainText(/# ample-ignore L009.*ai-voice lead/s);
});
