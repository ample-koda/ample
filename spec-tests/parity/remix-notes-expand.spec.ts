import { expect, Page, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';

// Notes one to a line in Remix (plan: notes-expand): the same note view as the web editor (web/app/note-view.js) with the code actions of the
// Remix language server: hints, the gutter, Alt+Enter and the right mouse button.
freshServer({ env: { AMPLE_LITE_BUILDS_PER_MINUTE: '500', AMPLE_LITE_BUILDS_PER_HOUR: '5000' } });

const liteUrl = () => launchUrl().replace('/#token=', '/remix/#token=');
const song = 'composition "notes" { ample 2  tempo 100  master-seed 3 }\n\nmidi-clip lead {\n  notes 1:0:1:45:100 1:2:1:45:90\n  bars 2\n}\n';
const shots = process.env.NOTES_EXPAND_SHOTS;
const shot = async (page: Page, name: string) => {
  if (shots) await page.screenshot({ path: `${shots}/notes-expand-remix-${name}.png` });
};
const editor = (page: Page) => page.locator('#lite-editor');
const text = (page: Page) => page.locator('#lite-editor .cm-content').innerText();

const showNoteView = (page: Page) => page.addInitScript(() => {
  localStorage.setItem('ample.noteView', JSON.stringify({ hints: true, foldWide: true, askAbove: 32 }));
});

test.beforeEach(async ({ page }) => {
  await showNoteView(page);
  await page.goto(liteUrl());
  await page.waitForSelector('html[data-lite-ready="true"]');
  await page.evaluate(() => new Promise<void>((resolve) => {
    const request = indexedDB.deleteDatabase('ample-remix');
    request.onsuccess = request.onerror = request.onblocked = () => resolve();
  }));
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  await editor(page).locator('.cm-content').click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(song);
  await expect(editor(page).locator('.cm-ample-hint').first()).toHaveAttribute('data-hint', 'A2 · 1 beat · v100');
});

test('Remix shows the hints and expands from the gutter and collapses back to the same text', async ({ page }) => {
  await shot(page, 'hints');
  await editor(page).locator('.cm-ample-actions [data-kind="expand"]').click();
  await expect.poll(() => text(page)).toContain('note A2  at 1:2  len 1  vel 90');
  await shot(page, 'expanded');
  await editor(page).locator('.cm-ample-actions [data-kind="collapse"]').click();
  await expect.poll(() => text(page)).toContain('  notes 1:0:1:45:100 1:2:1:45:90');
});

test('Remix: Alt+Enter and the right mouse button list the same quick actions', async ({ page }) => {
  const line = editor(page).locator('.cm-line').nth(3);
  await line.click({ position: { x: 30, y: 5 } });
  await page.keyboard.press('Alt+Enter');
  await expect(page.locator('.qa-menu button')).toHaveText(['Expand notes', 'Fold line', 'Hide note hints']);
  await shot(page, 'quick-actions');
  await page.keyboard.press('Escape');
  await line.click({ button: 'right', position: { x: 30, y: 5 } });
  const menu = page.locator('.qa-menu');
  await expect(menu).toContainText('Quick actions');
  const over = (a: { y: number; height: number }, b: { y: number; height: number }) => a.y < b.y + b.height - 1 && b.y < a.y + a.height - 1;
  expect(over((await menu.boundingBox())!, (await line.boundingBox())!)).toBe(false);   // never over the line it is about
  await expect(menu.locator('button')).toContainText(['Expand notes', 'Fold line', 'Hide note hints', 'Paste']);
  await shot(page, 'right-click');
});
