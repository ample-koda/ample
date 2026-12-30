import { test, expect, type Page } from '@playwright/test';
import { api, bottomTab, freshServer, openApp } from '../../web/tests/support';

// A low board (the mixer open under it) and the strips of that mixer: the help lies over nothing, the board fits again, and the faders of a card are alike.
freshServer();
const parts = Array.from({ length: 4 }, (_, i) => `synth part-${i + 1} {\n  from riff.notes -> notes\n}`);
const song = ['composition "Low" { ample 3  tempo 120  master-seed 1 }', 'midi-clip riff at 1 for 4 {', '  notes 1:0:1:60:100', '}', ...parts,
  'eq tone {\n  from part-1.audio -> audio\n}',
  'mixer mix {', '  inputs 4', '  from tone.audio -> audio1', ...parts.slice(1).map((_, i) => `  from part-${i + 2}.audio -> audio${i + 2}`), '}',
  'master out {', '  from mix.audio -> audio', '}', ''].join('\n');

test.beforeEach(async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  const now = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text: song, baseVersion: now.version } });
  await openApp(page, { reset: false });
  await expect(page.locator('#cv .node').first()).toBeVisible();
});

/** The blocks that stick out of the board, and whether the help lies over a block or over the map. */
const board = (page: Page) => page.evaluate(() => {
  const box = (e: Element) => e.getBoundingClientRect(), c = box(document.querySelector('#cv')!), hint = document.querySelector('#hint') as HTMLElement;
  const nodes = [...document.querySelectorAll('#cv .node')].map(box), map = document.querySelector('#mini') as HTMLElement;
  const over = (a: DOMRect, b: DOMRect) => a.right > b.left && a.left < b.right && a.bottom > b.top && a.top < b.bottom;
  const shown = getComputedStyle(hint).visibility !== 'hidden' && hint.offsetHeight > 0;
  return {
    out: nodes.filter((r) => r.top < c.top || r.bottom > c.bottom).length,
    helpOver: shown && [...nodes, ...(map.offsetHeight ? [box(map)] : [])].some((r) => over(box(hint), r)),
  };
});

test('the board fits again when the mixer takes height, and its help lies over nothing', async ({ page }) => {
  await expect.poll(async () => (await board(page)).helpOver).toBe(false);
  await bottomTab(page, 'mixer');
  await expect.poll(() => board(page)).toEqual({ out: 0, helpOver: false });
});

test('the faders of one mixer card are equally long', async ({ page }) => {
  await bottomTab(page, 'mixer');
  const heights = () => page.locator('.mixfaders').first().locator(':scope>.mixchan .mixfw').evaluateAll((all) => all.map((e) => Math.round(e.getBoundingClientRect().height)));
  await expect.poll(async () => (await heights()).length).toBe(4);
  await expect.poll(async () => new Set(await heights()).size).toBe(1);
});

test('far out a card shows its name at a size that can be read', async ({ page }) => {
  await page.evaluate(async () => {
    const { S } = await import('/app/store.js' as any), { applyView } = await import('/app/canvas.js' as any);
    S.view = { k: 0.25, x: 40, y: 80 }; applyView();
  });
  const size = () => page.locator('#cv .node .nh .t').first().evaluate((t) => parseFloat(getComputedStyle(t).fontSize) * 0.25);
  await expect.poll(size).toBeGreaterThanOrEqual(10);
});

test('the loudness of the master has its unit beside every number', async ({ page }) => {
  await bottomTab(page, 'mixer');
  const units = () => page.locator('.mixlufs output').evaluateAll((all) => all.map((e) => getComputedStyle(e, '::after').content));
  await expect.poll(units).toEqual(['" LUFS"', '" LUFS"', '" dB"']);
});
