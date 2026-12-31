import { expect, test, type Page } from '@playwright/test';
import { freshServerPerTest, openApp, state } from '../../web/tests/support';

// The bars of a clip in which nothing gives it notes are veiled: the data is NoteGaps (spec-tests/clip-placements/note-gaps.json), here is what a person sees.
const SONG = 'composition "gaps" { ample 4  tempo 120  master-seed 3 }\n\nmidi-clip riff at 1 for 2, 5 for 4 {\n'
  + '  notes 1:0:2:45:96 1:2:2:52:96 2:0:2:47:96 2:2:6:55:96 3:0:4:50:96 5:0:2:45:96 6:0:2:48:96 7:0:2:52:96 8:0:2:47:96\n}\n\n'
  + 'midi-clip hum {\n  notes 1:0:4:40:96 2:0:4:43:96 3:0:4:45:96 4:0:4:47:96\n}\n\n'
  + 'bass low at 1 for 8 as verse {\n  from riff.notes -> notes\n}\n\nsynth pad at 1 for 4, 5 for 4 {\n  from hum.notes -> notes\n}\n\n'
  + 'mixer mix {\n  inputs 2\n  from low.audio -> audio1\n  from pad.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n';
freshServerPerTest({ song: SONG });

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page, { reset: false });
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(clip(page, 'low:0')).toBeVisible();
});

const clip = (page: Page, key: string) => page.locator(`#b-playlist .pl-clip[data-key="${key}"]`);
const gap = (page: Page) => clip(page, 'low:0').locator('.pl-gap');

test('the bars without notes are veiled, hold no notes and say which block has no clip there', async ({ page }) => {
  await expect(gap(page)).toHaveCount(1);
  await expect(gap(page)).toHaveAttribute('title', 'No notes: riff has no clip here');
  const box = (await clip(page, 'low:0').boundingBox())!, veil = (await gap(page).boundingBox())!;
  expect(veil.x - box.x).toBeCloseTo(box.width / 4, 0);
  expect(veil.width).toBeCloseTo(box.width / 4, 0);
  // the pixels of the notes: something before and after the gap, nothing in it (the last note of bar 2 is written on into it)
  const drawn = await clip(page, 'low:0').locator('canvas.pl-notes').evaluate((c: HTMLCanvasElement) => [0, 1, 2, 3].map((part) => {
    const w = Math.floor(c.width / 4), data = c.getContext('2d')!.getImageData((part * w) + 1, 0, w - 2, c.height).data;
    return data.some((v, i) => i % 4 === 3 && v > 0);
  }));
  expect(drawn).toEqual([true, false, true, true]);
  await expect(clip(page, 'low:0').locator('.pl-clip-name')).toHaveText('verse');
  await expect(clip(page, 'low:0')).toHaveAttribute('aria-label', /no notes in bars 3 to 4/);
  await expect(clip(page, 'pad:0').locator('.pl-gap')).toHaveCount(0);
});

test('the empty bars go along with a drag, and a press on them is a press on the clip', async ({ page }) => {
  const veil = (await gap(page).boundingBox())!, box = (await clip(page, 'low:0').boundingBox())!, x = veil.x + (veil.width / 2), y = veil.y + (veil.height / 2);
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x + (box.width / 4), y, { steps: 6 });
  const under = (await gap(page).boundingBox())!, held = (await clip(page, 'low:0').boundingBox())!;
  expect(under.x - held.x).toBeCloseTo(veil.x - box.x, 0);
  await page.mouse.up();
  await expect.poll(async () => String((await state(page)).text)).toContain('bass low at 3 for 8 as verse');
});

test('a clip without any note keeps its own mark and gets no veil, and ample 3 has none', async ({ page }) => {
  const write = async (to: string) => {
    await page.evaluate(async (t) => { const store = '/app/store.js'; await (await import(store)).applyText(t); }, to);
    await expect.poll(async () => String((await state(page)).text)).toBe(to);
  };
  await write(SONG.replace('bass low at 1 for 8 as verse', 'bass low at 1 for 2, 3 for 2'));
  await expect(clip(page, 'low:1')).toHaveClass(/silent/);
  await expect(clip(page, 'low:1').locator('.pl-gap')).toHaveCount(0);
  await write(SONG.replace('ample 4', 'ample 3'));
  await expect(gap(page)).toHaveCount(0);
});

test('the veil can be seen in every theme and does not change the outline', async ({ page }) => {
  for (const theme of ['metal', 'neon', 'dark', 'light', 'high-contrast']) {
    await page.evaluate((name) => (globalThis as any).ampleTheme.set(name), theme);
    // the Playlist is drawn again for the theme; a clip of before has no colour any more
    await expect.poll(() => gap(page).evaluate((e) => e.isConnected && getComputedStyle(e).backgroundColor)).toBeTruthy();
    await page.evaluate(() => new Promise((done) => { requestAnimationFrame(() => requestAnimationFrame(done)); }));
    const [veil, ground] = await gap(page).evaluate((e) => {
      const paint = (colour: string) => {
        const c = document.createElement('canvas').getContext('2d', { willReadFrequently: true })!;
        c.fillStyle = colour;
        c.fillRect(0, 0, 1, 1);
        return [...c.getImageData(0, 0, 1, 1).data];
      };
      return [paint(getComputedStyle(e).backgroundColor), paint(getComputedStyle(document.documentElement).getPropertyValue('--bg').trim())];
    });
    expect(veil[3], theme).toBeCloseTo(0.72 * 255, -1);
    for (let i = 0; i < 3; i++) expect(Math.abs(veil[i] - ground[i]), theme).toBeLessThan(4);
    if (process.env.AMPLE_SHOTS) await page.screenshot({ path: `${process.env.AMPLE_SHOTS}/empty-bars-${theme}.png` });
  }
});

test('the wave of a built clip goes on over the veil', async ({ page }) => {
  // a melody has no notes to draw, so the clip shows the sound of its block; the release rings on into the gap
  const melody = SONG.replace(/notes 1:0:2:45.*\n/, 'melody "a2:4 c3:4 e3:4 g3:4 a2:4 c3:4 e3:4 g3:4"\n  bars 8\n')
    .replace('bass low', 'synth low').replace('as verse {\n', 'as verse {\n  release 3000\n');
  await page.evaluate(async (t) => { const store = '/app/store.js'; await (await import(store)).applyText(t); }, melody);
  await expect.poll(async () => String((await state(page)).text)).toBe(melody);
  await page.click('#btn-build');
  await expect(page.locator('#btxt')).toHaveText('idle');
  const wave = clip(page, 'low:0').locator('.clip-wave');
  await expect(wave).toBeAttached();
  // the marks of a built clip once made the veil a child in the flow, nothing wide
  const box = (await clip(page, 'low:0').boundingBox())!, veil = (await gap(page).boundingBox())!;
  expect(veil.x - box.x).toBeCloseTo(box.width / 4, 0);
  expect(veil.width).toBeCloseTo(box.width / 4, 0);
  expect(veil.height).toBeGreaterThan(box.height * 0.6);   // the head of the clip stays above it
  const inked = (from: number, to: number) => wave.evaluate((c: HTMLCanvasElement, [a, b]) => {
    const data = c.getContext('2d')!.getImageData(Math.floor(c.width * a), 0, Math.max(1, Math.floor(c.width * (b - a))), c.height).data;
    return data.filter((v, i) => i % 4 === 3 && v > 0).length;
  }, [from, to]);
  await expect.poll(() => inked(0, 0.25)).toBeGreaterThan(50);
  expect(await inked(0.25, 0.3)).toBeGreaterThan(5);   // what rings out is drawn in the empty bars
  // the wave and the name are painted after the veil
  const order = await clip(page, 'low:0').evaluate((b) => [...b.children].map((c) => c.classList[0]));
  expect(order.indexOf('pl-gap')).toBeLessThan(order.indexOf('clip-wave'));
  expect(order.indexOf('clip-wave')).toBeLessThan(order.indexOf('pl-clip-name'));
  if (process.env.AMPLE_SHOTS) await page.locator('#b-playlist').screenshot({ path: `${process.env.AMPLE_SHOTS}/wave.png` });
  // the same rule had flattened the grip: the edge of a built clip could not be taken hold of there
  const grip = (await clip(page, 'low:0').locator('.pl-grip').boundingBox())!;
  expect(grip.width).toBeGreaterThan(4);
  expect(box.x + box.width - (grip.x + grip.width)).toBeLessThan(3);
  const x = grip.x + (grip.width / 2), y = grip.y + (grip.height / 2);
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x - (box.width / 4), y, { steps: 6 });
  await page.mouse.up();
  await expect.poll(async () => String((await state(page)).text)).toContain('synth low at 1 for 6 as verse');
});

test('with the forced colours of the system the empty bars, the name and the outline can be seen', async ({ page }) => {
  await page.emulateMedia({ forcedColors: 'active' });
  const seen = await clip(page, 'low:0').evaluate((b) => {
    const veil = getComputedStyle(b.querySelector('.pl-gap')!), box = getComputedStyle(b);
    return { veil: veil.backgroundImage, body: box.backgroundImage, line: box.borderTopColor, ground: box.backgroundColor, width: box.borderTopWidth };
  });
  // the clip and the page have one ground there, so the empty bars are hatched
  expect(seen.veil).toContain('repeating-linear-gradient');
  expect(seen.body).toBe('none');
  expect(seen.line).not.toBe(seen.ground);
  expect(parseFloat(seen.width)).toBeGreaterThan(0);
  await expect(gap(page)).toHaveAttribute('title', 'No notes: riff has no clip here');
  if (process.env.AMPLE_SHOTS) await page.locator('#b-playlist').screenshot({ path: `${process.env.AMPLE_SHOTS}/forced.png` });
});
