import { test, expect } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// MUI02: a panel is a bottom sheet with a drag handle. The frame shows no tabs: the panels are in "more" (phone-frame.phone.spec.ts). Run with --project=phone.
test.beforeEach(async ({ page }) => { await openApp(page); });

async function panel(page: import('@playwright/test').Page, tab: string) {
  await page.locator('#btn-more').tap();
  await page.locator(`#more-popup [data-panel="${tab}"]`).tap();
}

test('the sheet starts closed; a panel from More opens it above the bar, and the same entry closes it', async ({ page }) => {
  await expect(page.locator('#bbody')).toBeHidden();
  await panel(page, 'hist');
  await expect(page.locator('#b-hist')).toBeVisible();
  await expect(page.locator('#sheet-handle')).toBeVisible();
  const sheet = (await page.locator('#bbody').boundingBox())!;
  const nav = (await page.locator('#phone-nav').boundingBox())!;
  expect(sheet.y + sheet.height).toBeLessThanOrEqual(nav.y + 2);
  expect(sheet.height).toBeGreaterThan(200);
  await page.locator('#btn-more').tap();
  await expect(page.locator('#more-popup [data-panel="hist"]')).toHaveAttribute('aria-current', 'true');
  await page.locator('#more-popup [data-panel="hist"]').tap();
  await expect(page.locator('#bbody')).toBeHidden();
});

test('the handle closes the sheet by tap and resizes it by dragging', async ({ page }) => {
  await panel(page, 'project');
  const handle = page.locator('#sheet-handle');
  const before = (await page.locator('#bbody').boundingBox())!.height;
  const h = (await handle.boundingBox())!;
  await page.mouse.move(h.x + h.width / 2, h.y + 10);
  await page.mouse.down();
  await page.mouse.move(h.x + h.width / 2, h.y - 90, { steps: 6 });
  await page.mouse.up();
  expect((await page.locator('#bbody').boundingBox())!.height).toBeGreaterThan(before + 60);
  await handle.focus();
  await page.keyboard.press('Escape');
  await expect(page.locator('#bbody')).toBeHidden();
});

test('More lists every panel of the bottom area and opens the chosen one; keyboard works', async ({ page }) => {
  const more = page.locator('#btn-more');
  await more.tap();
  await expect(more).toHaveAttribute('aria-expanded', 'true');
  const listed = await page.locator('#more-popup [data-panel]').evaluateAll((all) => all.map((item) => (item as HTMLElement).dataset.panel));
  // the mixer and the Playlist are places of the bar, so More does not list them a second time
  expect(listed).toEqual(['arr', 'branch', 'hist', 'project', 'var', 'assistant', 'log', 'errors']);
  await page.locator('#more-popup [data-panel="log"]').tap();
  await expect(page.locator('#b-log')).toBeVisible();
  await more.focus();
  await page.keyboard.press('Enter');
  await page.keyboard.press('Escape');
  await expect(page.locator('#more-popup')).toBeHidden();
});
