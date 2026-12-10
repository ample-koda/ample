import { expect, Page, test } from '@playwright/test';
import { freshServer, launchUrl, openApp, srcText } from '../../web/tests/support';

// A drum pattern in the web source editor and in Remix (plan: drums-expand): the hints after the voices, the folded summary, + and - in the
// gutter and the quick actions under the line. The same song as tests/Ample.Language.Tests/DrumLineActionsTests.cs.
const song = 'composition "x" { ample 2  tempo 120  master-seed 1 }\ndrums d {\n  kit ample-circuit\n'
  + '  pattern kick:x.......x.......@l-2 snare:....x.......x...\n}\n\n# last line: Agjpqy ÉÅ\n';   // the last line: no glyph is cut in the pictures
const expanded = '  pattern {\n    #      1    2    3    4\n    kick   x... .... x... ....  level -2 dB\n    snare  .... x... .... x...\n  }\n';
freshServer({ song, env: { AMPLE_LITE_BUILDS_PER_MINUTE: '500', AMPLE_LITE_BUILDS_PER_HOUR: '5000' } });

const shots = process.env.DRUMS_EXPAND_SHOTS;
const shot = async (page: Page, name: string) => {
  if (shots) await page.screenshot({ path: `${shots}/drums-expand-${name}.png` });
};
const over = (a: { y: number; height: number }, b: { y: number; height: number }) => a.y < b.y + b.height - 1 && b.y < a.y + a.height - 1;
const showView = (page: Page) => page.addInitScript(() => {
  localStorage.setItem('ample.noteView', JSON.stringify({ hints: true, foldWide: false, askAbove: 32 }));
});

test.describe('web', () => {
  const cm = (page: Page) => page.locator('#se-cm');
  const control = (page: Page, kind: string) => cm(page).locator(`.cm-ample-actions [data-kind="${kind}"]`).first();

  test.beforeEach(async ({ page }) => {
    await showView(page);
    await openApp(page, { reset: false });
    await page.click('#vs-source');
    await expect.poll(() => srcText(page)).toMatch(/composition/);
  });

  test('hints after the voices, the fold shows the summary, and the text does not change', async ({ page }) => {
    await expect(cm(page).locator('.cm-ample-hint')).toHaveCount(2);
    await expect(cm(page).locator('.cm-ample-hint').first()).toHaveAttribute('data-hint', 'beats 1, 3 · level -2');
    await shot(page, 'web-hints');
    await control(page, 'fold').click();
    await expect(cm(page).locator('.cm-ample-fold')).toHaveText('pattern 2 voices · 4 hits · 1 bar');
    await expect(cm(page).locator('.cm-ample-hint')).toHaveCount(0);
    await shot(page, 'web-folded');
    expect(await srcText(page)).toBe(song);
  });

  test('+ expands the pattern one voice to a line, - collapses it to the same text', async ({ page }) => {
    await control(page, 'expand').click();
    await expect.poll(() => srcText(page)).toContain(expanded);
    await shot(page, 'web-expanded');
    await control(page, 'collapse').click();
    await expect.poll(() => srcText(page)).toBe(song);
  });

  test('Alt+Enter lists the drum actions under the line', async ({ page }) => {
    const line = cm(page).locator('.cm-line').nth(3);
    await line.click({ position: { x: 30, y: 5 } });
    await page.keyboard.press('Alt+Enter');
    const menu = page.locator('.qa-menu');
    await expect(menu.locator('button')).toHaveText(['Expand pattern', 'Fold line', 'Hide drum hints']);
    expect(over((await menu.boundingBox())!, (await line.boundingBox())!)).toBe(false);
    await shot(page, 'web-quick-actions');
    await page.keyboard.press('Escape');
  });
});

test.describe('Remix', () => {
  const editor = (page: Page) => page.locator('#lite-editor');
  const text = (page: Page) => page.locator('#lite-editor .cm-content').innerText();

  test.beforeEach(async ({ page }) => {
    await showView(page);
    await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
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
    await expect(editor(page).locator('.cm-ample-hint').first()).toHaveAttribute('data-hint', 'beats 1, 3 · level -2');
  });

  test('Remix shows the hints, expands from the gutter and collapses back', async ({ page }) => {
    await shot(page, 'remix-hints');
    await editor(page).locator('.cm-ample-actions [data-kind="expand"]').click();
    await expect.poll(() => text(page)).toContain('kick   x... .... x... ....  level -2 dB');
    await shot(page, 'remix-expanded');
    await editor(page).locator('.cm-ample-actions [data-kind="collapse"]').click();
    await expect.poll(() => text(page)).toContain('  pattern kick:x.......x.......@l-2 snare:....x.......x...');
  });

  test('Remix: Alt+Enter lists the drum actions under the line', async ({ page }) => {
    const line = editor(page).locator('.cm-line').nth(3);
    await line.click({ position: { x: 30, y: 5 } });
    await page.keyboard.press('Alt+Enter');
    const menu = page.locator('.qa-menu');
    await expect(menu.locator('button')).toHaveText(['Expand pattern', 'Fold line', 'Hide drum hints']);
    expect(over((await menu.boundingBox())!, (await line.boundingBox())!)).toBe(false);
    await shot(page, 'remix-quick-actions');
  });
});
