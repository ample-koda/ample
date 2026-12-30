import { test, expect } from '@playwright/test';
import { addServerDrums, addTemplateBlock, freshServerPerTest, openApp } from '../../web/tests/support';
import { connect, wavFixture } from './support/live-chain-fixture';

// The Live button of an Advanced window: in the toolbar (it was "Fuse" under Compare / render), it plays the block in its place in the song and Stop ends it.
freshServerPerTest();

async function openTone(page, slow = 0) {
  await openApp(page, { reset: false });
  await addServerDrums(page, 'src');   // a drums block the browser cannot make itself, so the chain plays the take stood in below (#3022)
  await addTemplateBlock(page, 'eq', 'tone');
  await connect(page, 'src', 'tone');
  await expect.poll(() => page.evaluate(() => import('/app/store.js').then(
    (s) => s.flat().links.some((l) => l.type === 'audio' && l.from === 'src' && l.to === 'tone')))).toBe(true);
  await page.route('**/api/control/block*', (route) => route.fulfill({ json: { selected: 'take-src' } }));
  await page.route('**/api/takes/**', async (route) => {
    const path = new URL(route.request().url()).pathname;
    if (path.endsWith('/peaks')) return route.fulfill({ json: { peaks: [] } });
    if (!path.endsWith('/download')) return route.fulfill({ json: { audioDataId: 'data-src' } });
    if (slow) await new Promise((resolve) => setTimeout(resolve, slow));
    return route.fulfill({ status: 200, contentType: 'audio/wav', body: wavFixture() });
  });
  await page.route('**/api/data/**', (route) => route.fulfill({ status: 200, contentType: 'audio/wav', body: wavFixture() }));
  await page.evaluate(() => import('/app/store.js').then((s) => {
    const takes = new Proxy({}, { get: (_, key) => (key === 'src' ? 'take-src' : undefined) });
    Object.defineProperty(s.S.build, 'takes', { get: () => takes, set: () => {} });
  }));
  await page.locator('.node[data-id="tone"]').getByRole('button', { name: 'Advanced', exact: true }).click();
  const dialog = page.locator('#studio');
  await expect(dialog.locator('.studio-live')).toHaveText('Live');
  return dialog;
}
const chain = (page) => page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainState()));
const blockNow = (page, id: string) => chain(page).then((c) => c.items.find((item) => item.id === id));

test('Live is in the toolbar, plays the block in the song, and Stop live ends it', async ({ page }) => {
  const dialog = await openTone(page), live = dialog.locator('.studio-live');
  await expect(live).toBeVisible();   // without opening Compare / render
  const play = (await dialog.getByRole('button', { name: 'Live local preview' }).boundingBox())!, box = (await live.boundingBox())!;
  expect(Math.abs(play.y - box.y), 'Live stands beside Play, not on a row below it').toBeLessThan(play.height);
  await expect(dialog.getByRole('button', { name: /Fuse/ })).toHaveCount(0);   // one button for one thing
  await live.click();
  await expect(live).toHaveText('■ Stop live');
  await expect(live).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('.livechain')).toBeVisible();
  expect((await chain(page)).target).toBe('tone');
  await expect.poll(() => page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainLevels('tone')?.left ?? 0))).toBeGreaterThan(0.005);
  await expect(dialog.locator('footer')).toContainText('Live in the song');
  if (process.env.AMPLE_LIVE_SHOT) await page.screenshot({ path: process.env.AMPLE_LIVE_SHOT });

  await live.click();
  await expect(live).toHaveText('Live');
  await expect(page.locator('.livechain')).toHaveCount(0);
  await expect(dialog.locator('footer')).not.toContainText('Live in the song');
});

test('a knob that is let go and A/B stay in the live sound', async ({ page }) => {
  const dialog = await openTone(page), live = dialog.locator('.studio-live');
  await dialog.getByRole('button', { name: 'Live local preview' }).click();   // a preview of this effect alone, that Live takes over
  await expect(dialog.getByRole('button', { name: 'Live local preview' })).toHaveText('■ Stop');
  await live.click();
  await expect(live).toHaveText('■ Stop live');
  await expect(dialog.getByRole('button', { name: 'Live local preview' })).toHaveText('▶ Play');

  const mid = dialog.getByRole('slider', { name: 'Mid', exact: true }), before = await mid.getAttribute('aria-valuenow');
  await mid.focus(); await page.keyboard.press('ArrowUp');
  await expect(mid).not.toHaveAttribute('aria-valuenow', before!);
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.text)).toMatch(/tone[\s\S]*mid/);
  await page.waitForTimeout(500);   // longer than the 180 ms after which the window plays its own preview again
  expect((await chain(page)).active, 'the live sound goes on after a knob').toBe(true);

  const ab = dialog.getByRole('button', { name: 'A/B bypass' });
  await ab.click();
  await expect(ab).toHaveAttribute('aria-pressed', 'true');
  expect((await blockNow(page, 'tone')).bypassed).toBe(true);
  await page.locator('.livechain [data-block="tone"] button').first().evaluate((b: HTMLElement) => b.click());   // the same switch; the window lies over the bar
  await expect(ab).toHaveAttribute('aria-pressed', 'false');
  expect((await chain(page)).active).toBe(true);
});

test('Play takes the sound back from Live, and Live can be cancelled while it starts', async ({ page }) => {
  const dialog = await openTone(page, 1500), live = dialog.locator('.studio-live');
  const width = async () => Math.round((await live.boundingBox())!.width), before = await width();
  await live.click();
  await expect(live).toHaveText('■ Cancel live');
  expect(await width(), 'the buttons after Live do not move when its label changes').toBe(before);
  await live.click();
  await expect(live).toHaveText('Live');
  await page.waitForTimeout(2000);   // longer than the take that was asked for
  expect((await chain(page)).active).toBe(false);

  await live.click();
  await expect(live).toHaveText('■ Stop live');
  await dialog.getByRole('button', { name: 'Live local preview' }).click();
  await expect(live).toHaveText('Live');
  expect((await chain(page)).active).toBe(false);
  await expect(dialog.locator('footer')).toContainText('Live local preview · tone');
});
