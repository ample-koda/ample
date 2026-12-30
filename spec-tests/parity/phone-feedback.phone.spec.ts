import { test, expect, type Locator, type Page } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// A finger has no hover: a control answers while it is pressed, and shows the keyboard where it stands. Both are measured on the screen.
const picture = async (page: Page, clip: { x: number; y: number; width: number; height: number }) => (await page.screenshot({ clip, animations: 'disabled' })).toString('base64');
const difference = (page: Page, pictures: string[]) => page.evaluate(async (both) => {
  const [a, b] = await Promise.all(both.map(async (data) => {
    const image = await createImageBitmap(await (await fetch(`data:image/png;base64,${data}`)).blob());
    const pen = new OffscreenCanvas(image.width, image.height).getContext('2d')!;
    pen.drawImage(image, 0, 0);
    return pen.getImageData(0, 0, image.width, image.height).data;
  }));
  let sum = 0;
  for (let i = 0; i < a.length; i += 4) sum += Math.hypot(a[i] - b[i], a[i + 1] - b[i + 1], a[i + 2] - b[i + 2]);
  return sum / (a.length / 4);
}, pictures);

/** How much the control changes under a finger that is held on it (the press is taken off it again before it counts), and with the keyboard on it. */
async function answers(page: Page, thing: Locator) {
  await expect.poll(async () => (await thing.boundingBox()) !== null).toBe(true);
  await page.waitForTimeout(300);   // a view that was just opened still draws
  const box = (await thing.boundingBox())!;
  const clip = { x: box.x, y: box.y, width: Math.min(box.width, 120), height: Math.min(box.height, 60) };
  await page.mouse.move(1, 200);
  await thing.evaluate((e) => (document.activeElement as HTMLElement | null)?.blur());
  const rest = await picture(page, clip);
  await page.mouse.move(box.x + Math.min(box.width, 120) / 2, box.y + box.height / 2);
  const under = await picture(page, clip);
  await page.mouse.down();
  await page.waitForTimeout(150);
  const down = await picture(page, clip);
  await page.mouse.move(1, 200);
  await page.mouse.up();
  await page.keyboard.press('Shift');
  await thing.focus();
  const focused = await picture(page, clip);
  return { pressed: await difference(page, [under, down]), focus: await difference(page, [rest, focused]) };
}

for (const theme of ['metal', 'neon', 'dark']) {
  test(`the controls of a phone answer a press and show the keyboard in ${theme}`, async ({ page }) => {
    test.setTimeout(90_000);
    await page.setViewportSize({ width: 844, height: 390 });
    await page.addInitScript((t) => { localStorage.setItem('ample.theme', t); localStorage.setItem('ample.playlist.on', '1'); }, theme);
    await openApp(page);
    const weak: string[] = [];
    const look = async (names: string[]) => {
      for (const name of names) {
        const seen = await answers(page, page.locator(name).filter({ visible: true }).first());
        if (seen.pressed < 4) weak.push(`${name} pressed ${seen.pressed.toFixed(1)}`);
        if (seen.focus < 2) weak.push(`${name} focus ${seen.focus.toFixed(1)}`);
      }
    };
    await look(['#phone-nav button[data-place="mixer"]', '#btn-preview', '#h-project']);
    await page.locator('#phone-nav button[data-place="rack"]').tap();
    await look(['.rack-name', '.rack-steps .seqc', '.rack-notes']);
    await page.locator('#phone-nav button[data-place="playlist"]').tap();
    await look(['#b-playlist button:has-text("More")', '#b-playlist .pl-ms', '#b-playlist .pl-fold']);
    await page.locator('#phone-nav button[data-place="mixer"]').tap();
    await look(['.mixextra', '.mixms button']);
    expect(weak).toEqual([]);
  });
}
