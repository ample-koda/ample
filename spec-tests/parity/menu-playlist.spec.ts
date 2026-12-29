import { test, expect, type Page } from '@playwright/test';
import { bottomTab, chooseMenu, dialog, freshServer, openApp, state } from '../../web/tests/support';
import { rowNamed } from '../../web/tests/menu-rows';

// Step 9 of the web menus: the menus of a line, a clip and a step of a chain of the Playlist, and of the sections in the Playlist and the Arrangement, come from the plans
// playlist-line, playlist-clip, playlist-chain and sections. Every menu is opened with a real right click or a real key. Pictures when MENU_SHOTS names a folder.
freshServer();

async function openPlaylist(page: Page) {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(page.locator('#b-playlist .pl-line').first()).toBeVisible();
}
const menu = (page: Page) => page.locator('#menu');
// the name of each row: its own text (not its keys, not what is inside a submenu); a row of buttons is the names of its buttons
const rows = (page: Page) => menu(page).evaluate((m) => [...m.children]
  .filter((c) => c.getAttribute('role') === 'menuitem' || c.classList.contains('menu-iconrow'))
  .map((c) => (c.classList.contains('menu-iconrow')
  ? [...c.querySelectorAll('.menu-ibtn')].map((b) => b.getAttribute('aria-label')).join(' ')
  : ([...c.childNodes].find((n) => n.nodeType === 3)?.textContent ?? '').replace(/\s*›$/, '').trim())));
const unplanned = (page: Page) => menu(page).evaluate((m) => (m as HTMLElement).dataset.unplanned!.split(' | ').filter(Boolean).sort());
// a picture at 1280 px and at phone width; a menu closes when the page changes size, so it is opened again for each picture
// a phone starts with the bottom panel folded: a person taps the tab to open it, so the picture does the same before it opens the menu
const unfold = async (page: Page) => {
  if (await page.locator('#bbody').isVisible()) return;
  await page.locator('#btabs button.on').first().click();
  await expect(page.locator('#bbody')).toBeVisible();
};
const shot = async (page: Page, name: string, reopen: () => Promise<unknown>) => {
  const dir = process.env.MENU_SHOTS;
  if (!dir) return;
  await page.screenshot({ path: `${dir}/${name}-1280.png` });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.waitForTimeout(400);
  await unfold(page);
  await reopen();
  await page.waitForTimeout(300);
  await page.screenshot({ path: `${dir}/${name}-phone.png` });
  await page.setViewportSize({ width: 1400, height: 900 });
  await page.waitForTimeout(400);
  await unfold(page);
  await reopen();
};
const label = (page: Page, name: string) => page.locator('#b-playlist .pl-line', { hasText: name }).locator('.pl-label');

test('a line has the menu of playlist-line: the chain first, Rename and Add effect, Routing, Delete last; Open the chain opens it', async ({ page }) => {
  await openPlaylist(page);
  await label(page, 'drums').click({ button: 'right' });
  await expect(menu(page)).toHaveAttribute('data-plan', 'playlist-line');
  const names = await rows(page);
  expect(names[0]).toBe('Open the chain');
  expect(names.indexOf('Rename…')).toBeLessThan(names.indexOf('Add effect'));
  expect(names).toContain('Route into');
  expect(names).toContain('Preview');
  expect(names.at(-1)).toBe('Delete…');
  expect(await unplanned(page)).toEqual([]);
  await shot(page, 'step9-line', () => label(page, 'drums').click({ button: 'right' }));
  await menu(page).getByText('Open the chain', { exact: true }).click();
  await expect(page.locator('#b-playlist .pl-sub').first()).toBeVisible();
  await label(page, 'drums').click({ button: 'right' });
  await expect(menu(page).getByText('Close the chain', { exact: true })).toBeVisible();
});

test('a line menu opens twice the same, the arrows walk it, and the preview mute is a preview only', async ({ page }) => {
  await openPlaylist(page);
  const before = (await state(page)).text;
  await label(page, 'drums').click({ button: 'right' });
  await menu(page).locator(':scope > .sub', { hasText: /^Route into ›/ }).hover();
  await page.keyboard.press('Escape');
  await label(page, 'bass').click({ button: 'right' });
  await expect(menu(page).locator('.sub.open')).toHaveCount(0);
  await page.keyboard.press('ArrowDown');
  await expect(page.locator('#menu :focus')).toContainText('Open the chain');
  await page.keyboard.press('Escape');
  await label(page, 'drums').click({ button: 'right' });
  await menu(page).locator(':scope > .sub', { hasText: /^Preview ›/ }).hover();
  await menu(page).getByText('Mute', { exact: true }).click();
  await expect(page.locator('#b-playlist .pl-banner')).toContainText('Preview of a mix');
  expect((await state(page)).text).toBe(before);
});

test('the menu key and Shift+F10 on a focused line label open the menu of the line', async ({ page }) => {
  await openPlaylist(page);
  await label(page, 'bass').focus();
  await page.keyboard.press('Shift+F10');
  await expect(menu(page)).toHaveAttribute('data-plan', 'playlist-line');
  await page.keyboard.press('Escape');
  await expect(label(page, 'bass')).toBeFocused();
});

test('a clip has the menu of playlist-clip, and Delete takes the clip away; Shift+F10 on the clip opens it too', async ({ page }) => {
  await openPlaylist(page);
  const clips = page.locator('#b-playlist .pl-line[data-line] .pl-clip');
  const count = await clips.count();
  const box = (await clips.first().boundingBox())!;
  await page.mouse.click(box.x + 6, box.y + 6, { button: 'right' });
  await expect(menu(page)).toHaveAttribute('data-plan', 'playlist-clip');
  const names = await rows(page);
  expect(names.indexOf('Copy')).toBeLessThan(names.indexOf('Delete'));
  expect(names.at(-1)).toBe('Delete');
  expect(names).toContain('Show in');
  expect(names).toContain('Select the block');
  expect(await unplanned(page)).toEqual([]);
  await shot(page, 'step9-clip', async () => {
    const now = (await clips.first().boundingBox())!;   // the clip is somewhere else at another width
    await page.mouse.click(now.x + 6, now.y + 6, { button: 'right' });
  });
  await page.keyboard.press('Escape');
  await clips.first().focus();
  await page.keyboard.press('Shift+F10');
  await expect(menu(page)).toHaveAttribute('data-plan', 'playlist-clip');
  // the only clip of a block is not taken out by Delete (the toast says why); a second clip of the same block is
  await rowNamed(page, 'Delete').click();
  await expect(page.locator('#toast')).toContainText('only clip of the block');
  await expect(clips).toHaveCount(count);
  await clips.first().focus();
  await page.keyboard.press('Shift+F10');
  await rowNamed(page, 'Copy').click();
  await clips.first().focus();
  await page.keyboard.press('Shift+F10');
  await rowNamed(page, 'Paste clip').click();
  await expect(clips).toHaveCount(count + 1);
  await clips.nth(1).focus();
  await page.keyboard.press('Shift+F10');
  await rowNamed(page, 'Delete').click();
  await expect(clips).toHaveCount(count);
});

test('a step of a chain has the menu of playlist-chain: Later is grey with its reason, and Delete takes the effect out again, byte for byte', async ({ page }) => {
  await openPlaylist(page);
  const before = (await state(page)).text;
  await label(page, 'drums').click({ button: 'right' });
  await chooseMenu(page, 'Add effect');
  await chooseMenu(page, /^Reverb$/);
  await expect.poll(async () => (await state(page)).text).toMatch(/reverb drums-reverb/);
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).locator('.pl-fold').click();
  const step = page.locator('#b-playlist .pl-sub[data-block="drums-reverb"] .pl-label');
  await step.click({ button: 'right' });
  await expect(menu(page)).toHaveAttribute('data-plan', 'playlist-chain');
  const names = await rows(page);
  expect(names).toContain('Bypass');
  expect(names.at(-1)).toBe('Delete');
  const later = menu(page).locator('.menu-ibtn[aria-label="Later"]');
  await expect(later).toHaveAttribute('aria-disabled', 'true');
  await expect(later).toHaveAttribute('title', /It is last before the bus/);
  await shot(page, 'step9-chain', () => step.click({ button: 'right' }));
  await rowNamed(page, 'Delete').click();
  await expect.poll(async () => (await state(page)).text).toBe(before);
});

test('sections: the ruler and a band of the Playlist and of the Arrangement give one menu of the plan sections, and it adds, renames and deletes', async ({ page }) => {
  await openPlaylist(page);
  await page.locator('#b-playlist .pl-ruler').click({ button: 'right', position: { x: 40, y: 8 } });
  await expect(menu(page)).toHaveAttribute('data-plan', 'sections');
  expect(await unplanned(page)).toEqual([]);
  await shot(page, 'step9-ruler', () => page.locator('#b-playlist .pl-ruler').click({ button: 'right', position: { x: 40, y: 8 } }));
  await menu(page).getByText(/^New section at bars/).click();
  await dialog(page, 'OK', ['Verse']);
  const band = page.locator('#b-playlist .arr-section');
  await expect(band).toContainText('Verse');
  await band.click({ button: 'right' });
  expect(await rows(page)).toEqual(expect.arrayContaining(['Rename…', 'Delete']));
  await menu(page).getByText('Rename…', { exact: true }).click();
  await dialog(page, 'OK', ['Chorus']);
  await expect(band).toContainText('Chorus');
  await bottomTab(page, 'arr');
  const armed = page.locator('#arr .arr-section');
  await expect(armed).toContainText('Chorus');
  await armed.click({ button: 'right' });
  await expect(menu(page)).toHaveAttribute('data-plan', 'sections');
  await rowNamed(page, 'Delete').click();
  await expect(armed).toHaveCount(0);
  await page.locator('#arr .ruler').click({ button: 'right', position: { x: 40, y: 8 } });
  await expect(menu(page)).toHaveAttribute('data-plan', 'sections');
});

test('a clip of the Arrangement has the menu of playlist-clip: Timing and Show in Source', async ({ page }) => {
  await openApp(page);
  await bottomTab(page, 'arr');
  await page.locator('#arr .bar').first().click({ button: 'right' });
  await expect(menu(page)).toHaveAttribute('data-plan', 'playlist-clip');
  const names = await rows(page);
  expect(names.some((n) => n.startsWith('Timing'))).toBe(true);
  expect(names).toContain('Show in Source');
});
