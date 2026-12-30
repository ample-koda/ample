import { test, expect, type Locator, type Page } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// What can be clicked shows it under the mouse. The difference is measured on the screen: a rule in a style sheet can be there and still not be seen.
const change = async (page: Page, thing: Locator) => {
  await thing.scrollIntoViewIfNeeded();
  const box = (await thing.boundingBox())!;
  const clip = { x: box.x, y: box.y, width: Math.min(box.width, 240), height: Math.min(box.height, 60) };
  const shot = async () => (await page.screenshot({ clip, animations: 'disabled' })).toString('base64');
  await page.mouse.move(1, 1);
  const rest = await shot();
  await page.mouse.move(clip.x + clip.width / 2, clip.y + clip.height / 2);
  await page.waitForTimeout(200);   // a colour that fades in
  return page.evaluate(async (pictures) => {
    const [a, b] = await Promise.all(pictures.map(async (data) => {
      const image = await createImageBitmap(await (await fetch(`data:image/png;base64,${data}`)).blob());
      const pen = new OffscreenCanvas(image.width, image.height).getContext('2d')!;
      pen.drawImage(image, 0, 0);
      return pen.getImageData(0, 0, image.width, image.height).data;
    }));
    let sum = 0;
    for (let i = 0; i < a.length; i += 4) sum += Math.hypot(a[i] - b[i], a[i + 1] - b[i + 1], a[i + 2] - b[i + 2]);
    return sum / (a.length / 4);
  }, [rest, await shot()]);
};

for (const theme of ['metal', 'neon', 'dark']) {
  test(`what can be clicked changes under the mouse in ${theme}`, async ({ page }) => {
    await page.addInitScript((t) => { localStorage.setItem('ample.theme', t); localStorage.setItem('ample.playlist.on', '1'); }, theme);
    await openApp(page);
    const weak: string[] = [];
    const look = async (names: string[]) => {
      for (const name of names) {
        const seen = await change(page, page.locator(name).filter({ visible: true }).first());
        if (seen < 6) weak.push(`${name} ${seen.toFixed(1)}`);
      }
    };
    await look(['#lib summary', '#sb-message', '#tabbar .tab.on', '#tabbar .tab-x', '#menubar .mb-item', '#btn-build']);
    await page.locator('#btabs button[data-t="playlist"]').click();
    await look(['#b-playlist .pl-clip', '#b-playlist .pl-fold', '#b-playlist .pl-label:not(.pl-corner, .tempo-lane-label)', '#b-playlist .tempo-chip']);
    await page.locator('#btabs button[data-t="mixer"]').click();
    await look(['#b-mixer .studio-knob-value']);
    expect(weak).toEqual([]);
  });
}
