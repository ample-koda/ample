import { expect, test, type Page } from '@playwright/test';
import { openApp, state } from '../../web/tests/support';

// A copy of a clip is found again by its name and place: after a Cut another clip has its number (clip.paste).
async function openPlaylist(page: Page) {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(page.locator('#b-playlist .pl-line').first()).toBeVisible();
}
const clip = (page: Page, key: string) => page.locator(`#b-playlist .pl-clip[data-key="${key}"]`);
const piano = async (page: Page) => (await state(page)).text.split('\n').find((l: string) => l.startsWith('piano piano'));

test('a paste of a copied clip repeats it', async ({ page }) => {
  await openPlaylist(page);
  await clip(page, 'piano:1').focus();
  await page.keyboard.press('Control+c');
  await page.keyboard.press('Control+v');
  await expect.poll(() => piano(page)).toContain('17 for 8');
});

test('a Cut clip comes back whole with Paste on its bar', async ({ page }) => {
  await openPlaylist(page);
  const before = (await state(page)).text;
  await clip(page, 'piano:0').focus();
  await page.keyboard.press('Control+x');
  await expect.poll(() => piano(page)).not.toContain('as verse');
  await expect(clip(page, 'piano:1')).toHaveCount(0);   // the Playlist is drawn again
  await page.locator('#b-playlist .pl-line', { hasText: 'piano' }).locator('.pl-label').focus();
  await page.keyboard.press('Control+v');   // on the line: bar 1
  await expect.poll(async () => (await state(page)).text).toBe(before);
});

test('a Cut clip is pasted on other bars, twice, with its name', async ({ page }) => {
  await openPlaylist(page);
  await clip(page, 'piano:0').focus();
  await page.keyboard.press('Control+x');
  await expect(clip(page, 'piano:1')).toHaveCount(0);
  await clip(page, 'piano:0').focus();   // the clip that is left: after it is bar 17
  await page.keyboard.press('Control+v');
  await expect.poll(() => piano(page)).toContain('17 for 8 as verse');
  await clip(page, 'piano:1').focus();
  await page.keyboard.press('Control+v');
  await expect.poll(() => piano(page)).toContain('17 for 8 as verse, 25 for 8 as verse');
});

// a clip inside a bar is found by its number only, so its paste holds only for the song it was copied from
test('a copied clip of a block with a clip inside a bar is pasted until the song is edited', async ({ page }) => {
  await openPlaylist(page);
  await page.evaluate(async () => {
    const store = await import('/app/store.js' as string);
    await store.songEdits([{ type: 'clip.layout', block: 'piano', clips: [{ clip: 0, bar: 1, beats: 30 }, { clip: 1, bar: 9, beat: 2, beats: 30 }] }]);
  });
  const fine = (await state(page)).text as string;
  expect(fine).toContain('-clips');
  await clip(page, 'piano:1').focus();   // after the last clip there is room
  await page.keyboard.press('Control+c');
  await page.keyboard.press('Control+v');
  await expect.poll(async () => (await state(page)).text).not.toBe(fine);
  const pasted = (await state(page)).text;
  await clip(page, 'piano:2').focus();   // the clip that was just pasted
  await page.keyboard.press('Control+v');   // the same copy once more
  await expect.poll(async () => (await state(page)).text).not.toBe(pasted);
  await clip(page, 'piano:0').focus();
  await page.keyboard.press('Delete');   // another edit
  await expect(page.locator('#toast')).toContainText('deleted');
  // the text changes before the Playlist is drawn: a clip that is about to go would take the focus along
  await expect(page.locator('#b-playlist .pl-clip[data-key^="piano:"]')).toHaveCount(3);
  const edited = (await state(page)).text;
  await clip(page, 'piano:0').focus();
  await page.keyboard.press('Control+v');
  await expect(page.locator('#toast')).toContainText('changed since the Copy');
  expect((await state(page)).text).toBe(edited);
});

// the copied clip begins two bars into the notes, so a wrong one shows in the bars it plays
test('a paste in front of the copied clip does not make the next paste take another clip', async ({ page }) => {
  await openPlaylist(page);
  await page.evaluate(async () => {
    const store = await import('/app/store.js' as string);
    await store.songEdits([{ type: 'clip.layout', block: 'piano', clips: [{ clip: 0, bar: 9, beat: 2, beats: 30 }, { clip: 1, bar: 18, beats: 20, skip: 8 }] }]);
  });
  await expect(clip(page, 'piano:1')).toHaveAttribute('title', /18/);   // the Playlist is drawn again
  await clip(page, 'piano:1').focus();
  await page.keyboard.press('Control+c');
  await page.locator('#b-playlist .pl-line', { hasText: 'piano' }).locator('.pl-label').focus();
  await page.keyboard.press('Control+v');   // on the line: bar 1, in front of both
  await expect(clip(page, 'piano:2')).toBeVisible();
  await expect(clip(page, 'piano:0')).toHaveAttribute('title', /bars? 1 /);
  await clip(page, 'piano:2').focus();
  await page.keyboard.press('Control+v');   // after the last one
  await expect(clip(page, 'piano:3')).toBeVisible();
  // the copied clip plays bars 11 to 15 of the notes: it and both pastes, not the bars of the clip that has its old number
  expect((await state(page)).text.match(/bars\(11\.\.=15\)/g)).toHaveLength(3);
});

test('two pastes right after each other never paste another clip', async ({ page }) => {
  await openPlaylist(page);
  await page.evaluate(async () => {
    const store = await import('/app/store.js' as string);
    await store.songEdits([{ type: 'clip.layout', block: 'piano', clips: [{ clip: 0, bar: 9, beat: 2, beats: 30 }, { clip: 1, bar: 18, beats: 20, skip: 8 }] }]);
  });
  await expect(clip(page, 'piano:1')).toHaveAttribute('title', /18/);
  const made = await page.evaluate(async () => {
    const act = await import('/app/playlist-actions.js' as string);
    const { activeDoc } = await import('/app/store.js' as string);
    const copied = { block: 'piano', index: 1, at: 18, length: 5, text: activeDoc().text, fine: true };
    return Promise.all([act.pasteClip(copied, 1, 64), act.pasteClip(copied, 30, 64)]);
  });
  expect(made).toEqual([true, false]);
  await expect(page.locator('#toast')).toContainText('changed');
  // the copied clip plays bars 11 to 15 of the notes: it and the paste that was made
  expect((await state(page)).text.match(/bars\(11\.\.=15\)/g)).toHaveLength(2);
});

for (const second of [17, 25]) {
  test(`cut, paste at 17, undo, paste at ${second}: the clip that was cut, with its notes`, async ({ page }) => {
    await openPlaylist(page);
    await clip(page, 'piano:0').focus();
    await page.keyboard.press('Control+x');
    await expect(clip(page, 'piano:1')).toHaveCount(0);
    const [once, again, left] = await page.evaluate(async (bar) => {
      const act = await import('/app/playlist-actions.js' as string), store = await import('/app/store.js' as string);
      const cut = store.activeDoc().text, before = store.S.undo.at(-1);
      const copied = { block: 'piano', index: 0, at: 1, length: 8, text: before, fine: false, cut: true };
      await act.pasteClip(copied, bar, 64);
      const wanted = store.activeDoc().text;
      await store.undo();
      await act.pasteClip(copied, 17, 64);
      await store.undo();
      const undone = store.activeDoc().text === cut;
      await act.pasteClip(copied, bar, 64);
      return [wanted, store.activeDoc().text, undone];
    }, second);
    expect(left).toBe(true);
    expect(once).toContain(`${second} for 8 as verse`);
    expect(again).toBe(once);
  });
}

test('after Cut and after Delete the keyboard is on the line: Paste works at once and a second Delete takes nothing', async ({ page }) => {
  await openPlaylist(page);
  const before = (await state(page)).text, label = page.locator('#b-playlist .pl-line', { hasText: 'piano' }).locator('.pl-label');
  await clip(page, 'piano:1').focus();   // the clip at bar 9
  await page.keyboard.press('Control+x');
  await expect(clip(page, 'piano:1')).toHaveCount(0);
  await expect(label).toBeFocused();
  await page.keyboard.press('Control+v');   // back in its place
  await expect.poll(async () => (await state(page)).text).toBe(before);
  await expect(clip(page, 'piano:1')).toBeVisible();
  await clip(page, 'piano:0').focus();
  await page.keyboard.press('Delete');
  await expect(clip(page, 'piano:1')).toHaveCount(0);
  await expect(label).toBeFocused();
  const one = (await state(page)).text;
  await page.keyboard.press('Delete');
  await page.waitForTimeout(500);   // nothing may happen
  expect((await state(page)).text).toBe(one);
});

test('with the keyboard only: cut, paste, undo, and paste again puts the clip back in its place', async ({ page }) => {
  await openPlaylist(page);
  const before = (await state(page)).text;
  await clip(page, 'piano:0').focus();
  await page.keyboard.press('Control+x');
  await expect(clip(page, 'piano:1')).toHaveCount(0);
  await page.keyboard.press('Control+v');   // on the line: back in its place
  await expect.poll(async () => (await state(page)).text).toBe(before);
  await expect(clip(page, 'piano:1')).toBeVisible();
  await page.keyboard.press('Control+v');   // it is there: after it is not free, and nothing changes
  await expect(page.locator('#toast')).toContainText('overlap');
  await page.keyboard.press('Control+z');
  await expect(clip(page, 'piano:1')).toHaveCount(0);
  await page.keyboard.press('Control+v');
  await expect.poll(async () => (await state(page)).text).toBe(before);
});
