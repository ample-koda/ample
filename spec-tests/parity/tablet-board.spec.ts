import { test, expect, type Page } from '@playwright/test';
import { bottomTab, freshServer, openApp } from '../../web/tests/support';

// A tablet lying down: the two side panels and the bottom panel left the board a slot of 370 by 200. The side panels come in over the work there, and the bottom panel starts folded.
freshServer();
test.use({ hasTouch: true, isMobile: true });
const box = async (page: Page, selector: string) => (await page.locator(selector).boundingBox())!;

for (const [width, height] of [[1024, 768], [1180, 820], [1112, 834], [768, 1024]] as const) {
  test(`${width} by ${height}: the board has the room, and the panels come over it`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await openApp(page);
    await expect(page.locator('#cv .node').first()).toBeVisible();
    const board = await box(page, '#cv');
    expect(board.height, 'the height of the board').toBeGreaterThan(height * 0.45);
    expect(board.width, 'the width of the board').toBeGreaterThan(width * 0.9);
    for (const [side, handle] of [['#left', '#lip-left'], ['#right', '#lip-right']] as const) {
      await expect(page.locator(side)).toBeHidden();
      await page.locator(handle).tap();
      await expect(page.locator(side)).toBeVisible();
      const panel = await box(page, side);
      expect(panel.width, `${side} is wide enough to read`).toBeGreaterThanOrEqual(300);
      expect(panel.height, `${side} is high enough to work in`).toBeGreaterThan(height * 0.6);
      expect((await box(page, '#cv')).width, 'the board does not shrink').toBe(board.width);
      await page.locator('#drawer-back').tap({ position: { x: side === '#left' ? width - 60 : 60, y: 200 } });
      await expect(page.locator(side)).toBeHidden();
      if (width <= 900) continue;   // the cross stands in the title, which a narrow screen does not have
      await page.locator(handle).tap();
      await page.locator(`${side} .panel-close`).tap();
      await expect(page.locator(side)).toBeHidden();
    }
  });
  test(`${width} by ${height}: with the mixer open the zoom buttons leave the board free @quarantine`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await openApp(page);
    await bottomTab(page, 'mixer');
    await expect(page.locator('#b-mixer')).toBeVisible();
    // the faders are whole and long enough to set, with M and S under them
    const strips = await page.locator('#b-mixer .mixchan:has(.mixfader):has(.mixms)').evaluateAll((all) => all.map((strip) => {
      const pane = document.querySelector('#b-mixer')!.getBoundingClientRect();
      const fader = strip.querySelector('.mixfader')!.getBoundingClientRect(), mute = strip.querySelector('.mixms')!.getBoundingClientRect();
      return { long: Math.round(fader.height), whole: fader.top >= pane.top && mute.bottom <= pane.bottom + 1 };
    }));
    expect(strips.length).toBeGreaterThan(0);
    for (const strip of strips) { expect(strip.whole).toBe(true); expect(strip.long).toBeGreaterThanOrEqual(60); }
    const board = await box(page, '#cv'), zoom = await box(page, '#zoomctl');
    expect(board.height).toBeGreaterThanOrEqual(140);
    expect((zoom.width * zoom.height) / (board.width * board.height), 'the part of the board under the zoom buttons').toBeLessThan(0.2);
    expect(zoom.y).toBeGreaterThanOrEqual(board.y);
    await page.locator('#b-min').tap();   // one tap gives the board its room back
    await expect.poll(async () => (await box(page, '#cv')).height).toBeGreaterThan(height * 0.45);
  });
}

test('an opened bottom panel stays open after a reload', async ({ page }) => {
  await page.setViewportSize({ width: 1024, height: 768 });
  await openApp(page);
  await expect(page.locator('#bottom')).toHaveClass(/\bmin\b/);
  await page.locator('#b-min').tap();
  await expect(page.locator('#bottom')).not.toHaveClass(/\bmin\b/);
  await openApp(page, { reset: false });
  await expect(page.locator('#bottom')).not.toHaveClass(/\bmin\b/);
});

test('the panel can be dragged higher, for long faders', async ({ page }) => {
  await page.setViewportSize({ width: 1024, height: 768 });
  await openApp(page);
  await bottomTab(page, 'mixer');
  const before = (await box(page, '#bottom')).height, grip = await box(page, '#bgrip');
  await page.mouse.move(512, grip.y + grip.height / 2);
  await page.mouse.down();
  await page.mouse.move(512, 250, { steps: 6 });
  await page.mouse.up();
  await expect.poll(async () => (await box(page, '#bottom')).height).toBeGreaterThan(before + 80);
  await expect(page.locator('#vswitch')).toBeInViewport();
});

test('with a mouse too, the panel folds with the mixer chosen', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await openApp(page);
  await bottomTab(page, 'mixer');
  await page.locator('#b-min').click();
  await expect.poll(async () => (await box(page, '#bottom')).height).toBeLessThan(60);
});

test('a big tablet lying down keeps its columns', async ({ page }) => {
  await page.setViewportSize({ width: 1366, height: 1024 });
  await openApp(page);
  await expect(page.locator('#left')).toBeVisible();
  await expect(page.locator('#right')).toBeVisible();
});
