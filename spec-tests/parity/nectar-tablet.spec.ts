import { test, expect, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// The lanes of Nectar on a tablet: four parts pressed together leave a Playlist with only its buttons, so one part at a time has the room, and the row above it changes the part.
freshServer();
test.use({ hasTouch: true, isMobile: true });

async function openLanes(page: Page, width: number, height: number) {
  await page.setViewportSize({ width, height });
  await page.addInitScript(() => localStorage.setItem('ample.workflow', '"nectar"'));
  await openApp(page, { reset: false });
  await expect(page.locator('#nectar-rack-part')).toBeVisible();
}
const sight = (page: Page, selector: string) => page.locator(selector).evaluateAll((all) => all.filter((e) => {
  const r = e.getBoundingClientRect(), top = r.width > 0 && document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
  return Boolean(top) && e.closest('.nectar-part')!.contains(top as Element);
}).length);

for (const [width, height] of [[768, 1024], [820, 1180], [1024, 768], [1180, 820]] as const) {
  test(`${width} by ${height}: one part has the room, and its content is in sight`, async ({ page }) => {
    await openLanes(page, width, height);
    const choose = page.locator('.nectar-choose button');
    await expect(choose).toHaveCount(4);
    for (const [part, content, least] of [['playlist', '.pl-row .pl-label, .pl-row .pl-name', 3], ['mixer', '.mixms', 3], ['browser', '[role=treeitem]', 3], ['rack', '.rack-name', 6]] as const) {
      const button = page.locator(`.nectar-choose [data-part="${part}"]`);
      const box = (await button.boundingBox())!;
      expect(Math.min(box.width, box.height), `the button of ${part}`).toBeGreaterThanOrEqual(39.5);
      await button.tap();
      await expect(button).toHaveAttribute('aria-pressed', 'true');
      await expect(page.locator('.nectar-part:visible')).toHaveCount(1);
      const room = (await page.locator(`#nectar-${part}-part`).boundingBox())!;
      expect(room.height, `the height of ${part}`).toBeGreaterThan(height * 0.55);
      expect(room.width, `the width of ${part}`).toBeGreaterThan(width * 0.9);
      await expect.poll(() => sight(page, `#nectar-${part} :is(${content})`), { message: `what is in sight of ${part}` }).toBeGreaterThanOrEqual(least);
    }
    expect(await choose.evaluateAll((all) => all.filter((e) => e.scrollWidth > e.clientWidth + 1).map((e) => e.textContent)), 'whole words').toEqual([]);
    // the row of the parts and the row of the views do not lie over each other
    const row = (await page.locator('.nectar-choose').boundingBox())!, last = (await choose.last().boundingBox())!, views = (await page.locator('#vswitch').boundingBox())!;
    const apart = last.x + last.width <= views.x || row.y + row.height <= views.y + 0.5 || views.y + views.height <= row.y + 0.5;
    expect(apart).toBe(true);
  });
}

test('a big tablet lying down keeps the four parts together', async ({ page }) => {
  await openLanes(page, 1366, 1024);
  await expect(page.locator('.nectar-part:visible')).toHaveCount(4);
});
