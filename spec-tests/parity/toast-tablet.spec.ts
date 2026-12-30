import { test, expect, type Page } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// A message never lies over the buttons of the header, with a finger on a tablet and a window or a side panel open.
test.use({ hasTouch: true, isMobile: true });

const covered = (page: Page) => page.evaluate(() => {
  const t = document.querySelector('#toast')!.getBoundingClientRect();
  return [...document.querySelectorAll('header button, #tabbar button')].filter((b) => {
    const r = b.getBoundingClientRect();
    return r.width && r.left < t.right && r.right > t.left && r.top < t.bottom && r.bottom > t.top;
  }).map((b) => b.id || b.textContent!.trim());
});
const say = (page: Page) => page.evaluate(async () => (await import('/app/ui.js' as string)).toast('Select a MIDI clip or an instrument first.'));

for (const [width, height] of [[768, 1024], [1024, 768], [1180, 820]] as const) {
  test(`${width} by ${height}: the message keeps off the header`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await openApp(page);
    const check = async (when: string) => {
      await say(page);
      await expect(page.locator('#toast')).toBeVisible();
      await page.waitForTimeout(400);
      expect(await covered(page), when).toEqual([]);
    };
    await check('at rest');
    await page.locator('#lip-left').tap();
    await check('with a side panel open');
    await page.locator('#lip-left').tap();
    await page.evaluate(async () => { await (await import('/app/sequencer.js' as string)).openRack({}); });
    await check('with the rack window open');
  });
}
