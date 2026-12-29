import { expect, Page, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';
import { expectFresh, rowsOf } from '../../web/tests/menu-rows';

// Step 14 of the web menus: the menu of the text in Remix and Lite is the menu of the plan source-editor, drawn by the shell of the Studio (the quick fix on a marked place is in lite-core.spec.ts).
// A picture at 1280 px and at phone width is made when MENU_SHOTS names a folder.
freshServer({ env: { AMPLE_LITE_BUILDS_PER_MINUTE: '500', AMPLE_LITE_BUILDS_PER_HOUR: '5000' } });

const liteUrl = () => launchUrl().replace('/#token=', '/remix/#token=');
const menu = (page: Page) => page.locator('#menu');

async function openLite(page: Page) {
  await page.goto(liteUrl());
  await page.waitForSelector('html[data-lite-ready="true"]');
  await page.locator('#lite-editor .cm-content').click();
}
const shot = async (page: Page, name: string, reopen: () => Promise<unknown>) => {
  const dir = process.env.MENU_SHOTS;
  if (!dir) return;
  await page.screenshot({ path: `${dir}/${name}-1280.png` });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.waitForTimeout(500);
  await reopen();
  await page.waitForTimeout(300);
  await page.screenshot({ path: `${dir}/${name}-phone.png` });
  await page.setViewportSize({ width: 1400, height: 900 });
  await page.waitForTimeout(500);
};

test('a right click in the text opens the menu of the plan source-editor, twice the same, and Escape gives the focus back to the text', async ({ page }) => {
  await openLite(page);
  const text = page.locator('#lite-editor .cm-content');
  const open = () => text.click({ button: 'right', position: { x: 240, y: 14 } });
  await open();
  await expectFresh(page);
  await expect(menu(page)).toHaveAttribute('data-plan', 'source-editor');
  expect(await menu(page).evaluate((m) => (m as HTMLElement).dataset.unplanned)).toBe('');
  const rows = await rowsOf(page);
  expect(rows.some((r) => r.includes('Cut Copy Paste'))).toBe(true);   // the row of buttons of the plan
  await shot(page, 'step14-lite', open);
  await page.keyboard.press('Escape');
  await expect(menu(page)).toBeHidden();
  await expect(text).toBeFocused();
  await open();
  await expectFresh(page);
  await page.keyboard.press('Escape');
});
