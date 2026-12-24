// A project template goes into the song through its window: the rules are the shared ones of docs/song-edits.md, here the page asks its questions and sends one edit.
import { expect, test, type Page } from '@playwright/test';
import { api, openApp, state } from '../../web/tests/support';

const SONG = `composition "templates" { ample 3  tempo 120  master-seed 1 }

drums beat at 1 for 4 {
  pattern kick:x...x...x...x...
}

mixer mix {
  from beat.audio -> audio1
}

master out {
  from mix.audio -> audio
}
`;
const SOURCE = `drums beat at 5 for 4 {
  pattern snare:....x...
  swing {{swing}}
}

volume swell{{use}} {
  gain auto(5:-8, 7:-3)
  from beat.audio -> audio
}

master out {
  from swell.audio -> audio
}`;
const TEMPLATE = {
  format: 1, id: 'answer', name: 'Answer', say: '', tags: [], source: SOURCE,
  settings: [{ name: 'swing', label: 'Swing', default: 10 }, { name: 'use', label: 'Swell', kind: 'switch', off: ' disabled', default: '' }],
};

const text = async (page: Page) => (await state(page)).text as string;
const card = (page: Page) => page.locator('#tpl-list .tpl-card', { hasText: 'Answer' });

test.beforeEach(async ({ page }) => {
  await openApp(page);
  const { version } = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text: SONG, baseVersion: version } });
  await api('/api/file', { method: 'PUT', body: { path: 'templates/answer.json', text: JSON.stringify(TEMPLATE) } });
  await openApp(page, { reset: false });
  await expect.poll(() => text(page)).toBe(SONG);
  if (!(await page.locator('#pane-tpl').isVisible())) await page.locator('#ltabs button[data-l="tpl"]').click();
  await page.locator('#pane-tpl .tpl-source button[data-source="project"]').click();
  await expect(card(page)).toBeVisible();
});

async function insert(page: Page, bar: string, answer: string) {
  await card(page).dblclick();
  const win = page.locator('dialog.ample-win');
  await expect(win.locator('input[aria-label="Starts at bar"]')).toHaveValue('5');
  await win.locator('input[aria-label="Starts at bar"]').fill(bar);
  await win.locator('input[aria-label="Swing"]').fill('30');
  await win.locator('input[aria-label="Swell"]').uncheck();
  await win.getByRole('button', { name: 'Add to song' }).click();
  await page.locator('#dlg').getByRole('button', { name: answer }).click();
}

test('a template with a master is linked to the master of the song, as one undo step, and its blocks are chosen', async ({ page }) => {
  await insert(page, '9', 'Link to the master of the song');
  await expect.poll(() => text(page)).toContain('from swell.audio -> audio2');
  const made = await text(page);
  expect(made).toContain('drums beat-2 at 9 for 4 {\n  pattern snare:....x...\n  swing 30\n}');
  expect(made).toContain('volume swell disabled {\n  gain auto(9:-8, 11:-3)\n  from beat-2.audio -> audio\n}');
  expect(made.match(/^master /gm)).toHaveLength(1);
  const { diagnostics } = await api('/api/doc?path=song.amplet');
  expect(diagnostics.filter((d: { severity: string }) => /error/i.test(String(d.severity)))).toEqual([]);
  await expect.poll(async () => (await state(page)).sel.sort()).toEqual(['beat-2', 'swell']);
  await page.keyboard.press('Control+z');
  await expect.poll(() => text(page)).toBe(SONG);
});

test('a template that starts at bar 5 lands at the bar that is asked, and linking its master is the answer that is proposed', async ({ page }) => {
  await card(page).dblclick();
  const win = page.locator('dialog.ample-win');
  await win.locator('input[aria-label="Starts at bar"]').fill('1');
  await win.getByRole('button', { name: 'Add to song' }).click();
  await expect(page.locator('#dlg button.primary')).toHaveText('Link to the master of the song');
  await expect(page.locator('#dlg button.primary')).toBeFocused();
  await page.keyboard.press('Enter');
  await expect.poll(() => text(page)).toContain('drums beat-2 at 1 for 4 {');
  const made = await text(page);
  expect(made).toContain('volume swell {\n  gain auto(1:-8, 3:-3)');
  expect(made.match(/^master /gm)).toHaveLength(1);
});

test('the master of a template comes in too when that is asked', async ({ page }) => {
  await insert(page, '5', 'Add its own master');
  await expect.poll(() => text(page)).toContain('master out-2 {\n  from swell.audio -> audio\n}');
  expect(await text(page)).toContain('drums beat-2 at 5 for 4 {');
});

test('Cancel on the question of the master leaves the song and the window as they are', async ({ page }) => {
  await insert(page, '9', 'Cancel');
  await expect(page.locator('dialog.ample-win input[aria-label="Starts at bar"]')).toHaveValue('9');
  expect(await text(page)).toBe(SONG);
});

test('a card that is dragged shows the names its blocks will get', async ({ page }) => {
  const from = (await card(page).boundingBox())!, board = (await page.locator('#cv').boundingBox())!;
  await page.mouse.move(from.x + 30, from.y + 20);
  await page.mouse.down();
  await page.mouse.move(board.x + board.width / 2, board.y + board.height / 2, { steps: 6 });
  await expect(page.locator('.tpl-drag-block span')).toHaveText(['beat-2', 'swell', 'out-2']);
  await page.keyboard.press('Escape');
  await page.mouse.up();
  await expect(page.locator('.tpl-drag')).toHaveCount(0);
  expect(await text(page)).toBe(SONG);
});

test('listening to a template builds its source under the line of the song, with the defaults filled in', async ({ page }) => {
  const asked = page.waitForRequest((r) => r.url().endsWith('/api/build/text'));
  await card(page).getByRole('button', { name: /listen/i }).first().click();
  const { text: built } = (await asked).postDataJSON();
  expect(built).toBe(SONG.split('\n')[0] + '\n' + SOURCE.replace('{{swing}}', '10').replace('{{use}}', ''));
  expect(await text(page)).toBe(SONG);
});
