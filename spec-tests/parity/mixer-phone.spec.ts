import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// The Mixer on a phone: it opens from the views of the phone frame, and the two send knobs of an input do not lie on top of each other
// (the 44 px touch size of every button in the panel made them wider than the strip, 50 px).
freshServer();

test('on a phone the Mixer opens from the views and the send knobs of an input do not overlap', async ({ page }) => {
  await page.setViewportSize({ width: 420, height: 860 });
  await openApp(page, { reset: false });
  await expect(page.locator('#btabs button[data-t="mixer"]')).toBeHidden();
  await page.locator('#phone-nav button[data-place="mixer"]').click();
  await expect(page.locator('.mixview:visible')).toBeVisible();
  await page.locator('.mixview:visible .mixextra').first().click();   // the sends take the place of the fader
  const lane = page.locator('.mixview:visible .mixstrip[data-block="mix"] .mixchan').first();
  const sends = lane.locator('.mixsend');
  await expect(sends).toHaveCount(2);
  const [box, a, b] = await Promise.all([lane.boundingBox(), sends.nth(0).boundingBox(), sends.nth(1).boundingBox()]);
  expect(box && a && b).toBeTruthy();
  expect(a!.x + a!.width, 'the reverb knob ends where the delay knob starts').toBeLessThanOrEqual(b!.x + 0.5);
  expect(a!.x, 'both knobs lie inside their own strip, not over the next one').toBeGreaterThanOrEqual(box!.x - 0.5);
  expect(b!.x + b!.width).toBeLessThanOrEqual(box!.x + box!.width + 0.5);
});
