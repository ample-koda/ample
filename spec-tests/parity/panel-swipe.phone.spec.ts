import { test, expect, Page } from '@playwright/test';
import { freshServer, openApp, phoneView } from '../../web/tests/support';

// The panels at the sides come in under the finger, and Back closes what is on top (D6). Real touch events, sent to the browser. Run with --project=phone.
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

async function finger(page: Page, from: [number, number], to: [number, number], opts: { back?: [number, number]; rest?: number } = {}) {
  const cdp = await page.context().newCDPSession(page);
  const send = (type: string, at?: [number, number]) => cdp.send('Input.dispatchTouchEvent', { type: type as any, touchPoints: at ? [{ x: at[0], y: at[1] }] : [] });
  const way = async (a: [number, number], b: [number, number]) => {
    for (let i = 1; i <= 8; i++) { await send('touchMove', [a[0] + (b[0] - a[0]) * i / 8, a[1] + (b[1] - a[1]) * i / 8]); await page.waitForTimeout(16); }
  };
  await send('touchStart', from);
  await way(from, to);
  if (opts.back) await way(to, opts.back);
  if (opts.rest) { await page.waitForTimeout(opts.rest); await send('touchMove', opts.back ?? to); }
  await send('touchEnd');
  await cdp.detach();
}
const left = (page: Page) => page.locator('#work.dr-L #left');
const panelLeft = (page: Page) => page.evaluate(() => document.querySelector('#left')!.getBoundingClientRect().left);
const middle = async (page: Page) => { const b = (await page.locator('#work').boundingBox())!; return b.y + b.height / 2; };

test('a swipe from the handle opens the panel, which follows the finger; a swipe back closes it', async ({ page }) => {
  const y = (await page.locator('#lip-left').boundingBox())!.y + 30;
  const cdp = await page.context().newCDPSession(page);
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: 7, y }] });
  for (const x of [40, 70, 100]) await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x, y }] });
  const half = await panelLeft(page);
  expect(half).toBeLessThan(-50);
  expect(half).toBeGreaterThan(-320);
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  await finger(page, [7, y], [300, y]);
  await expect(left(page)).toBeVisible();
  await expect.poll(() => panelLeft(page)).toBe(0);
  await finger(page, [300, y], [20, y]);
  await expect(left(page)).toBeHidden();
});

test('half way and back again leaves the panel closed', async ({ page }) => {
  const y = (await page.locator('#lip-left').boundingBox())!.y + 30;
  await finger(page, [7, y], [220, y], { back: [20, y] });
  await page.waitForTimeout(400);
  await expect(left(page)).toBeHidden();
});

test('the right panel comes in from the right', async ({ page }) => {
  const y = (await page.locator('#lip-right').boundingBox())!.y + 30;
  await finger(page, [384, y], [100, y]);
  await expect(page.locator('#work.dr-R #right')).toBeVisible();
});

test('a drag over the board at the side is the board\'s, not the panel\'s', async ({ page }) => {
  await finger(page, [28, await middle(page)], [300, await middle(page)]);
  await page.waitForTimeout(300);
  await expect(left(page)).toBeHidden();
});

test('with the setting off a swipe does nothing and the handle still opens', async ({ page }) => {
  await page.evaluate(() => import('/app/workflow.js' as string).then((m) => m.setBehaviour('panels.swipe', 'off')));
  const y = (await page.locator('#lip-left').boundingBox())!.y + 30;
  await finger(page, [7, y], [300, y], { rest: 150 });   // at rest before it lifts: else the next tap only stops a fling
  await page.waitForTimeout(300);
  await expect(left(page)).toBeHidden();
  await page.locator('#lip-left').tap();
  await expect(left(page)).toBeVisible();
});

const studio = async (page: Page) => expect(page.locator('#work')).toBeVisible();

test('Back closes the panel and stays in the Studio', async ({ page }) => {
  const url = page.url();
  await page.locator('#lip-left').tap();
  await expect(left(page)).toBeVisible();
  await page.goBack();
  await expect(left(page)).toBeHidden();
  await studio(page);
  expect(page.url()).toBe(url);
});

test('a window over a panel takes two presses of Back, the window first', async ({ page }) => {
  await page.locator('#lip-left').tap();
  await expect(left(page)).toBeVisible();
  await page.evaluate(() => import('/app/ui.js' as string).then((m) => { void m.ask('Over the panel', 'text', [['Fine', 'ok']]); }));
  await expect(page.locator('dialog[open]')).toBeVisible();
  await page.goBack();
  await expect(page.locator('dialog[open]')).toHaveCount(0);
  await expect(left(page)).toBeVisible();
  await page.goBack();
  await expect(left(page)).toBeHidden();
  await studio(page);
});

test('a panel closed by a tap leaves no step behind', async ({ page }) => {
  const length = () => page.evaluate(() => history.state?.ampleLayer ?? false);
  await page.locator('#lip-left').tap();
  await expect(left(page)).toBeVisible();
  await expect.poll(length).toBe(true);
  await page.locator('#drawer-back').tap({ position: { x: 370, y: 100 } });
  await expect(left(page)).toBeHidden();
  await expect.poll(length).toBe(false);
});

test('Back closes the menu of More and a bottom sheet, one for each press', async ({ page }) => {
  await page.locator('#btn-more').tap();
  await page.locator('#more-popup').getByRole('menuitem', { name: 'Panel', exact: true }).tap();
  await expect(page.locator('#bbody')).toBeVisible();
  await page.locator('#btn-more').tap();
  await expect(page.locator('#more-popup')).toBeVisible();
  await page.goBack();
  await expect(page.locator('#more-popup')).toBeHidden();
  await expect(page.locator('#bbody')).toBeVisible();
  await page.goBack();
  await expect(page.locator('#bbody')).toBeHidden();
  await studio(page);
});

for (const [width, height] of [[390, 844], [844, 390], [768, 1024]]) {
  for (const side of ['left', 'right'] as const) {
    test(`a swipe toward its edge closes the ${side} panel at ${width} by ${height}`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await page.locator(`#lip-${side}`).tap();
      const box = (await page.locator(`#${side}`).boundingBox())!;
      const [from, way] = side === 'left' ? [box.x + box.width - 30, -1] : [box.x + 30, 1];
      for (const [y, length] of [[0.4, 250], [0.8, 250]]) {
        await finger(page, [from, height * y], [Math.max(3, Math.min(width - 3, from + way * length)), height * y]);
        await expect(page.locator('#work')).not.toHaveClass(/dr-/);
        await page.locator(`#lip-${side}`).tap();
        await expect(page.locator(`#${side}`)).toBeVisible();
      }
    });
    test(`a short quick flick closes the ${side} panel at ${width} by ${height}`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await page.locator(`#lip-${side}`).tap();
      const box = (await page.locator(`#${side}`).boundingBox())!;
      const [from, way] = side === 'left' ? [box.x + box.width - 30, -1] : [box.x + 30, 1];
      const cdp = await page.context().newCDPSession(page);
      const at = (type: string, x?: number, ms = 0) => cdp.send('Input.dispatchTouchEvent',
        { type: type as any, timestamp: start + ms / 1000, touchPoints: x === undefined ? [] : [{ x, y: height * 0.5 }] });
      const start = Date.now() / 1000;
      await at('touchStart', from);
      for (let i = 1; i <= 5; i++) await at('touchMove', from + way * 26 * i, i * 20);
      await at('touchEnd', undefined, 110);
      await expect(page.locator('#work')).not.toHaveClass(/dr-/);
    });
    test(`the handle beside the open ${side} panel closes it at ${width} by ${height}`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await page.locator(`#lip-${side}`).tap();
      await expect(page.locator(`#${side}`)).toBeVisible();
      await page.locator(`#lip-${side}`).tap({ timeout: 3000 });
      await expect(page.locator(`#${side}`)).toBeHidden();
    });
    test(`a message does not lie over the ${side} panel at ${width} by ${height}`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await page.locator(`#lip-${side}`).tap();
      await page.evaluate(() => import('/app/ui.js' as string).then((m) => m.toast('A message of two lines, long enough to be wide on a small screen for sure')));
      const toast = (await page.locator('#toast').boundingBox())!, panel = (await page.locator(`#${side}`).boundingBox())!;
      expect(toast.y + toast.height <= panel.y || toast.x >= panel.x + panel.width || toast.x + toast.width <= panel.x).toBe(true);
    });
  }
}
