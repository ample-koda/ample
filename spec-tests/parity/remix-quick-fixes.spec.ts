import { expect, Page, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';

// Quick fixes with more than one choice in Remix (web/app/note-view.js, web/lib/quick-fixes.mjs): two autofixes sit under "Auto fixes available (2)",
// and choosing the second one applies the second edit (the owner remembered Alt+Enter, second option, first edit applied). One autofix and a suggestion
// (AMP2049: Add tail, Use auto span) stay rows of their own.
freshServer({ env: { AMPLE_LITE_BUILDS_PER_MINUTE: '500', AMPLE_LITE_BUILDS_PER_HOUR: '5000' } });

const liteUrl = () => launchUrl().replace('/#token=', '/remix/#token=');
const head = 'composition "fixes" { ample 2  tempo 120  master-seed 3 }\n\n';
const drums = head + 'drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n';
const span = head + 'midi-clip c {\n  notes 1:0:4:60:100 2:0:4:62:100\n}\n\nsynth s at 1 for 3 {\n  wave sine\n  from c.notes -> notes\n}\n';
const editor = (page: Page) => page.locator('#lite-editor');
const text = (page: Page) => page.locator('#lite-editor .cm-content').innerText();
const shots = process.env.QUICK_FIX_SHOTS;   // a folder: the pictures of the menus for the pull request

async function open(page: Page, song: string) {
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
}

// Alt+Enter on a line, after the language server has seen the text (the list comes from its code actions)
async function quickActions(page: Page, line: number, expected: string) {
  await expect(async () => {
    await page.keyboard.press('Escape');
    await editor(page).locator('.cm-line').nth(line).click({ position: { x: 20, y: 5 } });
    await page.keyboard.press('Alt+Enter');
    await expect(page.locator('.qa-menu').first()).toContainText(expected, { timeout: 1500 });
  }).toPass({ timeout: 30000 });
}

test('two autofixes sit under one row, and the second one writes the second kit', async ({ page }) => {
  await open(page, drums);
  await quickActions(page, 2, 'Auto fixes available (2)');
  const group = page.locator('.qa-menu button.qa-group');
  await expect(group).toHaveText('Auto fixes available (2)');
  await expect(page.locator('.qa-menu button', { hasText: 'Write kit' })).toHaveCount(0);   // not in the first list
  await group.click();
  const sub = page.locator('.qa-sub button');
  await expect(sub).toHaveText(['Write kit ample-circuit', 'Write kit ample-legacy-v0.1.32']);
  if (shots) await page.screenshot({ path: `${shots}/remix-auto-fixes-submenu.png` });
  await sub.nth(1).click();
  await expect.poll(() => text(page)).toContain('kit ample-legacy-v0.1.32');
  expect(await text(page)).not.toContain('kit ample-circuit');
});

test('the keyboard opens the submenu and Enter on the second row writes the second kit', async ({ page }) => {
  await open(page, drums);
  await quickActions(page, 2, 'Auto fixes available (2)');
  const rows = page.locator('.qa-menu:not(.qa-sub) button');
  const labels = await rows.allInnerTexts();
  for (let k = 0; k < labels.indexOf('Auto fixes available (2)'); k++) await page.keyboard.press('ArrowDown');
  await page.keyboard.press('ArrowRight');
  await expect(page.locator('.qa-sub button').nth(0)).toHaveAttribute('aria-selected', 'true');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  await expect.poll(() => text(page)).toContain('kit ample-legacy-v0.1.32');
  expect(await text(page)).not.toContain('kit ample-circuit');
});

test('one autofix and a suggestion stay rows of their own, and the second row applies the suggestion', async ({ page }) => {
  await open(page, span);
  await quickActions(page, 6, 'Add tail 1bar');
  await expect(page.locator('.qa-menu button.qa-group')).toHaveCount(0);
  if (shots) await page.screenshot({ path: `${shots}/remix-one-autofix-and-a-suggestion.png` });
  const rows = page.locator('.qa-menu button');
  const labels = await rows.allInnerTexts();
  expect(labels.indexOf('Add tail 1bar')).toBeLessThan(labels.indexOf('Use auto span'));
  await rows.filter({ hasText: 'Use auto span' }).click();
  await expect.poll(() => text(page)).toContain('synth s at 1 for auto {');
  expect(await text(page)).not.toContain('tail 1bar');
});
