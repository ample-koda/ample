import { test, expect, type Page } from '@playwright/test';
import { addTemplateBlock, bottomTab, openApp } from '../../web/tests/support';

// The themes of the web Studio: which one is shown, that a choice stays, and that what is drawn on a canvas changes with it.
const root = (page: Page) => page.locator('html');
const ready = (page: Page) => page.waitForSelector('body[data-ready="1"]');
const stored = (page: Page, value: string) => page.addInitScript((v) => {
  if (!sessionStorage.getItem('theme.set')) localStorage.setItem('ample.theme', v);
  sessionStorage.setItem('theme.set', '1');
}, value);

test('a person who never chose gets AMPLE Metal', async ({ page }) => {
  await openApp(page);
  await expect(root(page)).toHaveAttribute('data-theme', 'metal');
  await expect(root(page)).toHaveAttribute('data-native', '');
  await expect(page.locator('meta[name="theme-color"]')).toHaveAttribute('content', '#2e2a35');
});

test('the theme chosen in Options > Theme is shown at once and stays after a reload', async ({ page }) => {
  await openApp(page);
  await page.locator('#menubar [data-menu="options"]').click();
  await page.locator('#menu').getByRole('menuitem', { name: /^Theme/ }).click();
  await page.getByRole('menuitem', { name: 'AMPLE Neon' }).or(page.getByRole('menuitemcheckbox', { name: 'AMPLE Neon' })).click();
  await expect(root(page)).toHaveAttribute('data-theme', 'neon');
  await page.reload();
  await ready(page);
  await expect(root(page)).toHaveAttribute('data-theme', 'neon');
});

test('a stored Studio dark was never a choice and becomes Metal; a stored Light stays', async ({ page }) => {
  await stored(page, 'studio-dark');
  await openApp(page);
  await expect(root(page)).toHaveAttribute('data-theme', 'metal');
  await page.evaluate(() => localStorage.setItem('ample.theme', 'light'));
  await page.reload();
  await ready(page);
  await expect(root(page)).toHaveAttribute('data-theme', 'light');
  await expect(root(page)).not.toHaveAttribute('data-native', '');
});

test('Follow the system shows Light or Metal with the system, also when the system changes', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' });
  await stored(page, 'auto');
  await openApp(page);
  await expect(root(page)).toHaveAttribute('data-theme', 'light');
  await page.emulateMedia({ colorScheme: 'dark' });
  await expect(root(page)).toHaveAttribute('data-theme', 'metal');
});

test('the theme is on the page before any module has run', async ({ page }) => {
  await openApp(page);
  await page.evaluate(() => localStorage.setItem('ample.theme', 'dark'));
  await page.route('**/app/main.js*', (route) => route.abort());
  await page.reload();
  await expect(root(page)).toHaveAttribute('data-theme', 'dark');
});

// a short fingerprint of every canvas in sight that has something on it
const canvases = (page: Page) => page.evaluate(() => [...document.querySelectorAll('canvas')]
  .filter((c) => c.width && c.height && c.getClientRects().length)
  .map((c, at) => {
    const data = c.getContext('2d')!.getImageData(0, 0, c.width, c.height).data;
    let print = 0, drawn = false;
    for (let i = 0; i < data.length; i += 41) { print = (print * 31 + data[i]) | 0; drawn ||= data[i] !== 0; }
    return { name: `${at} ${c.className || c.parentElement!.className}`, print, drawn };
  }).filter((c) => c.drawn));

const unchanged = async (page: Page, before: Awaited<ReturnType<typeof canvases>>) => {
  const now = new Map((await canvases(page)).map((c) => [c.name, c.print]));
  return before.filter((c) => now.get(c.name) === c.print).map((c) => c.name);
};

test('a theme change draws every canvas again: card waves, overview, lane waves and the piano roll', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
  await addTemplateBlock(page, 'midi-clip', 'probe');
  // a clip whose notes come from another one: a redraw of the page leaves such a roll as it is, so it has to draw itself
  await addTemplateBlock(page, 'midi-clip', 'derived');
  await page.evaluate(async () => (await import('/app/store.js' as string)).edit([
    { type: 'setParameter', block: 'probe', name: 'notes', value: '1:0:1:60:100' },
    { type: 'setParameter', block: 'derived', name: 'notes', value: 'probe.notes |> shift(0bars)' }]));
  await page.click('#btn-build');
  await expect(page.locator('#btxt')).toHaveText('idle');
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(page.locator('#b-playlist .pl-line').first()).toBeVisible();
  await page.evaluate(async () => (await import('/app/pianoroll-lite.js' as string)).openPianoRollLite('derived'));
  await expect(page.locator('.mls-panel')).toBeVisible();
  await expect.poll(async () => (await canvases(page)).some((c) => c.name.includes('mls-grid'))).toBe(true);
  await page.waitForLoadState('networkidle');
  // Light from Metal keeps the size of the roll: a roll that is redrawn only because the layout moved would hide the fault
  const before = await canvases(page);
  expect(before.length).toBeGreaterThan(4);
  await page.evaluate(async () => {
    (await import('/app/ui.js' as string)).setTheme('light');
    await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
  });
  // the roll at once (a later redraw of something else must not stand in for it); the waves follow when their sound data is there
  expect((await unchanged(page, before)).filter((name) => name.includes('mls-'))).toEqual([]);
  await expect.poll(() => unchanged(page, before)).toEqual([]);
});

test('a canvas that draws itself once draws again at a theme change, and stops when it is gone', async ({ page }) => {
  await openApp(page);
  const counts = await page.evaluate(async () => {
    const ui = await import('/app/ui.js' as string);
    const canvas = document.body.appendChild(document.createElement('canvas'));
    let draws = 0;
    ui.redrawOnTheme(canvas, () => draws++);
    ui.setTheme('neon');
    const there = draws;
    canvas.remove();
    ui.setTheme('metal');
    return [there, draws];
  });
  expect(counts).toEqual([1, 1]);
});

test('in high contrast a clip of the arrangement keeps its outline', async ({ page }) => {
  await page.emulateMedia({ forcedColors: 'active' });
  await openApp(page);
  await bottomTab(page, 'arr');
  const clip = page.locator('#arr .bar').first();
  await expect(clip).toBeVisible();
  expect(await clip.evaluate((e) => parseFloat(getComputedStyle(e).borderTopWidth))).toBeGreaterThan(0);
});
