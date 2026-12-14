import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { node, openApp, state } from '../../web/tests/support';

test.beforeEach(async ({ page }) => { await openApp(page); });

const dir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../spec/templates');
// the palette does not offer an instrument that names a program of the computer (parameter "plugin", text): same rule as web/lib/hidden-blocks.mjs
const hidden = (t: { category?: string; parameters?: { name: string; kind: string }[] }) => t.category === 'Instruments' && (t.parameters || []).some((p) => p.name === 'plugin' && p.kind === 'text');
const specIds = () => fs.readdirSync(dir).filter((f) => f.endsWith('.json'))
  .map((f) => JSON.parse(fs.readFileSync(path.join(dir, f), 'utf8')))
  .filter((t) => !hidden(t)).map((t) => t.id as string).sort();

test('the palette lists the templates of the spec that it offers', async ({ page }) => {
  const titles = await page.locator('.tplitem').count();
  expect(titles).toBe(specIds().length);
});

test('search filters the palette', async ({ page }) => {
  await page.fill('#lib-q', 'drum');
  // Drums and Drum voice, and the blocks whose description names drums (the count grows with the templates)
  await expect(page.locator('.tplitem[data-tpl="drums"]')).toHaveCount(1);
  await expect(page.locator('.tplitem[data-tpl="drum-voice"]')).toHaveCount(1);
  expect(await page.locator('.tplitem').count()).toBeLessThan(specIds().length / 4);
  await page.fill('#lib-q', '');
  expect(await page.locator('.tplitem').count()).toBe(specIds().length);
});

test('double-click on a template adds a block with the template defaults to the source', async ({ page }) => {
  await page.fill('#lib-q', 'choir');
  await page.locator('.tplitem').first().dblclick();
  await expect.poll(async () => (await state(page)).text).toMatch(/choir choir (pinned@\S+ )?\{/);
  await expect(node(page, 'choir')).toBeVisible();
});

test('dragging a template onto the canvas places it where it was dropped', async ({ page }) => {
  await page.fill('#lib-q', 'Lyrics');
  const item = page.locator('.tplitem', { hasText: 'Timed lyrics' });
  const target = (await page.locator('#cv').boundingBox())!;
  await item.dragTo(page.locator('#cv'), { targetPosition: { x: target.width - 300, y: target.height - 150 } });
  await expect.poll(async () => (await state(page)).text).toMatch(/lyrics lyrics /);
  await expect.poll(async () => (await state(page)).text).toMatch(/layout lyrics -?\d+ -?\d+/);
});

test('the template info dialog shows its ports', async ({ page }) => {
  await page.locator('.tplitem', { hasText: 'Mixer' }).first().click({ button: 'right' });
  await page.locator('#menu div', { hasText: 'Template info' }).click();
  await expect(page.locator('#dlg-b')).toContainText('ports in:');
  await page.locator('#dlg-btns button').click();
});
