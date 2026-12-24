import fs from 'node:fs';
import { expect, Page, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';
import { isHeard, listen, moduleBytes } from './tracker-support';

// The tracker in Remix, on a server that serves only what the public Remix has: a module comes in, is changed, and is still there after a reload.
freshServer({ liteOnly: true });

async function open(page: Page) {
  await page.goto(new URL('/remix/', launchUrl()).toString());
  await page.waitForSelector('html[data-lite-ready="true"]', { timeout: 45_000 });
}
/** Every request that failed or was refused while the page did something. */
function watch(page: Page) {
  const problems: string[] = [];
  page.on('pageerror', (error) => problems.push(`pageerror: ${error.message}`));
  page.on('requestfailed', (request) => problems.push(`failed: ${request.url()} ${request.failure()?.errorText ?? ''}`));
  page.on('response', (response) => { if (response.status() >= 400 && !response.url().endsWith('/favicon.ico')) problems.push(`${response.status()}: ${response.url()}`); });
  return problems;
}

test('X-08 X-09 a module goes into Remix, a note is changed and heard, and a reload has it all', async ({ page }) => {
  test.setTimeout(120_000);
  const problems = watch(page), root = page.locator('#lite-tracker'), grid = root.getByRole('grid');
  await open(page);
  await listen(page);
  await page.setInputFiles('#lite-upload', { name: 'tiny.it', mimeType: 'application/octet-stream', buffer: Buffer.from(moduleBytes('tiny')) });
  const ask = page.locator('dialog.tkdialog').filter({ hasText: 'Import a tracker module' });
  await expect(ask).toBeVisible({ timeout: 20_000 });
  await ask.getByRole('radio', { name: 'Make it editable' }).check();
  await ask.getByRole('button', { name: 'Import' }).click();
  await expect(ask).toBeHidden();
  await expect(page.locator('#lite-tracker-open')).toBeVisible({ timeout: 20_000 });
  await page.click('#lite-tracker-open');
  await expect(grid).toBeVisible({ timeout: 20_000 });
  await root.getByRole('button', { name: 'Record', exact: true }).click();
  await grid.focus();
  for (const key of ['Control+Home', 'Home', 'ArrowDown', 'ArrowDown', 'z']) await page.keyboard.press(key);
  await expect.poll(() => page.locator('#lite-editor .cm-content').evaluate((e) => (e as HTMLElement).innerText)).toMatch(/2 +1 C-4 01/);
  await root.getByRole('button', { name: 'Play song', exact: true }).click();
  await isHeard(page);
  await root.getByRole('button', { name: 'Stop', exact: true }).click();
  await page.click('#lite-tracker-close');
  await expect(root).toHaveCount(0);
  await expect(page.locator('html')).toHaveAttribute('data-lite-ready', 'true');
  await page.waitForTimeout(1500);   // the save of this browser is on its way
  await open(page);
  // The samples come late here, so the keys come before there is a module: the pattern has the focus and says that it is busy, and it answers them all when it was read.
  await page.evaluate(() => {
    const w = window as any, read = Blob.prototype.arrayBuffer, late = new Promise<void>((go) => { w.samplesCome = go; });
    Blob.prototype.arrayBuffer = async function (this: Blob) { await late; return read.call(this); };
  });
  await page.click('#lite-tracker-open');
  await expect(grid).toBeFocused({ timeout: 20_000 });
  for (const key of ['Control+Home', 'Home', 'ArrowDown', 'ArrowDown', 'Control+Space', 'ArrowDown', 'ArrowDown', 'z']) await page.keyboard.press(key);
  await expect(grid).toHaveAttribute('aria-busy', 'true');
  await expect(root.locator('.tkcursor')).not.toHaveAttribute('aria-label');
  await page.evaluate(() => (window as any).samplesCome());
  await expect(grid).not.toHaveAttribute('aria-busy');
  await expect.poll(() => page.locator('#lite-editor .cm-content').evaluate((e) => (e as HTMLElement).innerText)).toMatch(/4 +1 C-4 01/);
  await expect(root.locator('.tkcursor')).toHaveAttribute('aria-label', /^Row 5,/);
  for (let i = 0; i < 3; i++) await page.keyboard.press('ArrowUp');
  await expect(root.locator('.tkcursor')).toHaveAttribute('aria-label', /^Row 2, .*C-4/);
  // the way out needs no server
  await root.getByRole('button', { name: 'Export', exact: true }).click();
  const dialog = page.locator('dialog.tkdialog').filter({ hasText: 'Export as' });
  await dialog.getByLabel('Export as').selectOption('it');
  const coming = page.waitForEvent('download');
  await dialog.getByRole('button', { name: /^Export/ }).click();
  const bytes = fs.readFileSync((await (await coming).path())!);
  expect(bytes.toString('latin1', 0, 4)).toBe('IMPM');
  expect(problems).toEqual([]);
});
