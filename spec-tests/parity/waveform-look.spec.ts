import { test, expect } from '@playwright/test';
import { atRest, bottomTab, node, openApp } from '../../web/tests/support';

// the waveforms in the FL look (owner, 2026-12-14): audio clips show their sound in the arrangement and the playlist, and the song's
// waveform has a played part that follows the play position and a scrub handle
test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));   // the playlist tab is opt-in
  await openApp(page);
});

async function build(page) {
  await page.click('#btn-build');
  await expect(page.locator('#btxt')).toHaveText('idle');
  await expect(node(page, 'drums').locator('.player')).toBeVisible();
}

/** How many pixels of a canvas are not transparent. */
const inked = (page, selector: string) => page.locator(selector).first().evaluate((c: HTMLCanvasElement) => {
  const data = c.getContext('2d')!.getImageData(0, 0, c.width, c.height).data;
  let n = 0;
  for (let i = 3; i < data.length; i += 4) if (data[i] > 0) n++;
  return n;
});

test('an audio clip of the arrangement shows its waveform in the colour of its block', async ({ page }) => {
  await build(page);
  await bottomTab(page, 'arr');
  const wave = page.locator('#arr .bar[data-block="drums"] .clip-wave');
  await expect(wave.first()).toBeAttached();
  await expect.poll(() => inked(page, '#arr .bar[data-block="drums"] .clip-wave')).toBeGreaterThan(50);
  // the grips of its edges keep their place and their width
  const [bar, left, right] = await page.locator('#arr .bar[data-block="drums"]').first().evaluate((b) =>
    [b, b.querySelector('.h.l')!, b.querySelector('.h.r')!].map((e) => { const r = e.getBoundingClientRect(); return { from: r.left, to: r.right }; }));
  expect(left.to - left.from).toBeGreaterThan(3);
  expect(right.to - right.from).toBeGreaterThan(3);
  expect(left.from - bar.from).toBeLessThan(6);
  expect(bar.to - right.to).toBeLessThan(6);
  // a clip without audio (the chords) keeps its plain colour, and the drums clip gets the dark ground of its own colour
  await expect(page.locator('#arr .bar[data-block="chords"] .clip-wave')).toHaveCount(0);
  const ground = await page.locator('#arr .bar[data-block="drums"]').first().evaluate((b) => getComputedStyle(b).backgroundColor);
  expect(ground).not.toBe(await page.locator('#arr .bar[data-block="chords"]').first().evaluate((b) => getComputedStyle(b).backgroundColor));
});

test('the song waveform shows the played part up to the head and has a scrub handle', async ({ page }) => {
  await build(page);
  await bottomTab(page, 'arr');
  await expect.poll(() => inked(page, '#tp-played')).toBeGreaterThan(100);
  await expect(page.locator('#tp-head .tp-handle')).toBeAttached();
  const cut = () => page.locator('#tp-played').evaluate((c) => (c as HTMLElement).style.clipPath);
  await atRest(page.locator('#tp-wave'));   // it is drawn again when the build is in
  const box = (await page.locator('#tp-wave').boundingBox())!;
  // a press in the middle of the strip scrubs there: the played part reaches the head
  await page.mouse.click(box.x + box.width * 0.4, box.y + box.height / 2);
  await expect.poll(async () => (await page.evaluate(() => (window as any).AMPLE_PLAYER.state())).time).toBeGreaterThan(0.1);
  await expect.poll(cut).toMatch(/^inset\(0(px)? [\d.]+px 0(px)? 0(px)?\)$/);
  const transform = await page.locator('#tp-head').evaluate((h) => (h as HTMLElement).style.transform);
  const headX = Number(/translateX\(([\d.]+)px\)/.exec(transform)?.[1]);
  expect(headX).toBeGreaterThan(10);
  await page.click('#btn-stop');
});

test('an audio clip of the playlist shows its waveform', async ({ page }) => {
  await build(page);
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(page.locator('#b-playlist .pl-clip .clip-wave').first()).toBeAttached();
  await expect.poll(() => inked(page, '#b-playlist .pl-clip .clip-wave')).toBeGreaterThan(50);
});
