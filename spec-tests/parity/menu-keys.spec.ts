import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';
import { did, NINE, openMenu } from '../../web/tests/menus';

// The keys of an open right-click menu: a field to search in from nine actions, arrows, Tab, Left and Right, typing, Escape, and the focus that goes back.
freshServer();

test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

const field = (page) => page.locator('#menu .menu-search-field');

test('a menu of nine actions has a field to search in and a short one has not', async ({ page }) => {
  await openMenu(page, NINE);
  await expect(field(page)).toBeVisible();
  await expect(field(page)).toHaveAttribute('aria-label', 'Find an action');
  await openMenu(page, NINE.slice(0, 8));
  await expect(field(page)).toHaveCount(0);
});

test('typing in a menu that the mouse opened goes into the field, the first match is chosen and Enter runs it', async ({ page }) => {
  await openMenu(page, NINE);
  await page.keyboard.type('hot');
  await expect(field(page)).toHaveValue('hot');
  await expect(page.locator('#menu .menu-found')).toHaveCount(1);
  await expect(page.locator('#menu .chosen')).toHaveText(/Hotel eight/);
  await expect(field(page)).toHaveAttribute('aria-activedescendant', /menu-found-/);
  await page.keyboard.press('Enter');
  expect(await did(page)).toEqual(['Hotel eight']);
  await expect(page.locator('#menu')).toBeHidden();
});

test('arrows move the chosen match, a word that matches nothing says so, and Escape empties the field before it closes the menu', async ({ page }) => {
  await openMenu(page, NINE);
  await page.keyboard.type('o');
  expect(await page.locator('#menu .menu-found').count()).toBeGreaterThan(2);
  const first = await page.locator('#menu .chosen').textContent();
  await page.keyboard.press('ArrowDown');
  expect(await page.locator('#menu .chosen').textContent()).not.toBe(first);
  await page.keyboard.press('ArrowUp');
  expect(await page.locator('#menu .chosen').textContent()).toBe(first);
  await page.keyboard.type('zzz');
  await expect(page.locator('#menu .menu-found')).toHaveText('No action found');
  await page.keyboard.press('Escape');
  await expect(field(page)).toHaveValue('');
  await expect(page.locator('#menu')).toBeVisible();
  await expect(page.locator('#menu .menu-found')).toHaveCount(0);
  await expect(page.locator('#menu').getByRole('menuitem', { name: 'Alpha one' })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.locator('#menu')).toBeHidden();
});

test('arrows and Tab walk the rows, Home and End go to the ends, Left and Right go along a row of buttons', async ({ page }) => {
  await openMenu(page, ['Open', 'Hear it', 'Mute', 'Duplicate', 'Piano roll', 'Rename...', 'Delete'], { plan: 'rack-row' });
  await page.keyboard.press('ArrowDown');
  await expect(page.locator('#menu [role=menuitem]:focus')).toHaveText(/Open/);
  await page.keyboard.press('Tab');
  await expect(page.getByRole('menuitem', { name: 'Play on its own' })).toBeFocused();
  await page.keyboard.press('ArrowRight');
  await expect(page.getByRole('menuitem', { name: 'Mute' })).toBeFocused();
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowRight');
  await expect(page.getByRole('menuitem', { name: 'Play on its own' })).toBeFocused();   // it goes round
  await page.keyboard.press('ArrowDown');
  await expect(page.locator('#menu [role=menuitem]:focus')).toHaveText(/Piano roll/);
  await page.keyboard.press('Shift+Tab');
  await expect(page.getByRole('menuitem', { name: 'Play on its own' })).toBeFocused();
  await page.keyboard.press('End');
  await expect(page.locator('#menu [role=menuitem]:focus')).toHaveText(/Delete/);
  await page.keyboard.press('Home');
  await expect(page.locator('#menu [role=menuitem]:focus')).toHaveText(/Open/);
  await page.keyboard.press('Escape');
  await expect(page.locator('#menu')).toBeHidden();
});

test('Right opens a list and focuses its first row, Left leaves it, Enter on a list opens it', async ({ page }) => {
  await openMenu(page, ['Open', { label: 'More', children: ['Inside one', 'Inside two'] }]);
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('ArrowDown');
  await expect(page.locator('#menu .sub:focus')).toHaveCount(1);
  await page.keyboard.press('ArrowRight');
  await expect(page.getByRole('menuitem', { name: 'Inside one' })).toBeFocused();
  await page.keyboard.press('ArrowLeft');
  await expect(page.locator('#menu .sub:focus')).toHaveCount(1);
  await expect(page.locator('#menu .sub')).toHaveAttribute('aria-expanded', 'false');
  await page.keyboard.press('Enter');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  expect(await did(page)).toEqual(['Inside two']);
});

test('a menu that opens again starts closed inside and with an empty field', async ({ page }) => {
  const items = [...NINE.slice(0, 8), { label: 'More', children: ['Inside one', 'Inside two'] }] as any;
  await openMenu(page, items);
  await page.keyboard.type('al');
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
  await expect(page.locator('#menu')).toBeHidden();
  await openMenu(page, items);
  await expect(field(page)).toHaveValue('');
  await expect(page.locator('#menu .menu-found')).toHaveCount(0);
  await expect(page.locator('#menu .sub.open')).toHaveCount(0);
  const again = await page.locator('#menu').evaluate((m) => m.textContent);
  await page.keyboard.press('Escape');
  await openMenu(page, items);
  expect(await page.locator('#menu').evaluate((m) => m.textContent)).toBe(again);
});

test('the focus goes back to where it was after Escape and after a choice, and a menu without that focus still closes', async ({ page }) => {
  await page.evaluate(() => { document.body.insertAdjacentHTML('beforeend', '<button id="t1" style="position:fixed;left:5px;top:5px">one</button>'); });
  await page.focus('#t1');
  await page.keyboard.press('Shift');   // the last thing was a key: the first row has the focus when the menu opens
  await openMenu(page, ['Open', 'Delete']);
  await expect(page.getByRole('menuitem', { name: 'Open' })).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(page.locator('#t1')).toBeFocused();
  await openMenu(page, ['Open', 'Delete']);
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('ArrowUp');
  await page.keyboard.press('Enter');
  expect(await did(page)).toEqual(['Open']);
  await expect(page.locator('#t1')).toBeFocused();
  await openMenu(page, ['Open', 'Delete']);
  await page.evaluate(() => document.getElementById('t1')!.remove());
  await page.keyboard.press('Escape');
  await expect(page.locator('#menu')).toBeHidden();
});

test('Escape closes the menu and does not reach the key map of the page when the focus is in the page', async ({ page }) => {
  await page.evaluate(() => { (window as any).__esc = 0; addEventListener('keydown', (e) => { if (e.key === 'Escape') (window as any).__esc++; }); });
  await openMenu(page, ['Open', 'Delete']);
  await page.keyboard.press('Escape');
  await expect(page.locator('#menu')).toBeHidden();
  expect(await page.evaluate(() => (window as any).__esc)).toBe(0);
});
