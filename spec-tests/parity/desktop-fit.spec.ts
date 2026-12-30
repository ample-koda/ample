import { test, expect, type Page } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// What a window of 1440 by 900 shows at rest: nothing is cut off, nothing lies over something else, and no button has an empty middle.
test.beforeEach(async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await openApp(page);
});

/** The elements of a selector whose words do not fit in them. */
const cut = (page: Page, selector: string) => page.locator(selector).evaluateAll((all) => all.filter((e) => e.scrollWidth > e.clientWidth + 1)
  .map((e) => `${e.getAttribute('data-name') || e.textContent}: ${e.scrollWidth} in ${e.clientWidth}`));

test('Play says what it does beside its glyph', async ({ page }) => {
  await expect(page.locator('#btn-preview')).toHaveText(/play/i);
});

test('the meter of the volume button is shown whole or not at all', async ({ page }) => {
  await expect(page.locator('#btn-volume .vol-mini')).toBeHidden();
});

test('the tabs of the left panel are not cut', async ({ page }) => {
  expect(await cut(page, '#ltabs button')).toEqual([]);
});

test('the badge of a template does not lie over its star', async ({ page }) => {
  const over = await page.locator('.tplitem').evaluateAll((items) => items.filter((item) => {
    const star = item.querySelector('.tplstar')?.getBoundingClientRect();
    return !!star && [...item.children].some((c) => {
      if (c.classList.contains('tplstar') || !c.getClientRects().length) return false;
      const r = c.getBoundingClientRect();
      return r.right > star.left + 0.5 && r.left < star.right && r.bottom > star.top && r.top < star.bottom;
    });
  }).map((item) => item.textContent));
  expect(over).toEqual([]);
});
