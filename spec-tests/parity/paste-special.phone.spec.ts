import { expect, test, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// Paste special on a phone: the window covers the screen, its buttons are reachable standing and lying, and Back closes it without leaving the Studio.
const CODED = 'helper up(Notes n) -> Notes { n |> transpose(12st) }\n\nmidi-clip high at 1 for 4 {\n  notes 1:0:1:45:96 |> up()\n}\n';

freshServer();
test.beforeEach(async ({ context, page }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await openApp(page, { reset: false });
});

const window_ = (page: Page) => page.getByRole('dialog', { name: 'Paste special' });
const open = async (page: Page) => {
  await page.evaluate((value) => navigator.clipboard.writeText(value), CODED);
  await page.keyboard.press('Control+Shift+V');
  await expect(window_(page)).toBeVisible();
};

for (const [width, height] of [[390, 844], [844, 390]]) {
  test(`the window covers a screen of ${width} by ${height}, and Back closes it`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    const at = page.url();
    await open(page);
    const box = (await window_(page).boundingBox())!;
    expect([box.x, box.y, box.width, box.height].map(Math.round)).toEqual([0, 0, width, height]);
    for (const name of ['Paste', 'Cancel']) {
      const button = window_(page).getByRole('button', { name, exact: true });
      await expect(button).toBeInViewport({ ratio: 1 });
      expect((await button.boundingBox())!.height).toBeGreaterThanOrEqual(40);
    }
    await page.goBack();
    await expect(window_(page)).toHaveCount(0);
    expect(page.url()).toBe(at);
    await expect(page.locator('#cv')).toBeAttached();
  });
}
