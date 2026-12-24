import { test, expect } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

// A mixer level above +12 dB (the fader ends there, the language allows +48): typed on the strip, shown as it is, and a key step starts from it.
freshServer();
test.beforeEach(async ({ page }) => {
  await openApp(page, { reset: false });
  await page.locator('#btabs button[data-t="mixer"]').click();
  await expect(page.locator('#b-mixer')).toBeVisible();
});

const firstGain = async () => {
  const doc = await api('/api/doc?path=song.amplet');
  return String(doc.blocks.find((b: { name: string }) => b.name === 'mix')?.parameters.find((p: { name: string }) => p.name === 'gains')?.value ?? '').replace(/"/g, '').trim().split(/\s+/)[0];
};

const strip = (page) => page.locator('#b-mixer .mixstrip[data-block="mix"] .mixchan').first();

test('a level typed on the strip is kept above +12 dB and the strip tells the real level', async ({ page }) => {
  await strip(page).locator('output').click();
  await page.locator('#b-mixer .mixlevelin').fill('21');
  await page.keyboard.press('Enter');
  await expect.poll(firstGain).toBe('21');
  const fader = strip(page).locator('.mixfader');
  await expect(fader).toHaveClass(/above/);
  await expect(fader).toHaveAttribute('aria-valuetext', '+21 dB, above the fader scale');
  await expect(strip(page).locator('output')).toHaveText('21 dB');
});

test('a number above +48 dB is refused and Escape cancels the typing', async ({ page }) => {
  await strip(page).locator('output').click();
  await page.locator('#b-mixer .mixlevelin').fill('48.1');
  await page.keyboard.press('Enter');
  await expect(page.locator('#b-mixer .mixlevelin')).toBeVisible();   // stays open with the reason
  await page.keyboard.press('Escape');
  await expect(page.locator('#b-mixer .mixlevelin')).toHaveCount(0);
  expect(await firstGain()).not.toBe('48.1');
});

test('a key step on a level above the scale goes from that level, not from +12', async ({ page }) => {
  await strip(page).locator('output').click();
  await page.locator('#b-mixer .mixlevelin').fill('21');
  await page.keyboard.press('Enter');
  await expect.poll(firstGain).toBe('21');
  await strip(page).locator('.mixfader').focus();
  await page.keyboard.press('ArrowDown');
  await expect.poll(firstGain).toBe('20');
  await page.locator('#btn-undo').click();
  await expect.poll(firstGain).toBe('21');   // one step of Undo
});
