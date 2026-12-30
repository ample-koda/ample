import { expect, test } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// With a mouse the channel rack is a window of its own: it stays when another view is asked for (a finger's screen: view-places.phone.spec.ts).
freshServer();

test('on a desktop the floating rack stays when a view is asked for', async ({ page }) => {
  await openApp(page);
  await page.evaluate(async () => (await import('/app/rack.js' as string)).toggleRackWindow());
  for (const command of ['view.playlist', 'view.mixer']) {
    await page.evaluate(async (c) => { await (await import('/app/keymap.js' as string)).runCommand(c); }, command);
  }
  await page.locator('#btabs button[data-t="arr"]').click();
  await page.waitForTimeout(300);
  await expect(page.locator('#rack-window')).toHaveCount(1);
});
