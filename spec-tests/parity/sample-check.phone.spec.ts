import { expect, test } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// The card of the sample check on a phone: it fits, it leads to the properties of the block, and Back closes it like every other layer.
freshServer();
test('the card fits the phone, shows the block and is one step of Back', async ({ page }) => {
  await openApp(page);
  await page.evaluate(async () => {
    const { api } = await import('/app/api.js' as string);
    const doc = await api.get('/api/doc?path=song.amplet');
    const text = 'composition "m" { ample 4  tempo 92  master-seed 1 }\n\nsampler hole at 1 for 2 {\n  file "takes/a-long-name-of-a-recording-that-is-gone.wav"\n}\n';
    await api.put('/api/doc', { path: 'song.amplet', text, baseVersion: doc.version });
    await api.post('/api/doc/save', { path: 'song.amplet' });
  });
  const card = page.locator('#samples-card');
  for (const size of [{ width: 390, height: 844 }, { width: 844, height: 390 }]) {
    await page.setViewportSize(size);
    await page.reload();
    await expect(card).toBeVisible();
    await expect(card).toBeInViewport({ ratio: 1 });
    await page.screenshot({ path: `test-results/sample-check-${size.width}.png` });
    await page.goBack();
    await expect(card).toHaveCount(0);
  }
  await page.reload();
  await card.getByRole('button', { name: 'Show the block' }).tap();
  await expect(page.locator('#work.dr-R #right')).toBeVisible();
});
