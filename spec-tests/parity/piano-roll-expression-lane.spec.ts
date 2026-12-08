import { test, expect, type Page } from '@playwright/test';
import { addTemplateBlock, api, freshServerPerTest, node, openApp } from '../../web/tests/support';

// The lower lane of the roll for the per-note expression marks: curve mode drawn with the mouse, the pitch lane, the range captions.
freshServerPerTest();
test.beforeEach(async ({ page }) => { await openApp(page); });

const notesOf = async (block: string) => {
  const doc = await api('/api/doc?path=song.amplet');
  const parameters = doc.blocks.find((b: { name: string }) => b.name === block)?.parameters;
  return parameters?.find((p: { name: string }) => p.name === 'notes')?.value as string;
};

async function openJam(page: Page, name: string, notes: string) {
  await addTemplateBlock(page, 'midi-clip', name);
  await page.evaluate(async ([block, value]) => { const s = await import('/app/store.js'); await s.edit([{ type: 'setParameter', block, name: 'notes', value }]); }, [name, notes]);
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await node(page, name).locator('.nh .t').click();
  await page.getByRole('button', { name: /AMPLE Jam/ }).click();
  const panel = page.locator('dialog.mls-panel');
  await expect(panel).toBeVisible();
  await expect.poll(() => panel.locator('canvas.mls-grid').evaluate((c: HTMLCanvasElement) => c.clientWidth)).toBeGreaterThan(300);
  return panel;
}

test('a curve is drawn in the lane with the mouse: click adds a point, drag moves it, double-click removes it', async ({ page }) => {
  const panel = await openJam(page, 'ec1', '1:0:2:60:96;x=20');
  await panel.locator('select.mls-lane-select').selectOption('x');
  await panel.locator('button.mls-lane-curve').click();
  const lane = panel.locator('canvas.mls-velocity');
  const box = (await lane.boundingBox())!;
  const at = (beat: number) => box.x + 48 + beat * 60;   // the key column and the zoom of the roll
  await page.mouse.move(at(1), box.y + 30);
  await page.mouse.down();
  await page.mouse.move(at(1.5), box.y + 12, { steps: 4 });
  await page.mouse.up();
  await expect.poll(() => notesOf('ec1')).toMatch(/;x=20;xcurve=auto\(0:20,\d+(\.\d+)?:\d+\)/);
  await page.mouse.dblclick(at(1.5), box.y + 12);
  await expect.poll(() => notesOf('ec1')).not.toContain('xcurve');
});

for (const width of [300, 760]) test(`the pitch lane has a curve only and shows the zoom button, the other lanes hide it at ${width} px @shots`, async ({ page }) => {
  const panel = await openJam(page, 'ec2', '1:0:2:60:96;pitchcurve=auto(0:0,0.5:120,1:-80,2:0);gain=-60 1:2:1:64:96;timbre=30');
  const select = panel.locator('select.mls-lane-select');
  await select.selectOption('pitch');
  await expect(panel.locator('button.mls-lane-zoom')).toBeVisible();
  await expect(panel.locator('button.mls-lane-curve')).toBeHidden();
  await select.selectOption('gain');
  await expect(panel.locator('button.mls-lane-zoom')).toBeHidden();
  const out = process.env.AMPLE_SHOTS_DIR;
  for (const lane of ['pitch', 'gain', 'timbre']) {
    await select.selectOption(lane);
    await page.setViewportSize({ width, height: 700 });
    // the panel takes its width from the viewport: wait until it has it before the picture
    // the panel keeps the place it had in the wide window: put it where a window of this width opens it
    await panel.evaluate((d: HTMLElement) => { d.style.left = '80px'; d.style.top = '60px'; });
    const wide = Math.max(520, Math.min(1000, width - 120));
    await expect.poll(async () => Math.round((await panel.boundingBox())!.width)).toBeLessThanOrEqual(width);
    if (width > 600) await expect.poll(async () => Math.round((await panel.boundingBox())!.width)).toBe(wide);
    if (out) await page.screenshot({ path: `${out}/web-roll-lane-${lane}-w${width}.png` });
  }
});

test('the window stays inside the viewport when the browser window shrinks @shots', async ({ page }) => {
  const panel = await openJam(page, 'ec3', '1:0:2:60:96;timbre=30');
  await page.setViewportSize({ width: 1300, height: 700 });
  await panel.evaluate((d: HTMLElement) => { d.style.left = '600px'; d.style.top = '40px'; });
  await page.setViewportSize({ width: 900, height: 600 });
  await expect.poll(async () => { const b = (await panel.boundingBox())!; return Math.round(b.x + b.width); }).toBeLessThanOrEqual(900);
  const out = process.env.AMPLE_SHOTS_DIR;
  if (out) await page.screenshot({ path: `${out}/web-roll-resize-w900.png` });
});
