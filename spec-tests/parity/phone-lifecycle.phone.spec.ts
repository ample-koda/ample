import { test, expect, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// A swipe of a side panel that is broken off (a second finger, a cancelled touch, a new swipe during the last one's animation, a turned screen) leaves the
// panel where it belongs and without a style of its own; Back closes the list of open files; turning the phone keeps the bottom sheet. Run with --project=phone.
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

type Point = [number, number];
async function touches(page: Page) {
  const cdp = await page.context().newCDPSession(page);
  const send = (type: string, ...at: Point[]) => cdp.send('Input.dispatchTouchEvent', { type: type as any, touchPoints: at.map(([x, y]) => ({ x, y })) });
  return { send, done: () => cdp.detach() };
}
const left = (page: Page) => page.locator('#work.dr-L #left');
const inline = (page: Page) => page.evaluate(() => { const s = (document.querySelector('#left') as HTMLElement).style; return s.transform + s.transition; });
const handleY = async (page: Page) => (await page.locator('#lip-left').boundingBox())!.y + 30;

test('a second finger during an opening swipe puts the panel back, closed and without a style of its own', async ({ page }) => {
  const y = await handleY(page), t = await touches(page);
  await t.send('touchStart', [7, y]);
  for (const x of [40, 80, 120, 160]) await t.send('touchMove', [x, y]);
  expect(await inline(page)).not.toBe('');
  await t.send('touchStart', [160, y], [200, y + 120]);
  await t.send('touchEnd', [200, y + 120]);
  await t.send('touchEnd');
  await t.done();
  await expect(left(page)).toBeHidden();
  expect(await inline(page)).toBe('');
});

test('a second finger during a closing swipe leaves the panel open, without a style of its own', async ({ page }) => {
  await page.locator('#lip-left').tap();
  await expect(left(page)).toBeVisible();
  const y = await handleY(page), t = await touches(page);
  await t.send('touchStart', [300, y]);
  for (const x of [270, 230, 190, 150]) await t.send('touchMove', [x, y]);
  expect(await inline(page)).not.toBe('');
  await t.send('touchStart', [150, y], [200, y + 120]);
  await t.send('touchEnd');
  await t.done();
  await expect(left(page)).toBeVisible();
  expect(await inline(page)).toBe('');
  await expect.poll(() => page.evaluate(() => document.querySelector('#left')!.getBoundingClientRect().left)).toBe(0);
});

test('a cancelled touch during a swipe puts the panel back', async ({ page }) => {
  const y = await handleY(page), t = await touches(page);
  await t.send('touchStart', [7, y]);
  for (const x of [40, 80, 120, 160]) await t.send('touchMove', [x, y]);
  await t.send('touchCancel');
  await t.done();
  await expect(left(page)).toBeHidden();
  expect(await inline(page)).toBe('');
});

test('a new swipe during the animation of the last one is not undone when that animation ends', async ({ page }) => {
  const y = await handleY(page), t = await touches(page);
  // a swipe that opens: its animation settles 170 ms after the finger lifts
  await t.send('touchStart', [7, y]);
  for (const x of [60, 120, 180, 240, 300, 330]) await t.send('touchMove', [x, y]);
  await t.send('touchEnd');
  // at once a swipe on the panel that closes it, held still past that moment
  await t.send('touchStart', [300, y]);
  for (const x of [270, 230, 190, 150]) await t.send('touchMove', [x, y]);
  await page.waitForTimeout(300);
  expect(await inline(page)).toContain('translateX');
  await t.send('touchMove', [20, y]);
  await t.send('touchEnd');
  await t.done();
  await expect(left(page)).toBeHidden();
  await expect.poll(() => inline(page)).toBe('');
});

test('turning the phone during a swipe puts the panel back', async ({ page }) => {
  const y = await handleY(page), t = await touches(page);
  await t.send('touchStart', [7, y]);
  for (const x of [40, 80, 120, 160]) await t.send('touchMove', [x, y]);
  await page.setViewportSize({ width: 844, height: 390 });
  await expect(page.locator('body')).toHaveAttribute('data-frame', 'rail');
  await t.send('touchEnd');
  await t.done();
  expect(await inline(page)).toBe('');
  await page.setViewportSize({ width: 390, height: 844 });
});

test('Back closes the list of open files, and only that', async ({ page }) => {
  const url = page.url();
  await page.locator('#h-project').tap();
  await expect(page.locator('#tabs-popup')).toBeVisible();
  await page.goBack();
  await expect(page.locator('#tabs-popup')).toHaveCount(0);
  await expect(page.locator('#work')).toBeVisible();
  expect(page.url()).toBe(url);
});

test('turning the phone keeps an open bottom sheet open, both ways', async ({ page }) => {
  await page.locator('#btn-more').tap();
  await page.locator('#more-popup [data-panel="hist"]').tap();
  await expect(page.locator('#bbody')).toBeVisible();
  await page.setViewportSize({ width: 844, height: 390 });
  await expect(page.locator('body')).toHaveAttribute('data-frame', 'rail');
  await expect(page.locator('#bbody')).toBeVisible();
  await page.setViewportSize({ width: 390, height: 844 });
  await expect(page.locator('body')).toHaveAttribute('data-frame', 'bar');
  await expect(page.locator('#bbody')).toBeVisible();
});
