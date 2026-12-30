import { test, expect } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// A phone has no lip under the top bar (it hung over the content), and the full screen switch sits in the more menu. Run with --project=phone.
test.beforeEach(async ({ page }) => { await openApp(page); });

test('there is no lip, and a top bar that was hidden before is shown', async ({ page }) => {
  await page.evaluate(() => {
    const layout = JSON.parse(localStorage.getItem('ample.layout') || '{}');
    localStorage.setItem('ample.layout', JSON.stringify({ ...layout, noH: true }));
  });
  await page.reload();
  await expect(page.locator('body > header')).toBeVisible();
  await expect(page.locator('#lip-top')).toBeHidden();
  await expect(page.locator('body')).not.toHaveClass(/noH/);
});

test('the more menu has, where the browser allows it, "Full screen", and no switch that hides the bar', async ({ page }) => {
  await page.locator('#btn-more').click();
  await expect(page.getByRole('menuitem', { name: 'Hide top bar' })).toHaveCount(0);
  const allowed = await page.evaluate(() => document.fullscreenEnabled);
  await expect(page.getByRole('menuitem', { name: 'Full screen' })).toHaveCount(allowed ? 1 : 0);
});

test('the page is an installable web app: manifest with a standalone display and icons', async ({ page }) => {
  const href = await page.locator('link[rel=manifest]').getAttribute('href');
  const manifest = await page.evaluate(async (url) => (await fetch(url!, { credentials: 'include' })).json(), href);
  expect(manifest.display).toBe('standalone');
  expect(manifest.icons.length).toBeGreaterThan(1);
  expect(await page.locator('meta[name=theme-color]').getAttribute('content')).toBeTruthy();
});

test('View > Block library and Properties open a drawer on a small screen, and Escape closes it', async ({ page }) => {
  for (const [name, side] of [['Block library', '#left'], ['Properties', '#right']] as const) {
    await page.locator('#btn-more').click();
    await page.getByRole('menuitem', { name }).click();
    await expect(page.locator(side)).toBeVisible();
    const box = await page.locator(side).boundingBox();
    expect(box!.width).toBeGreaterThan(200);
    await page.keyboard.press('Escape');
    await expect(page.locator(side)).toBeHidden();
  }
});
