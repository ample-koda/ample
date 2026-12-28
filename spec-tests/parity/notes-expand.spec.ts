import { expect, Page, test } from '@playwright/test';
import { freshServer, openApp, srcText } from '../../web/tests/support';

// Notes one to a line in the web source editor (plan: notes-expand): the hint chips, the controls in the gutter (fold, expand, collapse), the
// quick actions (Alt+Enter, Ctrl+., the right mouse button) and the question before a big expansion. The text changes come from the language server.
const many = Array.from({ length: 40 }, (_, k) => `${Math.floor(k / 8) + 1}:${(k % 8) / 2}:0.5:${48 + (k % 12)}:90`).join(' ');
const song = [
  'composition "notes" { ample 2  tempo 100  master-seed 3 }',
  '',
  'midi-clip lead {',
  '  notes 1:0:1:45:100 1:2:1:45:90',
  '  bars 2',
  '}',
  '',
  'midi-clip long {',
  `  notes ${many}`,
  '}',
  '',
].join('\n');
freshServer({ song });

const shots = process.env.NOTES_EXPAND_SHOTS;
const shot = async (page: Page, name: string) => {
  if (shots) await page.screenshot({ path: `${shots}/notes-expand-web-${name}.png` });
};
const cm = (page: Page) => page.locator('#se-cm');
const control = (page: Page, kind: string, n = 0) => cm(page).locator(`.cm-ample-actions [data-kind="${kind}"]`).nth(n);

const showNoteView = (page: Page) => page.addInitScript(() => {
  localStorage.setItem('ample.noteView', JSON.stringify({ hints: true, foldWide: true, askAbove: 32 }));
});

test.beforeEach(async ({ page }) => {
  await showNoteView(page);
  await openApp(page, { reset: false });
  await page.click('#vs-source');
  await expect.poll(() => srcText(page)).toMatch(/composition/);
});

test('hints follow the notes, a wide line is folded to its summary, and the text does not change', async ({ page }) => {
  await expect(cm(page).locator('.cm-ample-hint').first()).toHaveAttribute('data-hint', 'A2 · 1 beat · v100');
  await expect(cm(page).locator('.cm-ample-hint')).toHaveCount(2);
  await expect(cm(page).locator('.cm-ample-fold')).toHaveText('40 notes · C3–B3 · bars 1–5');
  await shot(page, 'hints-summary');
  await cm(page).locator('.cm-ample-fold').click();
  await expect(cm(page).locator('.cm-ample-fold')).toHaveCount(0);
  await expect(cm(page).locator('.cm-ample-hint')).toHaveCount(42);
  expect(await srcText(page)).toBe(song);
});

test('+ in the gutter expands the notes one to a line, - collapses them to the same text', async ({ page }) => {
  await expect(control(page, 'expand')).toHaveText('+');
  await control(page, 'expand').click();
  await expect.poll(() => srcText(page)).toContain('  notes {\n    note A2  at 1:0  len 1  vel 100\n    note A2  at 1:2  len 1  vel 90\n  }\n  bars 2');
  await shot(page, 'expanded');
  await control(page, 'collapse').click();
  await expect.poll(() => srcText(page)).toBe(song);
});

test('Alt+Enter lists the quick actions under the line; the view commands switch the hints', async ({ page }) => {
  const line = cm(page).locator('.cm-line').nth(3);
  await line.click({ position: { x: 30, y: 5 } });
  await page.keyboard.press('Alt+Enter');
  const menu = page.locator('.qa-menu');
  await expect(menu.locator('button')).toHaveText(['Expand notes', 'Fold line', 'Hide note hints']);
  const box = (await menu.boundingBox())!, row = (await line.boundingBox())!;
  expect(box.y).toBeGreaterThanOrEqual(row.y + row.height - 1);   // the list never lies over the line
  await shot(page, 'quick-actions');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  await expect(cm(page).locator('.cm-ample-hint')).toHaveCount(0);
  await page.keyboard.press('Control+.');
  await expect(menu.locator('button').last()).toHaveText('Show note hints');
  await page.keyboard.press('Escape');
  await expect(menu).toHaveCount(0);
});

test('the right mouse button shows the buttons of the clipboard, then the quick actions', async ({ page }) => {
  await cm(page).locator('.cm-line').nth(3).click({ button: 'right', position: { x: 30, y: 5 } });
  const menu = page.locator('#menu');
  for (const name of ['Cut', 'Copy', 'Paste', 'Expand notes', 'Hide note hints']) await expect(menu.getByRole('menuitem', { name, exact: true })).toBeVisible();
  const box = (await menu.boundingBox())!, row = (await cm(page).locator('.cm-line').nth(3).boundingBox())!;
  expect(box.y).toBeGreaterThanOrEqual(row.y + row.height - 1);   // the menu never lies over the line
  await shot(page, 'right-click');
  await page.keyboard.press('Escape');
});

test('expanding more than 32 notes asks first: Cancel keeps the line, Expand writes 40 lines', async ({ page }) => {
  await cm(page).locator('.cm-ample-fold').click();
  await control(page, 'expand', 1).click();
  const ask = page.locator('.qa-ask [role=dialog]');
  await expect(ask).toContainText('Expand 40 notes into 40 lines?');
  const over = (a: { y: number; height: number }, b: { y: number; height: number }) => a.y < b.y + b.height - 1 && b.y < a.y + a.height - 1;
  expect(over((await ask.boundingBox())!, (await cm(page).locator('.cm-line').nth(8).boundingBox())!)).toBe(false);   // never over the line it is about
  await shot(page, 'ask');
  await ask.getByRole('button', { name: 'Cancel' }).click();
  await expect(ask).toHaveCount(0);
  expect(await srcText(page)).toBe(song);
  await control(page, 'expand', 1).click();
  await ask.getByRole('button', { name: 'Expand' }).click();
  await expect.poll(async () => (await srcText(page)).split('\n').filter((l) => /^\s+note /.test(l)).length).toBe(40);
});
