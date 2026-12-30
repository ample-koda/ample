import { expect, test, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// The sample check of an opened song: one quiet card only when a sound it names is not there, with a way to the block.
freshServer();
const card = (page: Page) => page.locator('#samples-card');

async function write(page: Page, text: string) {
  await page.evaluate(async (song) => {
    const { api } = await import('/app/api.js' as string);
    const doc = await api.get('/api/doc?path=song.amplet');
    await api.put('/api/doc', { path: 'song.amplet', text: song, baseVersion: doc.version });
    await api.post('/api/doc/save', { path: 'song.amplet' });
  }, text);
}
const MISSING = 'composition "m" { ample 4  tempo 92  master-seed 1 }\n\nsampler hole at 1 for 2 {\n  file "takes/gone.wav"\n}\n';

test('a song that misses nothing says nothing', async ({ page }) => {
  const asked = page.waitForResponse('**/api/samples/missing*');
  await openApp(page);
  await asked;
  await page.waitForTimeout(300);
  await expect(card(page)).toHaveCount(0);
});

test('a missing file is told once, with its block, and leads to it', async ({ page }) => {
  await openApp(page);
  await write(page, MISSING);
  await page.reload();
  await expect(card(page)).toContainText('takes/gone.wav (block hole)');
  await card(page).getByRole('button', { name: 'Show the block' }).click();
  await expect(card(page)).toHaveCount(0);
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js' as string)).S.sel)).toBe('hole');
  await expect(page.locator('#right')).toBeVisible();
  await page.evaluate(() => document.dispatchEvent(new CustomEvent('ample:song-opened')));
  await page.waitForTimeout(1500);
  await expect(card(page)).toHaveCount(0);
});

test('Esc closes the card', async ({ page }) => {
  await openApp(page);
  await write(page, MISSING);
  await page.reload();
  await card(page).getByRole('button', { name: 'Not now' }).press('Escape');
  await expect(card(page)).toHaveCount(0);
});

for (const [name, size] of [['desktop', { width: 1440, height: 900 }], ['tablet', { width: 820, height: 1180 }]] as const) {
  test(`the card lies under the header and over the panel tabs (${name})`, async ({ page }) => {
    await page.setViewportSize(size);
    await openApp(page);
    await write(page, MISSING);
    await page.reload();
    await expect(card(page)).toBeVisible();
    const box = (await card(page).boundingBox())!, header = (await page.locator('header').first().boundingBox())!;
    expect(box.y).toBeGreaterThanOrEqual(header.y + header.height);
    // nothing of the page is drawn through the card
    const covered = await card(page).evaluate((c) => {
      const b = c.getBoundingClientRect();
      return [0.1, 0.5, 0.9].flatMap((x) => [0.1, 0.5, 0.9].map((y) => document.elementFromPoint(b.x + b.width * x, b.y + b.height * y)))
        .filter((hit) => !c.contains(hit)).length;
    });
    expect(covered).toBe(0);
  });
}
