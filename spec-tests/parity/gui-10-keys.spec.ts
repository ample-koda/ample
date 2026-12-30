import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// GUI flow 10: Ctrl+Shift+P is a command palette (Ctrl+K belongs to Koda) (commands and blocks), ? and F1 show the keys, the keys come from a registry that a person's own keys can replace.
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

test('Ctrl+Shift+P opens the palette, a block can be found by name and chosen with Enter', async ({ page }) => {
  await page.keyboard.press('Control+Shift+P');
  const palette = page.locator('#cmdk');
  await expect(palette).toBeVisible();
  await page.locator('#cmdk-q').fill('drums');
  await expect(palette.locator('.cmdk-item[data-kind="block"]').first()).toContainText('drums');
  await page.keyboard.press('Enter');
  await expect(palette).toHaveCount(0);
  await expect(page.locator('#right')).toContainText('Drums');
});

test('? shows the sheet of keys with the views, and Esc closes it', async ({ page }) => {
  await page.keyboard.press('?');
  const sheet = page.locator('#keysheet');
  await expect(sheet).toBeVisible();
  await expect(sheet).toContainText('Ctrl+Shift+P');
  await expect(sheet).toContainText('F5');
  await expect(sheet).toContainText('Space');
  await page.keyboard.press('Escape');
  await expect(sheet).toHaveCount(0);
});

test('F1 shows the keys too, but ? typed in a field is only text', async ({ page }) => {
  await page.keyboard.press('F1');
  await expect(page.locator('#keysheet')).toBeVisible();
  await page.keyboard.press('Escape');
  await page.locator('#lib-q').click();
  await page.keyboard.type('?');
  await expect(page.locator('#keysheet')).toHaveCount(0);
});

test('a person\'s own keys replace the defaults', async ({ page }) => {
  await page.evaluate(async () => { const m = await import('/app/keymap.js'); m.setKeys('help.keys', ['F2']); });
  await page.keyboard.press('F2');
  await expect(page.locator('#keysheet')).toBeVisible();
  await page.keyboard.press('Escape');
  await page.keyboard.press('?');
  await expect(page.locator('#keysheet')).toHaveCount(0);   // the old key no longer does it
  await page.evaluate(async () => { const m = await import('/app/keymap.js'); m.setKeys('help.keys', null); });
});

test('F6 opens the rack of a song with only a drums block, and closes it again', async ({ page }) => {
  await page.keyboard.press('F6');
  await expect(page.locator('#rack-window .rack')).toBeVisible();
  await page.keyboard.press('F6');
  await expect(page.locator('#rack-window')).toHaveCount(0);
});

test('F6 in a song without a beat says so and offers a rack', async ({ page }) => {
  const before = await page.evaluate(async () => {
    const { applyText, S } = await import('/app/store.js');
    const text = S.doc.text;
    await applyText('project "empty" {\n  tempo 120\n}\n\nmidi-clip a at 1 for 4 {\n  notes 1:0:1:45:96\n}\n');
    return text;
  });
  await page.keyboard.press('F6');
  await expect(page.locator('#toast')).toContainText('no sequencer block');
  await expect(page.locator('#toast')).toContainText('Add a channel rack');
  await expect(page.locator('#rack-window')).toHaveCount(0);
  await page.evaluate(async (text) => { await (await import('/app/store.js')).applyText(text); }, before);   // the tests after this one use the same song
});

test('the keys sheet remaps a command, shows a conflict, keeps it per user and resets to the default', async ({ page }) => {
  await page.keyboard.press('F1');
  const row = page.locator('#keysheet .keyrow[data-command="view.mixer"]');
  await row.locator('.keychange').click();
  await page.keyboard.press('F5');   // already the playlist
  await expect(page.locator('#keysheet .keymsg')).toContainText('already used');
  await page.keyboard.press('F10');
  await expect(page.locator('#keysheet .keyrow[data-command="view.mixer"] kbd')).toHaveText('F10');
  expect(await page.evaluate(() => localStorage.getItem('ample.keymap'))).toContain('F10');
  await page.keyboard.press('Escape');
  await page.keyboard.press('F10');
  await expect(page.locator('#b-mixer')).toBeVisible();   // the new key opens the mixer
  await page.keyboard.press('F1');
  await page.locator('#keysheet .keyrow[data-command="view.mixer"] .keyreset').click();
  await expect(page.locator('#keysheet .keyrow[data-command="view.mixer"] kbd')).toHaveText('F9');
  await page.keyboard.press('Escape');
  // the palette lists the same commands with their keys
  await page.keyboard.press('Control+Shift+P');
  await expect(page.locator('#cmdk .cmdk-item', { hasText: 'Mixer' }).first()).toContainText('F9');
});

test.describe('a block chosen in the palette comes into view', () => {
  const choose = async (page: import('@playwright/test').Page, name: string) => {
    await page.keyboard.press('Control+Shift+P');
    await page.locator('#cmdk-q').fill(name);
    await page.locator('#cmdk .cmdk-item[data-kind="block"]').first().click();
    await expect(page.locator('#cmdk')).toHaveCount(0);
  };

  test('on the board: the card is in sight and the closed properties open', async ({ page }) => {
    if (await page.locator('#tg-right').getAttribute('aria-pressed') === 'true') await page.locator('#tg-right').click();
    await expect(page.locator('#tg-right')).toHaveAttribute('aria-pressed', 'false');
    const card = page.locator('#world .node[data-id="drums"]');
    const board = (await page.locator('#canvaswrap').boundingBox())!, at = (await card.boundingBox())!;
    // zoom in on the top corner that is farthest from the card (the zoom buttons lie at the bottom), until it is out of sight
    await page.mouse.move(at.x > board.x + board.width / 2 ? board.x + 40 : board.x + board.width - 40, board.y + 30);
    for (let i = 0; i < 4; i++) await page.mouse.wheel(0, -600);
    await expect(card).not.toBeInViewport();
    await choose(page, 'drums');
    await expect(card).toBeInViewport({ ratio: 0.5 });
    await expect(card).toHaveClass(/\bsel\b/);
    await expect(page.locator('#tg-right')).toHaveAttribute('aria-pressed', 'true');
    await expect(page.locator('#right')).toContainText('Drums');
  });

  test('in the source: the line of the block is shown and the source stays open', async ({ page }) => {
    await page.locator('#vs-source').click();
    await expect(page.locator('#se')).toBeVisible();
    await choose(page, 'drums');
    await expect(page.locator('#se')).toBeVisible();
    await expect.poll(() => page.evaluate(() => {
      const ta = document.querySelector<HTMLTextAreaElement>('#se-ta')!;
      return ta.value.split('\n')[ta.value.slice(0, ta.selectionStart).split('\n').length - 1];
    })).toMatch(/^\s*drums\s/);
  });
});

test.describe('a command of the board says why it can do nothing now', () => {
  const row = (page, id) => page.locator(`#cmdk .cmdk-item[data-command="${id}"]`);
  const find = async (page, id, text) => {
    await page.keyboard.press('Control+Shift+P');
    await page.locator('#cmdk-q').fill(text);
    await expect(row(page, id)).toBeVisible();
  };

  test('with nothing chosen the row is grey with its reason, and a press says it too', async ({ page }) => {
    for (const [id, text, reason] of [
      ['board-delete', 'Delete the selected block or link', 'Choose a block or a link first.'],
      ['board-delete-links', 'Delete the selected blocks and', 'Choose a block first.'],
      ['board-ungroup', 'Ungroup', 'Choose a group first.'],
      ['board-up', 'Out of the group', 'You are not inside a group.'],
    ]) {
      await find(page, id, text);
      await expect(row(page, id)).toHaveAttribute('aria-disabled', 'true');
      await expect(row(page, id)).toContainText(reason);
      await row(page, id).click({ force: true });   // a grey row can still be pressed
      await expect(page.locator('#toast')).toContainText(reason);
    }
    await find(page, 'deselect', 'Deselect');
    await row(page, 'deselect').click();
    await expect(page.locator('#toast')).toContainText('Nothing is selected.');
  });

  test('a chosen link goes with Delete of the palette', async ({ page }) => {
    const links = page.locator('#links .hit');
    const before = await links.count();
    await links.first().dispatchEvent('click');   // the middle of the box of a curve is not on the curve
    await find(page, 'board-delete', 'Delete the selected block or link');
    await expect(row(page, 'board-delete')).toHaveAttribute('aria-disabled', 'false');
    await row(page, 'board-delete').click();
    await expect(page.locator('#toast')).toContainText('Link removed');
    await expect(links).toHaveCount(before - 1);
  });
});

test('a view chosen in the palette is shown, also when it was open; its key folds it away', async ({ page }) => {
  const choose = async (text) => {
    await page.keyboard.press('Control+Shift+P');
    await page.locator('#cmdk-q').fill(text);
    await page.keyboard.press('Enter');
    await expect(page.locator('#cmdk')).toHaveCount(0);
  };
  const bottom = page.locator('#bottom');
  for (const [name, tab] of [['playlist', 'arr'], ['mixer', 'mixer']]) {
    await choose(name);
    await expect(page.locator(`#btabs button[data-t="${tab}"]`)).toHaveClass(/on/);
    await expect(bottom).not.toHaveClass(/min/);
    await choose(name);
    await expect(bottom).not.toHaveClass(/min/);
  }
  await page.keyboard.press('F9');
  await expect(bottom).toHaveClass(/min/);
  for (let i = 0; i < 2; i++) {   // the menu shows it too, also the second time
    await page.locator('#menubar [data-menu="view"]').click();
    await page.getByRole('menuitem', { name: /^Playlist/ }).first().click();
    await expect(bottom).not.toHaveClass(/min/);
  }
});

test('"rack" and Enter open the channel rack, also of a song with only a drums block', async ({ page }) => {
  await page.keyboard.press('Control+Shift+P');
  await page.locator('#cmdk-q').fill('rack');
  await expect(page.locator('#cmdk .cmdk-item.on')).toContainText('Channel rack');
  await page.keyboard.press('Enter');
  await expect(page.locator('#rack-window .rack')).toBeVisible();
});
