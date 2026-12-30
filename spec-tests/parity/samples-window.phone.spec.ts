import { expect, test } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// Choose a sample on a phone: one title, nothing wider than the screen, and Back closes it, standing and lying.
freshServer();
test('the window fits the phone and closes with Back', async ({ page }) => {
  await openApp(page);
  await page.evaluate(async () => {
    const { getToken } = await import('/app/api.js' as string);
    await fetch('/api/project/upload?dir=kits/a-rather-long-folder-name/mine&name=kick.wav',
      { method: 'POST', headers: { 'X-Ample-Token': getToken(), 'Content-Type': 'application/octet-stream' }, body: new Uint8Array(100) });
  });
  const box = page.locator('#samples-window');
  for (const size of [{ width: 390, height: 844 }, { width: 844, height: 390 }]) {
    await page.setViewportSize(size);
    await page.evaluate(async () => (await import('/app/samples-window.js' as string)).openSamplesWindow());
    await expect(box.getByRole('row', { name: /kick/ })).toBeInViewport({ ratio: 1 });
    await expect(box.locator('.mob-back')).toContainText('Choose a sample');
    await expect(box.locator('.tx-head')).toBeHidden();
    expect(await box.evaluate((d) => d.scrollWidth - d.clientWidth)).toBeLessThanOrEqual(0);
    await page.screenshot({ path: `test-results/samples-${size.width}.png` });
    await page.goBack();
    await expect(box).toHaveCount(0);
  }
});
