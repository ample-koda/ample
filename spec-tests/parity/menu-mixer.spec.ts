import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';
import { expectFresh, openTwice, rowsOf, walk } from '../../web/tests/menu-rows';

// Step 8 of plan/web-menus: the menu of a knob or fader (control), of a strip of the mixer (mixer-strip) and of an effect on a strip (mixer-effect, new) follow the plan, opened by a real
// right click and by the keys; every row that cannot be used says why.
freshServer();
const blocks = async () => (await api('/api/doc?path=song.amplet')).blocks as { name: string; parameters: { name: string; value: string }[] }[];
const value = async (block: string, name: string) => (await blocks()).find((b) => b.name === block)?.parameters.find((p) => p.name === name)?.value;
const lane = (page: Page, n: number) => page.locator('#b-mixer .mixstrip[data-block="mix"] .mixchan').nth(n);
const menu = (page: Page) => page.locator('#menu');
const button = (page: Page, name: string) => menu(page).getByRole('menuitem', { name, exact: true });
/** The rows of the menu, with the search field and the long list of the effects left out. */
const plan = async (page: Page) => (await rowsOf(page)).filter((r) => r !== '(find)').map((r) => (r.startsWith('Add effect >') ? 'Add effect >' : r));

test.beforeEach(async ({ page }) => {
  await openApp(page, { reset: false });
  await page.locator('#btabs button[data-t="mixer"]').click();
  await expect(page.locator('#b-mixer .mixview')).toBeVisible();
});

test('a fader: the caption, Type value, the row Copy, Paste and Reset, Create automation clip and Show in Source; Paste says why it is grey and works after Copy', async ({ page }) => {
  const fader = lane(page, 1).locator('input.mixfader');
  await fader.click({ button: 'right' });
  await expect(menu(page)).toBeVisible();
  const rows = await plan(page);
  expect(rows[0]).toMatch(/^Volume of bass: /);
  expect(rows.slice(1)).toEqual(['Type value…', 'Quick actions: Copy value Paste value Reset to default', '-', 'Create automation clip', 'MIDI Learn', '-', 'Show in Source']);
  await expect(button(page, 'Paste value')).toHaveAttribute('aria-disabled', 'true');
  await expect(button(page, 'Paste value')).toHaveAttribute('title', /Copy a value first/);
  await button(page, 'Copy value').click();
  await expect(menu(page)).toBeHidden();
  await fader.click({ button: 'right' });
  await expect(button(page, 'Paste value')).not.toHaveAttribute('aria-disabled', 'true');
  await page.keyboard.press('Escape');
});

test('a knob and a fader open their menu from the keyboard, and Escape gives the focus back', async ({ page }) => {
  const pan = lane(page, 1).locator('.mixpan svg').first();
  await pan.focus();
  await page.keyboard.press('Shift+F10');
  await expectFresh(page);
  expect((await plan(page))[0]).toMatch(/^Pan of bass: /);
  await page.keyboard.press('Escape');
  await expect(pan).toBeFocused();
  const fader = lane(page, 1).locator('input.mixfader');
  await fader.focus();
  await page.keyboard.press('ContextMenu');
  await expect(menu(page)).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(fader).toBeFocused();
});

test('a strip: Open, Mute and Solo in a row, Rename, the colour row, Add effect, Fader back, Show in Source; it opens twice and the arrows walk it', async ({ page }) => {
  const open = () => lane(page, 1).locator('.mixsrc').click({ button: 'right' });
  await openTwice(page, open);
  expect(await plan(page)).toEqual(['Open', 'Quick actions: Mute Solo', '-', 'Rename…', 'Colour: Colour… Reset colour', 'Add effect >', 'Fader back to 0 dB', '-', 'Show in Source']);
  const seen = await walk(page, 4);
  expect(seen.every((s) => s.length > 0)).toBe(true);
  await page.keyboard.press('Escape');
  // Mute is a button of the row and it mutes
  await open();
  await button(page, 'Mute').click();
  await expect(lane(page, 1).locator('.mixmute')).toHaveAttribute('aria-pressed', 'true');
  await open();
  await button(page, 'Unmute').click();
  await expect(lane(page, 1).locator('.mixmute')).toHaveAttribute('aria-pressed', 'false');
});

test('the colour row of a strip sets a colour of the song and puts the colour of its kind back', async ({ page }) => {
  const open = () => lane(page, 1).locator('.mixsrc').click({ button: 'right' });
  await open();
  await expect(button(page, 'Reset colour')).toHaveAttribute('aria-disabled', 'true');
  await button(page, 'Colour…').click();
  await menu(page).locator('input[type=color]').fill('#008080');
  await expect.poll(() => value('bass', 'tint')).toMatch(/#008080/i);
  await open();
  await expect(button(page, 'Reset colour')).not.toHaveAttribute('aria-disabled', 'true');
  await button(page, 'Reset colour').click();
  await expect.poll(() => value('bass', 'tint')).toBeUndefined();
});

test('an effect on a strip has a menu: Open, Bypass, the row Move, Show in Source, Delete; the first and the last place say why Move is grey', async ({ page }) => {
  await lane(page, 1).getByRole('button', { name: 'mix input 2 add effect' }).click();
  await menu(page).getByText('Compressor').click();
  const chip = lane(page, 1).locator('.mixfxchip');
  await expect(chip).toHaveCount(1);
  const open = () => chip.click({ button: 'right' });
  await openTwice(page, open);
  expect(await plan(page)).toEqual(['Open', 'Bypass', '-', 'Move: Earlier Later', '-', 'Show in Source', '-', 'Delete']);
  await expect(button(page, 'Earlier')).toHaveAttribute('aria-disabled', 'true');
  await expect(button(page, 'Earlier')).toHaveAttribute('title', /first effect of the chain/);
  await expect(button(page, 'Later')).toHaveAttribute('title', /last effect of the chain/);
  await button(page, 'Bypass').click();
  await expect(chip).toHaveClass(/off/);
  await open();
  await expect(button(page, 'Switch on')).toBeVisible();
  await page.keyboard.press('Escape');
  await open();
  await menu(page).getByText('Delete', { exact: true }).click();
  await expect(lane(page, 1).locator('.mixfxchip')).toHaveCount(0);
});
