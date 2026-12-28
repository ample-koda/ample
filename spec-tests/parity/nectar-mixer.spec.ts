import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

// The mixer: the menu of a strip, its name and colour, every effect in a list, effects on the master, and the menu of a knob and a fader (issues 1, 34, 76, 77, 81).
freshServer();
type Block = { name: string; type: string; parameters: { name: string; value: string }[] };
const blocks = async () => (await api('/api/doc?path=song.amplet')).blocks as Block[];
const value = async (block: string, name: string) => (await blocks()).find((b) => b.name === block)?.parameters.find((p) => p.name === name)?.value;
const lane = (page: Page, n: number) => page.locator('#nectar-mixer .mixstrip[data-block="mix"] .mixchan').nth(n);
const menu = (page: Page) => page.locator('#menu');
test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.workflow', JSON.stringify('nectar')));
  await openApp(page, { reset: false });
  await expect(page.locator('#nectar-mixer .mixview')).toBeVisible();
});

test('a strip is renamed in its place and gets a colour from its menu', async ({ page }) => {
  await lane(page, 1).locator('.mixsrc').click({ button: 'right' });
  await menu(page).getByText('Rename…').click();
  await page.keyboard.type('low-end');
  await page.keyboard.press('Enter');
  await expect(lane(page, 1).locator('.mixsrc')).toHaveText('low-end');
  expect((await blocks()).some((b) => b.name === 'low-end')).toBe(true);
  await lane(page, 1).locator('.mixsrc').click({ button: 'right' });
  await menu(page).getByRole('menuitem', { name: 'Colour…' }).click();
  await menu(page).locator('input[type=color]').fill('#008080');
  await expect.poll(() => value('low-end', 'tint')).toMatch(/#008080/i);
  // back, for the tests after this one
  await page.locator('#btn-undo').click();
  await page.locator('#btn-undo').click();
  await expect(lane(page, 1).locator('.mixsrc')).toHaveText('bass');
});

test('a fader and a button of a strip keep the keys when the mixer is drawn again', async ({ page }) => {
  const before = (await api('/api/doc?path=song.amplet')).text as string;
  const fader = lane(page, 1).locator('.mixfader'), mute = lane(page, 1).locator('.mixmute');
  const was = Number(await fader.inputValue());
  await fader.focus();
  await page.keyboard.press('ArrowDown');
  await expect.poll(async () => Number((await value('mix', 'gains'))?.replace(/"/g, '').split(/\s+/)[1])).toBeCloseTo(was - 0.1, 5);
  await expect(fader).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect.poll(async () => Number((await value('mix', 'gains'))?.replace(/"/g, '').split(/\s+/)[1])).toBeCloseTo(was - 0.2, 5);
  await mute.focus();
  await page.keyboard.press('Enter');
  await expect(mute).toHaveAttribute('aria-pressed', 'true');
  await expect(mute).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(mute).toHaveAttribute('aria-pressed', 'false');
  // back, for the tests after this one
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: before } });
});

test('all effects: search, Enter adds, Esc closes without a change', async ({ page }) => {
  const before = (await blocks()).length;
  await lane(page, 1).getByRole('button', { name: 'mix input 2 add effect' }).click();
  await menu(page).getByText('All effects…').click();
  await page.getByLabel('Search effects').fill('phas');
  await page.keyboard.press('Escape');
  await expect(page.locator('#fxpick')).toHaveCount(0);
  expect((await blocks()).length).toBe(before);
  await lane(page, 1).getByRole('button', { name: 'mix input 2 add effect' }).click();
  await menu(page).getByText('All effects…').click();
  await page.getByLabel('Search effects').fill('phas');
  await page.keyboard.press('Enter');
  await expect(lane(page, 1).locator('.mixfxname')).toHaveText('bass-phaser');
  await page.locator('#btn-undo').click();
  await expect(lane(page, 1).locator('.mixfxchip')).toHaveCount(0);
});

test('an effect on the master stands in front of the master and one Undo takes it away', async ({ page }) => {
  const master = page.locator('#nectar-mixer .mixmasterfx');
  await master.getByRole('button', { name: /add effect$/ }).click();
  await menu(page).getByText('Compressor').click();
  await expect(master.locator('.mixfxchip')).toHaveCount(1);
  await page.locator('#btn-undo').click();
  await expect(master.locator('.mixfxchip')).toHaveCount(0);
});

test('a fader has the menu of every control, and the level of one input gets a curve that changes no sound', async ({ page }) => {
  await lane(page, 1).locator('input.mixfader').click({ button: 'right' });
  await expect(menu(page)).toContainText('Volume of bass');
  await menu(page).getByText('Create automation clip').click();
  await expect.poll(async () => String(await value('mix', 'gain2'))).toMatch(/^"?auto\(/);
  const text = String(await value('mix', 'gain2')), numbers = [...text.matchAll(/:(-?\d+(?:\.\d+)?)/g)].map((m) => Number(m[1]));
  const item = Number.parseFloat(String((await value('mix', 'gains')) ?? '0 0').replace(/"/g, '').trim().split(/\s+/)[1] ?? '0');
  expect(new Set(numbers)).toEqual(new Set([item]));   // flat, at the value of the list
  // a mixer has no line in the Playlist of the web: the curve opens in its editor, which is left as it is
  await expect(page.locator('#dlg.automation-dialog')).toHaveJSProperty('open', true);
  await page.keyboard.press('Escape');
  await expect(page.locator('#dlg')).toHaveJSProperty('open', false);
  await page.locator('#btn-undo').click();
  await expect.poll(async () => value('mix', 'gain2')).toBeUndefined();
});

test('right click on M hears the strip alone, and again everything', async ({ page }) => {
  const mute = lane(page, 1).locator('.mixmute');
  await mute.click({ button: 'right' });
  await expect(lane(page, 1).locator('.mixsolo')).toHaveAttribute('aria-pressed', 'true');
  await lane(page, 1).locator('.mixmute').click({ button: 'right' });
  await expect(lane(page, 1).locator('.mixsolo')).toHaveAttribute('aria-pressed', 'false');
});

test('F9 shows the mixer in Nectar, with a fader, a pan knob and a meter for every input (issue 82 stays good)', async ({ page }) => {
  await page.locator('body').click({ position: { x: 2, y: 2 } });
  if (!(await page.locator('.mixview').first().isVisible())) await page.keyboard.press('F9');
  await expect(page.locator('.mixview').first()).toBeVisible();
  const strip = page.locator('.mixstrip[data-block="mix"] .mixchan').first();
  await expect(strip.locator('input.mixfader')).toHaveCount(1);
  await expect(strip.locator('.mixpan')).toHaveCount(1);
  await expect(strip.locator('.mixchm')).toHaveCount(1);
});
