import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

// What a phone shows of a view the moment it is opened: the thing that is used there is in sight, not a place to scroll from.
freshServer();
const sounds = Array.from({ length: 8 }, (_, i) => `synth part-${i + 1} {\n  from riff.notes -> notes\n}`);
const song = ['composition "Sight" { ample 3  tempo 120  master-seed 1 }', 'midi-clip riff at 1 for 4 {', '  notes 1:0:1:60:100', '}',
  'midi-clip other at 5 for 4 {', '  notes 1:0:1:64:100', '}', ...sounds, 'drums beat at 1 for 4 {', '  steps 16', '  kick x . . . x . . . x . . . x . . .', '}',
  'mixer mix {', '  inputs 9', ...sounds.map((_, i) => `  from part-${i + 1}.audio -> audio${i + 1}`), '  from beat.audio -> audio9', '}',
  'master out {', '  from mix.audio -> audio', '}', ''].join('\n');
const go = (page: Page, name: string) => page.locator('#phone-nav button', { hasText: name }).tap();
const open = async (page: Page, width: number, height: number) => {
  await page.setViewportSize({ width, height });
  const now = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text: song, baseVersion: now.version } });
  await openApp(page, { reset: false });
};

/** How many of the elements have their middle inside the box of another one. */
const inSight = (page: Page, what: string, box: string) => page.locator(what).evaluateAll((all, inside) => {
  const c = document.querySelector(inside)?.getBoundingClientRect();
  if (!c) return 0;
  return all.filter((e) => {
    const r = e.getBoundingClientRect(), x = r.x + r.width / 2, y = r.y + r.height / 2;
    return r.width > 0 && x > c.left && x < c.right && y > c.top && y < c.bottom;
  }).length;
}, box);

for (const [width, height] of [[844, 390], [667, 375], [390, 844]] as const) {
  test(`${width} by ${height}: the steps of the drums and a block are in sight`, async ({ page }) => {
    await open(page, width, height);
    await go(page, 'Rack');
    await expect.poll(() => inSight(page, '.rack-steps .seqc', '.rack-list')).toBeGreaterThanOrEqual(16);
    await go(page, width > height ? 'Blocks' : 'More');
    if (width < height) await page.getByRole('menuitem', { name: 'Blocks' }).tap();
    await expect.poll(() => inSight(page, '#cv .node', '#cv')).toBeGreaterThan(0);
    await page.setViewportSize({ width: height, height: width });
    await expect.poll(() => inSight(page, '#cv .node', '#cv')).toBeGreaterThan(0);
  });
}

test('the piano roll opens on a clip at once, and its title changes to another', async ({ page }) => {
  await open(page, 844, 390);
  await go(page, 'Piano roll');
  const pick = page.locator('dialog.mls-panel[open] select.mls-clip');
  await expect(pick).toHaveValue('riff');
  expect((await pick.boundingBox())!.width, 'the name of the clip can be read').toBeGreaterThanOrEqual(100);
  await pick.selectOption('other');
  await expect(page.locator('dialog.mls-panel[open][data-block="other"]')).toBeVisible();
  await expect(page.locator('dialog.mls-panel[open]')).toHaveCount(1);
});

test('the Playlist shows its search once it is asked for', async ({ page }) => {
  await open(page, 844, 390);
  await go(page, 'Playlist');
  await expect(page.locator('#b-playlist .pl-line').first()).toBeVisible();
  await expect(page.locator('#b-playlist .pl-find')).toHaveCount(0);
  await page.waitForTimeout(1000);   // the first draw of a song may still close a menu that is opened into it
  await page.locator('#b-playlist button', { hasText: 'More' }).tap();
  await page.locator('#menu [role="menuitem"]', { hasText: 'Find a line' }).tap();
  await expect(page.locator('#b-playlist .pl-find')).toBeVisible();
});

test('the first sight of the board stands in its middle, under its name', async ({ page }) => {
  await open(page, 844, 390);
  await go(page, 'Blocks');
  const sight = () => page.evaluate(() => {
    const c = document.querySelector('#cv')!.getBoundingClientRect(), label = document.querySelector('#crumbs')!.getBoundingClientRect();
    const seen = [...document.querySelectorAll('#cv .node')].map((n) => n.getBoundingClientRect())
      .filter((r) => r.right > c.left && r.left < c.right && r.bottom > c.top && r.top < c.bottom);
    const whole = seen.filter((r) => r.left >= c.left && r.right <= c.right && r.top >= c.top && r.bottom <= c.bottom);
    const middle = (Math.min(...whole.map((r) => r.left)) + Math.max(...whole.map((r) => r.right))) / 2;
    return { off: Math.abs(middle - (c.left + c.right) / 2) < c.width / 8, under: whole.some((r) => r.top < label.bottom && r.left < label.right) };
  });
  await expect.poll(sight).toEqual({ off: true, under: false });
});
