import { test, expect, Page, Locator } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

const showTab = async (page: Page) => {
  await page.locator('#phone-nav button', { hasText: 'Playlist' }).click();
  await expect(page.locator('#b-playlist .pl-line').first()).toBeVisible();
};
const text = (page: Page) => page.evaluate(() => (window as any).AMPLE_STATE.doc.text as string);
// a real finger: pointer events of the type touch, with the browser deciding between a drag and a scroll
async function drag(page: Page, from: { x: number; y: number }, dx: number) {
  const c = await page.context().newCDPSession(page);
  const at = (x: number) => [{ x, y: from.y, id: 0 }];
  await c.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: at(from.x) });
  for (let i = 1; i <= 8; i++) await c.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: at(from.x + (dx * i) / 8) });
  await c.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
}
async function longPress(page: Page, target: Locator) {
  // every edit draws the Playlist anew, so the clip is asked for until it is there
  let box: Awaited<ReturnType<Locator['boundingBox']>> = null;
  await expect.poll(async () => (box = await target.boundingBox()) !== null).toBe(true);
  const c = await page.context().newCDPSession(page);
  await c.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: box!.x + 30, y: box!.y + box!.height / 2, id: 0 }] });
  await expect(page.locator('#menu')).toBeVisible({ timeout: 3000 });
  await c.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  await page.waitForTimeout(900);   // the menu takes no click right after the press that opened it
}

// On a phone the Playlist is edited with a finger: a tap chooses a clip, a drag moves it or its end, a long press gives the menu.
freshServer();
test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
});

for (const [name, width, height] of [['portrait', 390, 844], ['landscape', 844, 390]] as const) {
  test(`playlist phone ${name}: a clip moves, gets longer, is repeated and is deleted by touch`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await showTab(page);
    const clips = page.locator('#b-playlist .pl-clip');
    const first = page.locator('#b-playlist .pl-clip[data-key="drums:0"]');
    const place = async () => (await first.getAttribute('data-place'))!.match(/@([\d.]+)\+([\d.]+)/)!.slice(1).map(Number);
    await first.tap();
    await expect(first).toHaveClass(/picked/);
    await page.waitForTimeout(600);   // the choice draws the lines and then the detail under them anew
    const [at, length] = await place();
    await page.locator('#b-playlist .pl-scroll').evaluate((e) => { e.scrollLeft = 0; });
    await expect(first).toBeVisible();
    let box = (await first.boundingBox())!;
    await drag(page, { x: box.x + 40, y: box.y + box.height / 2 }, 96);
    await expect.poll(async () => (await place())[0]).toBe(at + 4);
    await page.waitForTimeout(600);   // the moved clip is chosen and drawn again
    // the end: a strip that a finger can hit, not the eight pixels of a mouse
    await page.locator('#b-playlist .pl-scroll').evaluate((e) => { e.scrollLeft = e.scrollWidth; });
    box = (await first.boundingBox())!;
    await drag(page, { x: box.x + box.width - 18, y: box.y + box.height / 2 }, -96);
    await expect.poll(async () => (await place())[1]).toBeLessThan(length);
    await page.waitForTimeout(600);   // that redraw keeps the old scroll place: it must be over before the view is put back at bar 1
    await page.locator('#b-playlist .pl-scroll').evaluate((e) => { e.scrollLeft = 0; });
    const count = await clips.count(), before = await text(page);
    await longPress(page, first);
    await page.locator('#menu [role="menuitem"]', { hasText: /^Repeat (the pattern after it|with the same notes)/ }).tap();
    await expect(clips).toHaveCount(count + 1);
    await longPress(page, first);
    await page.locator('#menu [role="menuitem"]', { hasText: /^Delete/ }).tap();
    await expect(clips).toHaveCount(count);
    expect(await text(page)).not.toBe(before);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width + 1);
  });

  test(`playlist phone ${name}: one row of tools, eight bars in sight and readable names`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await showTab(page);
    await page.waitForTimeout(800);   // the lines are drawn again when the song arrives
    const tools = (await page.locator('#b-playlist .pl-toolbar').boundingBox())!;
    expect(tools.height).toBeLessThanOrEqual(56);
    const scroll = (await page.locator('#b-playlist .pl-scroll').boundingBox())!;
    const label = (await page.locator('#b-playlist .pl-line .pl-label').first().boundingBox())!;
    const barWidth = await page.locator('#b-playlist .pl-ruler').evaluate((e) => {
      const [a, b] = [...e.querySelectorAll('span')] as HTMLElement[];
      return (b.offsetLeft - a.offsetLeft) / (Number(b.textContent!.replace(/\D/g, '')) - Number(a.textContent!.replace(/\D/g, '')));
    });
    expect((scroll.width - label.width) / barWidth).toBeGreaterThanOrEqual(8);
    const nameEl = page.locator('#b-playlist .pl-line .pl-name').first();
    expect(Number(await nameEl.evaluate((e) => parseFloat(getComputedStyle(e).fontSize)))).toBeGreaterThanOrEqual(11);
    await page.locator('#b-playlist .pl-toolbar button', { hasText: 'More' }).tap();
    for (const tool of ['Routing: off', 'Open all', 'Close all', 'WAV']) await expect(page.locator('#menu')).toContainText(tool);
  });
}
