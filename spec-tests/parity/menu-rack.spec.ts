import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp, state } from '../../web/tests/support';
import { expectFresh, openTwice, rowsOf, walk } from '../../web/tests/menu-rows';

// Step 6 of plan/web-menus: the menu of a row of the rack is the one of the plan rack-row (order, names, the row of Fill steps, the colon-free names), opened by a real right click, by
// Shift+F10 and the menu key; and every action it had before is still in it.
const song = `composition "band" { ample 4  tempo 120  master-seed 3 }

midi-clip riff at 1 for 4 {
  notes 1:0:1:45:96 2:0:1:41:96 3:0:1:48:96 4:0:1:43:96
}

synth bass at 1 for 4 {
  from riff.notes -> notes
}

drums beat at 1 for 4 {
  pattern kick:x...x...x...x... snare:....x.......x...
}

mixer console {
  inputs 4
  from bass.audio -> audio1
  from beat.audio -> audio2
}

master out {
  from console.audio -> audio
}
`;
freshServer({ song });

const songText = async () => (await api('/api/doc?path=song.amplet')).text as string;
const name = (page: Page, row: string) => page.locator(`#nectar-rack .rack-row[data-row="${row}"] .rack-name`);
const menu = (page: Page) => page.locator('#menu');

test.beforeEach(async ({ page }) => {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song } });
  await page.addInitScript(() => localStorage.setItem('ample.workflow', JSON.stringify('nectar')));
  await openApp(page, { reset: false });
  await expect.poll(async () => (await state(page)).text).toBe(song);
  await expect(name(page, 'beat/kick')).toBeVisible();
  // the browser's own menu must not appear on a row: the event is looked at after the page has handled it
  await page.evaluate(() => { (window as any).__ctx = []; addEventListener('contextmenu', (e) => (window as any).__ctx.push(e), true); });
});

test('a right click on a drum voice opens the menu of the plan: Open, the row Fill steps, Show in Source, Delete', async ({ page }) => {
  await name(page, 'beat/kick').click({ button: 'right' });
  await expect(menu(page)).toBeVisible();
  expect(await page.evaluate(() => (window as any).__ctx.every((e: Event) => e.defaultPrevented))).toBe(true);
  expect(await rowsOf(page)).toEqual(['Open', '-', 'Fill steps: Every 2 steps Every 4 steps Every 8 steps', '-', 'Show in Source', '-', 'Delete']);
  // a step of the row is a button of the row, and it does its work: every second step of the kick
  await menu(page).getByRole('menuitem', { name: 'Every 2 steps' }).click();
  await expect.poll(songText).toContain('kick:x.x.x.x.x.x.x.x.');
});

test('the menu opens twice the same, also after it was closed with a submenu open, and the arrow keys walk it', async ({ page }) => {
  const open = () => name(page, 'bass/bass').click({ button: 'right' });
  await openTwice(page, open);
  const rows = (await rowsOf(page)).filter((r) => r !== '(find)');   // a long menu has a field to search in
  expect(rows[0]).toBe('Open');
  expect(rows).toContain('Delete');
  expect(rows.some((r) => r.startsWith('Mixer strip > Strip 1 (now)'))).toBe(true);
  const seen = await walk(page, 3);
  expect(seen[0]).toBe('Open');
  expect(seen.every((s) => s.length > 0)).toBe(true);
  await page.keyboard.press('Escape');
  await expect(menu(page)).toBeHidden();
});

test('Shift+F10 and the menu key open the menu of the row that has the focus, and Escape gives the focus back', async ({ page }) => {
  await name(page, 'beat/snare').focus();
  await page.keyboard.press('Shift+F10');
  await expectFresh(page);
  await expect(menu(page).locator('[role=menuitem]').first()).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(name(page, 'beat/snare')).toBeFocused();
  await page.keyboard.press('ContextMenu');
  await expect(menu(page)).toBeVisible();
  await page.keyboard.press('Escape');
});

test('a synth row: Mixer strip is a list of the strips of its mixer, and a choice moves the sound to that strip', async ({ page }) => {
  await name(page, 'bass/bass').click({ button: 'right' });
  const strips = menu(page).locator('.sub', { hasText: 'Mixer strip' });
  await strips.hover();
  await expect(strips.getByText('Strip 1 (now)')).toBeVisible();
  await strips.getByText(/^Strip 3/).click();
  await expect.poll(songText).toMatch(/from bass\.audio -> audio3/);
});

test('Delete in the menu of a drum voice takes the voice out of the song, and Open is not grey', async ({ page }) => {
  await name(page, 'beat/kick').click({ button: 'right' });
  await expect(menu(page).getByRole('menuitem', { name: 'Open' })).not.toHaveAttribute('aria-disabled', 'true');
  await menu(page).getByText('Delete', { exact: true }).click();
  await expect.poll(songText).not.toContain('kick:');
});
