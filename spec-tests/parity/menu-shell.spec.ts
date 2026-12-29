import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';
import { did, openMenu } from '../../web/tests/menus';

// The rows of the right-click menus (web/lib/menu-shell.mjs): icon rows, the colour row, captions, the info text, the roles, the grey rule. Old item shapes keep working.
freshServer();

test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

const rackRow = ['Open', 'Hear it', { label: 'Mute', checked: true }, 'Duplicate', 'Piano roll', 'Rename...', { colour: { now: '#336699', own: false } },
  'Show in the text', 'Board', 'Help for synth', 'Delete'];

test('a menu with a plan has its icon row, its colour row and its names, and the rows run once', async ({ page }) => {
  await openMenu(page, rackRow as any, { plan: 'rack-row' });
  const menu = page.locator('#menu');
  await expect(menu).toHaveAttribute('role', 'menu');
  const group = menu.locator('.menu-iconrow').first();
  await expect(group).toHaveAttribute('role', 'group');
  await expect(group.getByRole('menuitem', { name: 'Play on its own' })).toBeVisible();
  await expect(group.getByRole('menuitemcheckbox', { name: 'Mute' })).toHaveAttribute('aria-checked', 'true');
  await expect(group.getByRole('menuitem', { name: 'Duplicate' })).toBeVisible();
  const names = await menu.locator(':scope > div[role=menuitem], :scope > hr').evaluateAll((rows) =>
    rows.map((r) => (r.tagName === 'HR' ? '-' : (r.firstChild?.textContent || r.textContent || '').trim())));
  expect(names.slice(0, 3)).toEqual(['Open', 'Piano roll', '-']);
  await expect(menu.getByText('Rename…', { exact: true })).toBeVisible();
  await expect(menu.getByText('Rename...', { exact: true })).toHaveCount(0);
  await group.getByRole('menuitem', { name: 'Duplicate' }).click();
  expect(await did(page)).toEqual(['Duplicate']);
  await expect(menu).toBeHidden();
});

test('the colour row has a sample that opens the picker under its row, and a reset that is grey while the colour is the one of its kind', async ({ page }) => {
  await openMenu(page, rackRow as any, { plan: 'rack-row' });
  const colour = page.locator('#menu .menu-iconrow[aria-label="Colour"]');
  await expect(colour.getByRole('menuitem', { name: 'Reset colour' })).toHaveAttribute('aria-disabled', 'true');
  await colour.getByRole('menuitem', { name: 'Colour…' }).click();
  const input = page.locator('#menu .menu-colourpick input[type=color]');
  await expect(input).toBeVisible();
  await expect(input).toHaveValue('#336699');
  await input.fill('#aa5500');
  await expect(page.locator('#menu')).toBeHidden();
  expect(await did(page)).toEqual(['colour:#aa5500']);
  await openMenu(page, [{ colour: { now: '#336699', own: true } }, 'Open'], { plan: 'rack-row' });
  await page.locator('#menu .menu-iconrow[aria-label="Colour"]').getByRole('menuitem', { name: 'Reset colour' }).click();
  expect(await did(page)).toEqual(['colour:null']);
});

test('the info text of a row is its tooltip and its description, and a grey row keeps its reason and the focus', async ({ page }) => {
  await openMenu(page, ['Open', { label: 'Rename...', disabled: true, reason: 'The song is locked' }, 'Delete'], { plan: 'rack-row' });
  const open = page.locator('#menu').getByRole('menuitem', { name: /^Open/ });
  await expect(open).toHaveAttribute('title', 'Opens its editor');
  const description = await open.evaluate((n) => document.getElementById(n.getAttribute('aria-describedby')!)?.textContent);
  expect(description).toBe('Opens its editor');
  const grey = page.locator('#menu').getByRole('menuitem', { name: /^Rename/ });
  await expect(grey).toHaveAttribute('aria-disabled', 'true');
  await expect(grey).toHaveAttribute('title', 'The song is locked');
  await grey.focus();
  await expect(grey).toBeFocused();
  await grey.click({ force: true });
  expect(await did(page)).toEqual([]);
  await expect(page.locator('#menu')).toBeVisible();
});

test('in a read-only song a row that changes the song is grey, and one that does not is not', async ({ page }) => {
  await openMenu(page, ['Open', { label: 'Delete', edits: true } as any], { plan: 'rack-row', readOnly: true });
  await expect(page.locator('#menu').getByRole('menuitem', { name: /^Delete/ })).toHaveAttribute('aria-disabled', 'true');
  await expect(page.locator('#menu').getByRole('menuitem', { name: /^Open/ })).not.toHaveAttribute('aria-disabled', 'true');
});

test('a caption is no row to choose, and a name with its keys puts the keys beside it', async ({ page }) => {
  await openMenu(page, [{ head: 'Volume: 3 dB' }, 'Type value...', 'Show in the song text'], { plan: 'control' });
  await expect(page.locator('#menu .hd')).toHaveText('Volume: 3 dB');
  await expect(page.locator('#menu').getByRole('menuitem')).toHaveCount(2);
  await openMenu(page, ['Rename (F2)', 'Open'], { plan: 'rack-row' });
  await expect(page.locator('#menu .menu-hint')).toHaveText('F2');
});

test('an old menu keeps its items as they are: its names, its icons, its hints and its heads', async ({ page }) => {
  await openMenu(page, [{ head: 'Synth' }, { label: 'Rename...', hint: 'F2' }, '-', { label: 'More', children: ['Inside one', 'Inside two'] }]);
  const menu = page.locator('#menu');
  await expect(menu.locator('.hd')).toHaveText('Synth');
  await expect(menu.getByText('Rename...')).toBeVisible();
  await expect(menu.locator('.menu-hint')).toHaveText('F2');
  await expect(menu.locator('.menu-item-with-icon > svg.menu-icon').first()).toBeVisible();
  const sub = menu.locator('.sub');
  await expect(sub).toHaveAttribute('aria-haspopup', 'menu');
  await expect(sub).toHaveAttribute('aria-expanded', 'false');
  await sub.click();
  await expect(sub).toHaveAttribute('aria-expanded', 'true');
  await sub.getByText('Inside two').click();
  expect(await did(page)).toEqual(['Inside two']);
});

test('a submenu of one item is that item with a name that says enough on its own', async ({ page }) => {
  await openMenu(page, ['Open', 'Show in the text', 'Delete'], { plan: 'rack-row' });
  await expect(page.locator('#menu').getByText('Show in Source', { exact: true })).toBeVisible();
  await expect(page.locator('#menu .sub')).toHaveCount(0);
});
