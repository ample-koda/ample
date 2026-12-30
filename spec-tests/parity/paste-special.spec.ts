import { expect, test, type Page } from '@playwright/test';
import { freshServerPerTest, node, openApp } from '../../web/tests/support';

// The window Paste special (Serendipity's PasteSpecialWindow): Edit menu, Ctrl+Shift+V, and Ctrl+V of a text that brings code.
const CODED = 'helper up(Notes n) -> Notes { n |> transpose(12st) }\n\nmidi-clip high at 1 for 4 {\n  notes 1:0:1:45:96 |> up()\n}\n';
const SONG = `composition "p" { ample 3  tempo 100  master-seed 3 }

midi-clip chords at 1 for 4 {
  notes 1:0:1:45:96
}

midi-clip twice at 1 for 8 {
  notes chords.notes |> shift(0bars) |> merge(chords.notes |> shift(4bars))
}
`;

freshServerPerTest({ song: SONG });
test.beforeEach(async ({ context, page }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await openApp(page, { reset: false });
});

const window_ = (page: Page) => page.getByRole('dialog', { name: 'Paste special' });
const song = (page: Page) => page.evaluate(async () => (await import('/app/store.js' as string)).S.doc.text as string);
const toClipboard = (page: Page, text: string) => page.evaluate((value) => navigator.clipboard.writeText(value), text);

test('Ctrl+V of a text that brings code shows it first; Enter writes it, one Undo takes it back', async ({ page }) => {
  await toClipboard(page, CODED);
  const before = await song(page);
  await page.keyboard.press('Control+v');
  await expect(window_(page)).toBeVisible();
  await expect(window_(page).locator('.ps-code')).toContainText('helper up(Notes n)');
  expect(await song(page)).toBe(before);
  await page.keyboard.press('Enter');
  await expect.poll(() => song(page)).toContain('helper up(Notes n)');
  await expect(window_(page)).toHaveCount(0);
  await page.keyboard.press('Control+z');
  await expect.poll(() => song(page)).toBe(before);
});

test('Escape and Cancel change nothing', async ({ page }) => {
  await toClipboard(page, CODED);
  const before = await song(page);
  await page.keyboard.press('Control+Shift+V');
  await expect(window_(page)).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(window_(page)).toHaveCount(0);
  await page.keyboard.press('Control+Shift+V');
  await window_(page).getByRole('button', { name: 'Cancel' }).click();
  await expect(window_(page)).toHaveCount(0);
  expect(await song(page)).toBe(before);
});

test('the Edit menu opens it; a bar that is no whole number is never used', async ({ page }) => {
  await toClipboard(page, CODED);
  await page.locator('#menubar [data-menu="edit"]').click();
  await page.getByRole('menuitem', { name: /^Paste special/ }).click();
  const paste = window_(page).getByRole('button', { name: 'Paste', exact: true });
  await window_(page).getByRole('combobox', { name: 'Where' }).selectOption('at-bar');
  const bar = window_(page).getByRole('textbox', { name: 'Bar' });
  await bar.fill('9');
  await expect(window_(page).locator('.ps-code')).toContainText('at 9 for 4');
  await bar.fill('0');
  await expect(paste).toBeDisabled();
  await expect(window_(page).locator('.ps-count')).toHaveText('The bar is a whole number from 1.');
  await bar.press('Escape');
  await expect(bar).toHaveValue('9');
  await expect(paste).toBeEnabled();
  await paste.click();
  await expect.poll(() => song(page)).toContain('at 9 for 4');
});

test('a box takes its clips along or leaves them, keeps the focus, and what is added follows', async ({ page }) => {
  await node(page, 'twice').click({ position: { x: 40, y: 12 } });
  await page.keyboard.press('Control+c');
  await expect.poll(() => page.evaluate(() => navigator.clipboard.readText())).toContain('ample-copy');
  await page.keyboard.press('Control+Shift+V');
  const box = window_(page).locator('.ps-boxes input[data-id="notes"]'), code = window_(page).locator('.ps-code');
  await expect(box).not.toBeChecked();
  await expect(code).not.toContainText('midi-clip chords');
  await box.press(' ');
  await expect(box).toBeChecked();
  await expect(box).toBeFocused();
  await expect(code).toContainText('midi-clip chords');
});

test('the paste goes into the song it was asked in: a song that changed meanwhile is not overwritten', async ({ page }) => {
  await toClipboard(page, CODED);
  await page.keyboard.press('Control+v');
  await expect(window_(page)).toBeVisible();
  const changed = await page.evaluate(async () => {
    const store = await import('/app/store.js' as string);
    await store.applyText(store.S.doc.text.replace('tempo 100', 'tempo 101'));
    return store.S.doc.text as string;
  });
  await window_(page).getByRole('button', { name: 'Paste', exact: true }).click();
  await expect(page.locator('#toast')).toContainText('nothing was changed');
  expect(await song(page)).toBe(changed);
});

test('a choice that the server could not answer goes back, and Paste still pastes what is shown', async ({ page }) => {
  await node(page, 'twice').click({ position: { x: 40, y: 12 } });
  await page.keyboard.press('Control+c');
  await expect.poll(() => page.evaluate(() => navigator.clipboard.readText())).toContain('ample-copy');
  await page.keyboard.press('Control+Shift+V');
  const paste = window_(page).getByRole('button', { name: 'Paste', exact: true }), box = window_(page).locator('.ps-boxes input[data-id="notes"]');
  const where = window_(page).getByRole('combobox', { name: 'Where' }), bar = window_(page).getByRole('textbox', { name: 'Bar' });
  await expect(box).not.toBeChecked();
  await where.selectOption('at-bar');
  await bar.fill('9');
  await expect(window_(page).locator('.ps-code')).toContainText('at 9 for 8');

  await page.route('**/api/text/blocks', (route) => route.abort());
  await box.click();
  await expect(paste).toBeEnabled();
  await expect(box).not.toBeChecked();   // the choice of what is shown
  await bar.fill('5');
  await expect(bar).toHaveValue('9');
  await expect(paste).toBeEnabled();
  await where.selectOption('at-same');
  await expect(where).toHaveValue('at-bar');

  await page.unroute('**/api/text/blocks');
  await box.click();
  await expect(box).toBeChecked();
  await expect(window_(page).locator('.ps-code')).toContainText('midi-clip chords');
  await expect(paste).toBeEnabled();
  await paste.click();
  await expect.poll(() => song(page)).toContain('at 9 for 8');
});
