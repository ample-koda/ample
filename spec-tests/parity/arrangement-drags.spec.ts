import { test, expect, type Locator, type Page } from '@playwright/test';
import { bottomTab, openApp } from '../../web/tests/support';

// A ruler or a waveform follows the main button only, and stops following when the drag ends in any way: web/lib/pointer-drag.mjs.
// On Windows the menu of a right click comes when the button is let go; on Linux when it is pressed. These tests look at what the press itself did.
const player = (page: Page) => page.evaluate(() => { const s = (window as any).AMPLE_PLAYER.state(); return { playing: s.playing, take: s.take, time: s.time }; });
// the place of an element once it is drawn: the Arrangement draws itself again after a build and after a key
async function boxOf(element: Locator) {
  await expect(element).toBeVisible();
  let box: Awaited<ReturnType<Locator['boundingBox']>> = null;
  await expect.poll(async () => (box = await element.boundingBox()) !== null).toBe(true);
  return box!;
}
const stop = (page: Page) => page.evaluate(async () => (await import('/app/player.js' as string)).stop());

test.beforeEach(async ({ page }) => {
  await openApp(page);
  await bottomTab(page, 'arr');
  await page.evaluate(() => document.querySelector<HTMLElement>('#bottom')!.style.setProperty('--bh', '560px'));
  await page.keyboard.press('Control+b');
  await expect(page.locator('#btxt')).toHaveText('idle', { timeout: 40_000 });
});

async function blockWave(page: Page): Promise<Locator> {
  // the Arrangement remembers which blocks stand open, so the key opens it only when it is closed
  const open = page.locator('#arr .track.open');
  if (await open.count() === 0) {
    const clip = page.locator('#arr .bar[data-block="piano"]').first();
    await clip.focus();
    await clip.press('Control+Enter');
  }
  await expect(open).toHaveCount(1);
  const wave = open.locator('.bar-wv').first();
  await expect(wave).toBeVisible();
  return wave;
}

for (const [name, find] of [['the waveform of the song', async (page: Page) => page.locator('#tp-wave')], ['the waveform of a block', blockWave]] as const) {
  test(`the right and the middle button on ${name} start nothing`, async ({ page }) => {
    const wave = await find(page), box = await boxOf(wave);
    for (const button of ['right', 'middle'] as const) {
      await page.mouse.move(box.x + box.width * 0.4, box.y + box.height / 2);
      await page.mouse.down({ button });
      await page.mouse.move(box.x + box.width * 0.7, box.y + box.height / 2, { steps: 3 });
      await page.mouse.up({ button });
      await page.keyboard.press('Escape');
    }
    await page.waitForTimeout(600);   // a play that was asked for would have begun
    expect(await player(page)).toMatchObject({ playing: false, take: null });
  });

  test(`a move over ${name} without a button held seeks nothing`, async ({ page }) => {
    const wave = await find(page), box = await boxOf(wave);
    await page.mouse.move(box.x + box.width * 0.2, box.y + box.height / 2);
    await page.mouse.move(box.x + box.width * 0.8, box.y + box.height / 2, { steps: 5 });
    await page.waitForTimeout(400);
    expect(await player(page)).toMatchObject({ playing: false, take: null });
  });

  for (const how of ['pointercancel', 'a lost capture'] as const) {
    test(`after ${how} on ${name} a move seeks no more, and the next drag works`, async ({ page }) => {
      const wave = await find(page), box = await boxOf(wave), y = box.y + box.height / 2;
      await page.mouse.move(box.x + box.width * 0.1, y);
      await page.mouse.down();
      await expect.poll(async () => (await player(page)).playing).toBe(true);
      // the browser ends the drag while the button is still down (a scroll, a second finger, a dialog)
      if (how === 'pointercancel') await wave.evaluate((w) => w.dispatchEvent(new PointerEvent('pointercancel', { pointerId: 1, bubbles: true })));
      else await wave.evaluate((w) => w.releasePointerCapture(1));
      await page.waitForTimeout(100);
      const before = (await player(page)).time;
      await wave.evaluate((w, x) => w.dispatchEvent(new PointerEvent('pointermove', { pointerId: 1, bubbles: true, clientX: x })), box.x + box.width * 0.9);
      await page.mouse.move(box.x + box.width * 0.9, y, { steps: 3 });
      await page.waitForTimeout(500);
      const after = (await player(page)).time;
      expect(after - before, 'the place jumped with the pointer').toBeLessThan(2);
      await page.mouse.up();

      // a new drag with the main button still seeks
      await page.mouse.move(box.x + box.width * 0.5, y);
      await page.mouse.down();
      await page.mouse.move(box.x + box.width * 0.9, y, { steps: 3 });
      await expect.poll(async () => (await player(page)).time - after).toBeGreaterThan(2);
      await page.mouse.up();
      await stop(page);
    });
  }
}

test('a cancelled drag on the ruler of the Arrangement keeps the bars that were chosen', async ({ page }) => {
  const ruler = page.locator('#arr .ruler'), range = page.locator('#arr-range');
  const shown = () => range.getAttribute('style');
  // bars that an earlier test chose stay chosen: start from none, so that the drag below shows something else
  await ruler.focus();
  await page.keyboard.press('Escape');
  await expect(page.locator('#arr-preview')).toHaveCount(0);
  const was = await page.locator('#arr-range').getAttribute('style');
  const box = await boxOf(ruler);
  await page.mouse.move(box.x + 40, box.y + 8);
  await page.mouse.down();
  await page.mouse.move(box.x + 200, box.y + 8, { steps: 4 });
  expect(await shown()).not.toBe(was);   // the drag shows the bars under it
  await ruler.evaluate((r) => r.dispatchEvent(new PointerEvent('pointercancel', { pointerId: 1, bubbles: true })));
  await expect.poll(() => page.locator('#arr-range').getAttribute('style')).toBe(was);
  await page.mouse.move(box.x + 300, box.y + 8, { steps: 3 });
  await page.mouse.up();
  expect(await page.locator('#arr-range').getAttribute('style')).toBe(was);
  await expect(page.locator('#arr-preview')).toHaveCount(0);   // no bars were chosen
});

// A press on a waveform plays its take and then seeks in it. A play that was overtaken ends too, and its seek moved the take that played by then.
async function slowBlockTake(page: Page) {
  const song = page.locator('#tp-wave'), box = await boxOf(song);
  await page.mouse.click(box.x + box.width * 0.1, box.y + box.height / 2);
  await expect.poll(async () => (await player(page)).playing).toBe(true);
  const master = (await player(page)).take as string;
  await stop(page);
  // the answer for every other take comes late: the press on the block is still on its way when something else is asked
  await page.route(/\/api\/takes\/[^/?]+$/, async (route) => {
    if (!route.request().url().endsWith(encodeURIComponent(master))) await new Promise((r) => setTimeout(r, 900));
    await route.continue();
  });
  return { master, song, box };
}

test('a press on a block waveform that is overtaken by the song does not move the song', async ({ page }) => {
  const { master, box } = await slowBlockTake(page);
  const block = await blockWave(page), at = await boxOf(block);
  await page.mouse.click(at.x + at.width * 0.9, at.y + at.height / 2);   // asks for the take of the block, far in
  await page.mouse.click(box.x + box.width * 0.1, box.y + box.height / 2);   // and the song at once, near its start
  await expect.poll(async () => (await player(page)).take).toBe(master);
  const near = (await player(page)).time;
  await page.waitForTimeout(1500);   // the late answer for the block is in
  const now = await player(page);
  expect(now.take).toBe(master);
  expect(now.time - near, 'the seek of the play that was overtaken moved the song').toBeLessThan(4);
  await stop(page);
});

test('Stop while a press on a block waveform is on its way leaves nothing playing', async ({ page }) => {
  await slowBlockTake(page);
  const block = await blockWave(page), at = await boxOf(block);
  await page.mouse.click(at.x + at.width * 0.5, at.y + at.height / 2);
  await stop(page);
  await page.waitForTimeout(1500);
  expect(await player(page)).toMatchObject({ playing: false, take: null });
});

test('a press on a waveform whose take is not in the player yet plays it from that place', async ({ page }) => {
  const { master, box } = await slowBlockTake(page);
  await page.unroute(/\/api\/takes\/[^/?]+$/);
  await page.mouse.click(box.x + box.width * 0.6, box.y + box.height / 2);
  await expect.poll(async () => (await player(page)).take).toBe(master);
  const duration = await page.evaluate(() => (window as any).AMPLE_PLAYER.state().duration);
  await expect.poll(async () => (await player(page)).time / duration).toBeGreaterThan(0.4);   // the seek of this play went through
  const block = await blockWave(page), at = await boxOf(block);
  await page.mouse.click(at.x + at.width * 0.6, at.y + at.height / 2);
  await expect.poll(async () => (await player(page)).take).not.toBe(master);
  const own = await page.evaluate(() => (window as any).AMPLE_PLAYER.state().duration);
  await expect.poll(async () => (await player(page)).time / own).toBeGreaterThan(0.4);
  await stop(page);
});

// Pins: the play of a press that starts late took the take back to where the press was, after the drag had gone on (the same take, the same play)
test('a drag that goes on while its play still starts ends where the drag is, not where the press was', async ({ page }) => {
  const { master, box } = await slowBlockTake(page);
  await page.unroute(/\/api\/takes\/[^/?]+$/);
  // the sound device answers late: the take is in the player, and its play has not begun
  await page.evaluate(() => {
    const real = HTMLMediaElement.prototype.play;
    HTMLMediaElement.prototype.play = function () {
      const started = real.call(this);
      return new Promise((done, failed) => setTimeout(() => { (window as any).playAnswered = true; started.then(done, failed); }, 1500));
    };
  });
  const y = box.y + box.height / 2;
  await page.mouse.move(box.x + box.width * 0.1, y);
  await page.mouse.down();
  // the take is in the player (its sound is loaded) while the play of the press has not answered yet
  await expect.poll(async () => (await player(page)).take).toBe(master);
  const answered = () => page.evaluate(() => (window as any).playAnswered === true);
  await page.mouse.move(box.x + box.width * 0.8, y, { steps: 4 });
  expect(await answered(), 'the play answered before the drag went on: the test shows nothing').toBe(false);
  await expect.poll(answered).toBe(true);
  await page.waitForTimeout(300);
  const now = await page.evaluate(() => { const s = (window as any).AMPLE_PLAYER.state(); return s.time / s.duration; });
  expect(now, 'the play of the press took the song back').toBeGreaterThan(0.6);
  await page.mouse.up();
  await stop(page);
});
