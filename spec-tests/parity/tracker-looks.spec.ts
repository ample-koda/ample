import { expect, Page, test } from '@playwright/test';
import { COMMANDS } from '../../web/lib/tracker-host/command-table.mjs';
import { KEY_ROWS } from '../../web/lib/tracker-host/keys.mjs';
import { becomesRow, editor, grid, inView, keys, panel, startWith, tool, trackerServer } from './tracker-support';

// The editor for everybody: by keyboard alone, on a phone, in every theme and size of text, and without movement.
trackerServer();

const sidePanel = async (page: Page, name: string) => {
  await page.keyboard.press('Escape');
  return panel(page, name);
};
/** The names in the menu that is open, also of the lists behind an item. */
// the menu writes one sign for the three dots of a title
const menuNames = (page: Page) => page.locator('#menu [role="menuitem"]').evaluateAll((items) => items.map((i) => (
  [...i.childNodes].filter((n) => n.nodeType === Node.TEXT_NODE).map((n) => n.textContent).join('').replace(/\s*(›|\(.*\))\s*$/, '').trim())))
  .then((names) => names.map((name) => name.replace(/…$/, '...')));

test('W-UI-56 every command is there for a keyboard, and no part of the editor catches the focus', async ({ page }) => {
  await startWith(page, 'plug');
  await grid(page).focus();
  await page.keyboard.press('Shift+F10');
  await expect(page.locator('#menu')).toBeVisible();
  expect(await page.evaluate(() => document.getElementById('menu')!.contains(document.activeElement))).toBe(true);
  const names = new Set(await menuNames(page)), withKeys = new Set(KEY_ROWS.filter((r: any) => r.keys[0]).map((r: any) => r.title));
  const wanted = COMMANDS.map((c: any) => c.title), missing = wanted.filter((t: string) => !names.has(t) && !withKeys.has(t));
  expect(wanted.length).toBeGreaterThanOrEqual(60);
  // what is not in this menu has a button in its panel, which Tab reaches
  const panels: string[] = await inView(page, `async (v) => {
    const said = [];
    for (const p of v.panels.values()) said.push(...[...p.element.querySelectorAll('button')].map((b) => [b.getAttribute('aria-label'), b.textContent, b.title].join('|')));
    return said;
  }`);
  // these have another way for the hands on the keys: typing in the pattern, Ctrl+F, the points of the envelope, and the boxes of a panel
  const typed = ['Set many cells', 'Type a note'], boxes: Record<string, string> = { 'Song settings': 'Song', 'Sample settings': 'Sample', 'Instrument settings': 'Instrument' };
  expect(KEY_ROWS.some((r: any) => r.title === 'Find and replace' && r.keys[0])).toBe(true);
  for (const name of new Set(Object.values(boxes))) {
    const side = await sidePanel(page, name);
    expect(await side.locator('input:not(:disabled), select:not(:disabled)').count(), name).toBeGreaterThan(3);
  }
  await expect((await sidePanel(page, 'Envelope')).getByRole('application', { name: 'Envelope' })).toHaveAttribute('tabindex', '0');
  const elsewhere = [...typed, ...Object.keys(boxes), 'Find and replace...', 'Change a point'];
  const orders = ['Orders'].flatMap((menu) => COMMANDS.filter((c: any) => c.menu === menu).map((c: any) => c.title));
  const nowhere = missing.filter((t: string) => !elsewhere.includes(t) && !orders.includes(t) && !panels.some((p) => p.toLowerCase().includes(t.replace(/\.+$/, '').toLowerCase())));
  expect(nowhere).toEqual([]);
  await grid(page).focus();
  await page.keyboard.press('Shift+F10');
  await page.keyboard.press('Escape');
  await expect(page.locator('#menu')).toBeHidden();
  await expect(grid(page)).toBeFocused();
  // the menu of the orders has the rest
  await editor(page).getByRole('listbox', { name: 'Orders' }).focus();
  await page.keyboard.press('Shift+F10');
  const inOrders = new Set(await menuNames(page));
  for (const title of orders) expect([...inOrders], title).toContain(title);
  await page.keyboard.press('Escape');
  // Ctrl+F6 goes round and comes back, one way and the other
  for (const chord of ['Control+F6', 'Control+Shift+F6']) {
    await grid(page).focus();
    const seen: string[] = [];
    for (let i = 0; i < 6; i++) {
      await page.keyboard.press(chord);
      seen.push(await page.evaluate(() => { const e = document.activeElement!; return e.getAttribute('aria-label') || e.getAttribute('role') || e.tagName; }));
      if (await grid(page).evaluate((g) => g === document.activeElement)) break;
    }
    expect(new Set(seen).size, seen.join(' > ')).toBeGreaterThanOrEqual(3);
    await expect(grid(page)).toBeFocused();
  }
  // Tab in the panel always goes on
  const side = await panel(page, 'Song');
  await side.locator('input, button, select').first().focus();
  let last = '';
  for (let i = 0; i < 12; i++) {
    await page.keyboard.press('Tab');
    const now = await page.evaluate(() => { const e = document.activeElement as HTMLElement; e.dataset.tkSeen = String(Number(e.dataset.tkSeen ?? 0) + 1); return `${e.tagName}${e.dataset.tkSeen}`; });
    expect(now.endsWith('1'), `after ${last}`).toBe(true);
    last = now;
  }
});

test.describe('on a phone', () => {
  test.use({ hasTouch: true, isMobile: true, viewport: { width: 390, height: 844 } });
  test('W-UI-58 the pads are large enough, nothing moves the page sideways, and a note goes in', async ({ page }) => {
    const file = await startWith(page, 'two', { open: false });
    await page.setViewportSize({ width: 390, height: 844 });
    await page.evaluate(async () => { await (await import('/app/tracker.js' as string)).openTracker('t'); });
    const pads = editor(page).getByRole('region', { name: 'Keys' });
    await expect(pads).toBeVisible();
    const small = await pads.locator('button:visible').evaluateAll((all) => all.map((b) => ({ name: b.getAttribute('aria-label') || b.textContent, box: b.getBoundingClientRect() }))
      .filter(({ box }) => box.width < 43.5 || box.height < 43.5).map(({ name, box }) => `${name} ${box.width}x${box.height}`));
    expect(small).toEqual([]);
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    await tool(page, 'Record').tap();
    await pads.getByRole('button', { name: 'Row down' }).tap();
    await pads.getByRole('button', { name: 'E', exact: true }).tap();
    await becomesRow(file, 1, '1 E-4 01');
    await pads.getByRole('button', { name: 'Undo' }).tap();
    await becomesRow(file, 1, undefined);
    for (const area of ['Orders', 'Values', 'Pattern']) {
      const button = editor(page).getByRole('group', { name: 'Part of the editor' }).getByRole('button', { name: area });
      await button.tap();
      await expect(button).toHaveAttribute('aria-pressed', 'true');
      expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    }
    await page.setViewportSize({ width: 700, height: 900 });
    await expect(grid(page)).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
  });
});

/** The texts of the editor that contrast too little with what lies behind them, and those that are cut. */
const troubles = (page: Page) => page.evaluate(() => {
  const paint = document.createElement('canvas').getContext('2d', { willReadFrequently: true })!;
  const rgba = (colour: string) => { paint.clearRect(0, 0, 1, 1); paint.fillStyle = colour; paint.fillRect(0, 0, 1, 1); return [...paint.getImageData(0, 0, 1, 1).data]; };
  const linear = (v: number) => (v / 255 <= 0.03928 ? v / 255 / 12.92 : ((v / 255 + 0.055) / 1.055) ** 2.4);
  const light = ([r, g, b]: number[]) => 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
  const behind = (e: Element | null) => {
    const layers: number[][] = [];
    for (let at = e; at; at = at.parentElement) { const c = rgba(getComputedStyle(at).backgroundColor); if (c[3] > 0) layers.push(c); if (c[3] === 255) break; }
    return layers.reverse().reduce((under, c) => under.map((v, i) => (c[i] * c[3] + v * (255 - c[3])) / 255), [255, 255, 255]);
  };
  const weak: string[] = [], cut: string[] = [];
  for (const e of document.querySelectorAll<HTMLElement>('.tktracker *')) {
    const text = [...e.childNodes].filter((n) => n.nodeType === Node.TEXT_NODE).map((n) => n.textContent).join('').trim();
    if (!text || !e.checkVisibility({ checkOpacity: true }) || e.closest('.sr-only, :disabled, [aria-hidden="true"]')) continue;
    const style = getComputedStyle(e), under = behind(e), [r, g, b, a] = rgba(style.color), ink = [r, g, b].map((v, i) => (v * a + under[i] * (255 - a)) / 255);
    const [low, high] = [light(ink), light(under)].sort((x, y) => x - y), ratio = (high + 0.05) / (low + 0.05);
    if (ratio < 4.5) weak.push(`${text.slice(0, 30)}: ${ratio.toFixed(2)}`);
    if (e.tagName === 'BUTTON' && style.textOverflow !== 'ellipsis' && (e.scrollWidth > e.clientWidth + 1 || e.scrollHeight > e.clientHeight + 1)) cut.push(text.slice(0, 30));
  }
  return { weak: [...new Set(weak)], cut: [...new Set(cut)] };
});

test('W-UI-59 every theme keeps the texts readable, at the smallest and the largest size, and with forced colours', async ({ page }) => {
  test.setTimeout(120_000);
  await startWith(page);
  for (const theme of ['studio-dark', 'light', 'high-contrast', 'classic']) {
    await page.evaluate(async (name) => (await import('/app/ui.js' as string)).setTheme(name), theme);
    // the pattern is a picture: it is drawn again in the colours of the theme
    await expect.poll(() => page.evaluate(() => {
      const canvas = document.querySelector<HTMLCanvasElement>('.tkcanvas')!, probe = document.createElement('canvas').getContext('2d')!;
      probe.fillStyle = getComputedStyle(canvas).getPropertyValue('--panel3').trim();
      probe.fillRect(0, 0, 1, 1);
      return [...canvas.getContext('2d')!.getImageData(canvas.width - 2, canvas.height - 2, 1, 1).data].join() === [...probe.getImageData(0, 0, 1, 1).data].join();
    }), { message: `the pattern in ${theme}` }).toBe(true);
    for (const size of [9, 24]) {
      await inView(page, `(v) => { v.fontSize(${size}); }`);
      await page.waitForTimeout(200);
      for (const name of ['Song', 'Sample', 'Instrument']) {
        await panel(page, name);
        expect(await troubles(page), `${theme}, ${size}, ${name}`).toEqual({ weak: [], cut: [] });
      }
      // a row is as high as its text, and the cursor is still in sight
      const seen = await inView<{ row: number; inside: boolean }>(page, `v => { const box = v.grid.boxOf(v.controller.grid), page = v.grid.element.getBoundingClientRect();
        return { row: box.height, inside: box.x >= 0 && box.y >= 0 && box.x + box.width <= page.width + 1 && box.y + box.height <= page.height + 1 }; }`);
      expect(seen.row).toBeGreaterThanOrEqual(size);
      expect(seen.inside).toBe(true);
    }
  }
  await page.emulateMedia({ forcedColors: 'active' });
  await grid(page).focus();
  await keys(page, 'ArrowDown');
  await expect(editor(page).locator('.tkcursor')).toBeVisible();
  const pressed = tool(page, 'Follow');
  expect(await pressed.evaluate((e) => getComputedStyle(e).outlineStyle)).toBe(await pressed.getAttribute('aria-pressed') === 'true' ? 'solid' : 'none');
});

test('W-UI-60 with less motion nothing slides', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.addInitScript(() => {
    const w = window as any, scroll = Element.prototype.scrollTo, into = Element.prototype.scrollIntoView;
    w.smooth = [];
    const look = (options: any) => { if (options?.behavior === 'smooth') w.smooth.push(new Error('smooth').stack); };
    Element.prototype.scrollTo = function (...args: any[]) { look(args[0]); return (scroll as any).apply(this, args); } as any;
    Element.prototype.scrollIntoView = function (options: any) { look(options); return into.call(this, options); };
  });
  await startWith(page, 'two');
  await page.setViewportSize({ width: 390, height: 800 });
  await keys(page, 'Tab', 'Tab', 'Tab', 'PageDown', 'Control+Home');
  await tool(page, 'Play song').click();
  await page.waitForTimeout(1500);
  await tool(page, 'Stop').click();
  expect(await page.evaluate(() => (window as any).smooth)).toEqual([]);
  const moving = await editor(page).evaluate((root) => [...root.querySelectorAll('*')].filter((e) => {
    const s = getComputedStyle(e);
    return s.transitionDuration.split(',').some((d) => parseFloat(d) > 0) || s.animationName !== 'none' || s.scrollBehavior === 'smooth';
  }).map((e) => e.className));
  expect(moving).toEqual([]);
});
