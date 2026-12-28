// Helpers of the specs of the menus of the views (steps 6 to 13 of plan/web-menus): the rows of the open menu as text, and a walk with the arrow keys.
import { expect, type Page } from '@playwright/test';

/** The rows of the open menu, top level, in order: a line is "-", a caption its text, an icon row "Label: button button", a submenu "Name >". The keys beside a name are left out. */
export const rowsOf = (page: Page) => page.locator('#menu').evaluate((menu) => [...menu.children].flatMap((node) => {
  const el = node as HTMLElement;
  const own = (x: Element) => {
    const c = x.cloneNode(true) as HTMLElement;
    c.querySelectorAll('.menu-hint, .flyout').forEach((n) => n.remove());
    return (c.textContent ?? '').replace('›', '').trim();
  };
  if (el.matches('.menu-search')) return ['(find)'];
  if (el.tagName === 'HR') return ['-'];
  if (el.matches('.hd')) return [el.textContent!.trim()];
  if (el.matches('.menu-iconrow')) return [`${el.getAttribute('aria-label')}: ${[...el.querySelectorAll('button')].map((b) => b.getAttribute('aria-label')).join(' ')}`];
  if (el.matches('.sub')) return [`${own(el)} > ${[...el.querySelectorAll(':scope > .flyout > *')].map((n) => (n as HTMLElement).tagName === 'HR' ? '-' : own(n)).join(', ')}`];
  if (el.matches('.menu-colourpick')) return [];
  return [own(el)];
}));

/** Presses the arrow key down until the focus has been on every row once, and returns the names in the order the focus took them. */
export async function walk(page: Page, count: number) {
  const seen: string[] = [];
  for (let i = 0; i < count; i++) {
    await page.keyboard.press('ArrowDown');
    seen.push(await page.evaluate(() => {
      const now = document.activeElement as HTMLElement | null;
      return now?.getAttribute('aria-label') ?? now?.textContent?.replace('›', '').trim() ?? '';
    }));
  }
  return seen;
}

/** The menu is shown, and it is the one that was just asked for: closed inside (no submenu open, no colour picker) and with an empty field. */
export async function expectFresh(page: Page) {
  await expect(page.locator('#menu')).toBeVisible();
  await expect(page.locator('#menu .sub.open')).toHaveCount(0);
  await expect(page.locator('#menu .menu-colourpick')).toHaveCount(0);
  const field = page.locator('#menu .menu-search-field');
  if (await field.count()) await expect(field).toHaveValue('');
}

/**
 * Opens a menu twice with `open` (a real right click or key): the second time after the first was closed with a submenu open. The submenu is the first `.sub` of the menu, when it has one.
 */
export async function openTwice(page: Page, open: () => Promise<void>) {
  await open();
  await expectFresh(page);
  const sub = page.locator('#menu > .sub').first();
  if (await sub.count()) { await sub.hover(); await expect(page.locator('#menu .sub.open')).toHaveCount(1); }
  await page.keyboard.press('Escape');
  await expect(page.locator('#menu')).toBeHidden();
  await open();
  await expectFresh(page);
}

/** The row of the open menu with this name: the key beside a name ("Copy" and "Ctrl+C") is a part of its text, so an exact text match would not find it. */
export const rowNamed = (page: Page, name: string) => page.locator('#menu [role="menuitem"]')
  .filter({ hasText: new RegExp(`^${name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(?:(?:Ctrl|Shift|Alt)\\+\\S+|F\\d+)?$`) });
