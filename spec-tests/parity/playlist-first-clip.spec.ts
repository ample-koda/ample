import { expect, test, type Page } from '@playwright/test';
import { bottomTab, freshServerPerTest, node, openApp, state } from '../../web/tests/support';

// The notes of a line count from its first clip. When that one goes or moves, the notes are written where the clips that stay need them, on every road that does it.
const song = (notes: string, low: string, more = '') => 'composition "beats" { ample 4  tempo 120  master-seed 3 }\n\nmidi-clip chords {\n'
  + `  notes ${notes}\n}\n\n${more}bass low at ${low} {\n  from chords.notes -> notes\n}\n\nmixer mix {\n  from low.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n`;
const SONG = song('1:0:1:45:96 5:0:1:47:96 9:0:1:48:96', '2 for 3, 6 for 3, 10 for 3');
freshServerPerTest({ song: SONG });

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page, { reset: false });
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(clip(page, 'low:1')).toBeVisible();
});

const clip = (page: Page, key: string) => page.locator(`#b-playlist .pl-clip[data-key="${key}"]`);
const text = async (page: Page) => String((await state(page)).text);
const write = async (page: Page, to: string) => {
  await page.evaluate(async (t) => { const store = '/app/store.js'; await (await import(store)).applyText(t); }, to);
  await expect.poll(() => text(page)).toBe(to);
};
const undone = async (page: Page, to = SONG) => {
  await page.keyboard.press('Control+z');
  await expect.poll(() => text(page)).toBe(to);
};
async function drag(page: Page, x: number, y: number, by: number) {
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x + by, y, { steps: 6 });
  await page.mouse.up();
}

test('Delete of the first clip leaves the notes of the others on their bars, and one Undo brings the song back', async ({ page }) => {
  await clip(page, 'low:0').focus();
  await page.keyboard.press('Delete');
  await expect.poll(() => text(page)).toBe(song('1:0:1:47:96 5:0:1:48:96', '6 for 3, 10 for 3'));
  await expect(page.locator('#toast')).toContainText('Clip low deleted (bar 2 to 4).');
  await undone(page);
});

test('Cut of the first clip, and Paste behind the last one', async ({ page }) => {
  await clip(page, 'low:0').focus();
  await page.keyboard.press('Control+x');
  await expect.poll(() => text(page)).toBe(song('1:0:1:47:96 5:0:1:48:96', '6 for 3, 10 for 3'));
  await expect(page.locator('#b-playlist .pl-clip')).toHaveCount(2);   // drawn again: before that "low:1" is still the clip on bar 6
  await clip(page, 'low:1').focus();
  await page.keyboard.press('Control+v');   // behind the last one: it plays its own notes there
  await expect.poll(() => text(page)).toBe(song('1:0:1:47:96 5:0:1:48:96 8:0:1:45:96', '6 for 3, 10 for 3, 13 for 3'));
});

// a key that comes while an edit is still on its way counts from the song as that edit leaves it
for (const [name, keys, after] of [
  ['Paste behind a clip that was just made longer', ['Control+c', 'Shift+ArrowRight', 'Control+v'], '10 for 4, 14 for 3'],
  ['Duplicate of a clip that was just moved', ['ArrowRight', 'Control+d'], '11 for 3, 14 for 3'],
] as const) {
  test(`${name}, without waiting`, async ({ page }) => {
    await clip(page, 'low:2').focus();
    for (const key of keys) await page.keyboard.press(key);
    await expect.poll(() => text(page)).toContain(`bass low at 2 for 3, 6 for 3, ${after} {`);
  });
}

// a key that is kept is for the thing it was pressed on: it is thrown away when the keyboard is not there any more (PV-7 of plan/open-followups.md)
const slowEdits = (page: Page) => page.route('**/api/doc/song-edits', async (route) => { await new Promise((done) => setTimeout(done, 700)); await route.continue(); });
const settled = (page: Page) => page.waitForTimeout(2500);   // nothing may follow: there is no state to wait for

test('Delete twice without waiting takes one clip, not the neighbour that comes under the keyboard', async ({ page }) => {
  await slowEdits(page);
  await clip(page, 'low:0').focus();
  await page.keyboard.press('Delete');
  await page.keyboard.press('Delete');
  await settled(page);
  expect(await text(page)).toBe(song('1:0:1:47:96 5:0:1:48:96', '6 for 3, 10 for 3'));
  await undone(page);
});

test('a key that is kept is thrown away when a click goes to another clip', async ({ page }) => {
  await slowEdits(page);
  await clip(page, 'low:2').focus();
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('Delete');
  await clip(page, 'low:0').click();
  await settled(page);
  expect(await text(page)).toContain('bass low at 2 for 3, 6 for 3, 11 for 3 {');
  await undone(page);
});

test('two keys without waiting are two steps of Undo', async ({ page }) => {
  await slowEdits(page);
  await clip(page, 'low:2').focus();
  await page.keyboard.press('Shift+ArrowRight');
  await page.keyboard.press('Shift+ArrowRight');
  await expect.poll(() => text(page)).toContain('6 for 3, 10 for 5 {');
  await page.keyboard.press('Control+z');
  await expect.poll(() => text(page)).toContain('6 for 3, 10 for 4 {');
  await undone(page);
});

test('several clips with the first one among them are deleted as one edit', async ({ page }) => {
  await page.evaluate(async () => { const at = '/app/workflow.js'; (await import(at)).setBehaviour('mouse.scheme', 'nectar'); });
  await page.evaluate(() => new Promise((done) => { requestAnimationFrame(() => requestAnimationFrame(done)); }));   // drawn again with the other mouse
  await expect(clip(page, 'low:0')).toBeVisible();
  const first = (await clip(page, 'low:0').boundingBox())!, y = first.y + (first.height * 0.7);
  await page.mouse.move(first.x + (first.width / 2), y);
  await page.mouse.down({ button: 'right' });
  await page.mouse.move(first.x + (first.width / 2) + (4 * first.width / 3), y, { steps: 12 });   // a sweep over the first two
  await page.mouse.up({ button: 'right' });
  await expect.poll(() => text(page)).toBe(song('1:0:1:48:96', '10 for 3'));
  await undone(page);
});

test('a drag of the first clip behind the others takes its notes along', async ({ page }) => {
  const box = (await clip(page, 'low:0').boundingBox())!, bar = box.width / 3;
  await drag(page, box.x + (box.width / 2), box.y + (box.height / 2), 12 * bar);
  await expect.poll(() => text(page)).toBe(song('1:0:1:47:96 5:0:1:48:96 9:0:1:45:96', '6 for 3, 10 for 3, 14 for 3'));
  await undone(page);
});

test('several clips that are moved together with the first one keep their notes', async ({ page }) => {
  await clip(page, 'low:0').click();
  await clip(page, 'low:1').click({ modifiers: ['Control'] });
  await expect(page.locator('#b-playlist .pl-clip.picked')).toHaveCount(2);
  const box = (await clip(page, 'low:0').boundingBox())!, bar = box.width / 3;
  await drag(page, box.x + (box.width / 2), box.y + (box.height / 2), 12 * bar);
  await expect.poll(() => text(page)).toBe(song('1:0:1:48:96 5:0:1:45:96 9:0:1:47:96', '10 for 3, 14 for 3, 18 for 3'));
});

test('a clip that is not the first one only changes the placement', async ({ page }) => {
  await clip(page, 'low:1').focus();
  await page.keyboard.press('Delete');
  await expect.poll(() => text(page)).toBe(SONG.replace('6 for 3, ', ''));
});

test('what could not stay is said, and a second reader keeps its notes', async ({ page }) => {
  const shared = song('1:0:1:45:96 5:0:1:47:96 9:0:1:48:96', '2 for 3, 6 for 3, 10 for 3', 'bass deep at 2 for 11 {\n  from chords.notes -> notes\n}\n\n');
  await write(page, shared);
  await clip(page, 'low:0').focus();
  await page.keyboard.press('Delete');
  await expect(page.locator('#toast')).toContainText('low now plays chords through chords-clips');
  expect(await text(page)).toContain('notes 1:0:1:45:96 5:0:1:47:96 9:0:1:48:96');
  await undone(page, shared);
});

test('the arrangement: the left edge of the first clip, held arrow keys and the timing box', async ({ page }) => {
  await bottomTab(page, 'arr');
  const bar = page.locator('#arr .bar[data-block="low"]').first();
  await expect(bar).toBeVisible();
  const box = (await bar.boundingBox())!, wide = (box.width + 2) / 3;
  await drag(page, box.x + 2, box.y + (box.height / 2), wide);   // that only hides a bar, with the note in it; the others stay
  await expect.poll(() => text(page)).toBe(song('1:0:1:45:96 5:0:1:47:96 9:0:1:48:96', '3 for 2, 6 for 3, 10 for 3').replace('9:0:1:48:96', '9:0:1:48:96\n  offset -1bars'));
  await undone(page);
  // two quick presses while the answer of the first one is on its way
  let go = () => {};
  const gate = new Promise<void>((resolve) => { go = resolve; });
  await page.route(/\/api\/doc\/song-edits$/, async (route) => { await gate; await route.continue(); });
  await bar.focus();
  await page.keyboard.press('ArrowLeft');
  await page.keyboard.press('Shift+ArrowLeft');
  go();
  await expect.poll(() => text(page)).toBe(song('1:0:1:45:96 6:0:1:47:96 10:0:1:48:96', '1 for 2, 6 for 3, 10 for 3'));
  await bar.dblclick();
  await page.locator('#dlg-extra input').nth(0).fill('14');
  await page.locator('#dlg-extra input').nth(1).fill('2');
  await page.locator('#dlg-btns button', { hasText: 'Apply timing' }).click();
  await expect.poll(() => text(page)).toBe(song('1:0:1:47:96 5:0:1:48:96 9:0:1:45:96', '6 for 3, 10 for 3, 14 for 2'));
});

test('a later clip that is moved takes its notes along; its left edge only hides a bar', async ({ page }) => {
  const box = (await clip(page, 'low:1').boundingBox())!, bar = box.width / 3;
  await drag(page, box.x + (box.width / 2), box.y + (box.height / 2), 8 * bar);
  await expect.poll(() => text(page)).toBe(song('1:0:1:45:96 9:0:1:48:96 13:0:1:47:96', '2 for 3, 10 for 3, 14 for 3'));
  await undone(page);
  await bottomTab(page, 'arr');
  const other = page.locator('#arr .bar[data-block="low"]').nth(1), part = (await other.boundingBox())!;
  await drag(page, part.x + 2, part.y + (part.height / 2), (part.width + 2) / 3);
  await expect.poll(() => text(page)).toBe(SONG.replace('6 for 3', '7 for 2'));
});

test('the first clips of the notes and of the instrument are deleted together', async ({ page }) => {
  const both = SONG.replace('midi-clip chords {', 'midi-clip chords at 2 for 3, 6 for 3, 10 for 3 {');
  await write(page, both);
  await page.evaluate(async () => {
    const at = '/app/playlist-actions.js';
    await (await import(at)).deleteClips([{ block: 'chords', index: 0 }, { block: 'low', index: 0 }], 16);
  });
  await expect.poll(() => text(page)).toBe(song('1:0:1:47:96 5:0:1:48:96', '6 for 3, 10 for 3').replace('midi-clip chords {', 'midi-clip chords at 6 for 3, 10 for 3 {'));
  await undone(page, both);
});

test('a part that is dragged in the lanes of the piano roll takes its notes along', async ({ page }) => {
  await write(page, SONG.replace('midi-clip chords {', 'midi-clip chords at 2 for 3, 6 for 3, 10 for 3 {'));
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await node(page, 'chords').locator('.nh .t').click();
  await page.getByRole('button', { name: /AMPLE Jam/ }).click();
  const panel = page.locator('dialog.mls-panel');
  await panel.getByRole('button', { name: 'Menu' }).click();
  const head = page.getByRole('button', { name: 'Lanes and clips behind' });
  if ((await head.getAttribute('aria-expanded')) !== 'true') await head.click();
  await page.getByRole('menuitemcheckbox', { name: /Arrangement, sound and automation lanes/ }).click();
  const lane = panel.locator('canvas.mls-lane').first();
  await expect(lane).toBeVisible();
  // where the first part is: the lane shows it with a hand and its edge with an arrow
  const box = (await lane.boundingBox())!, y = box.y + (box.height / 2);
  const cursor = async (x: number) => { await page.mouse.move(x, y); return lane.evaluate((e: HTMLElement) => e.style.cursor); };
  let from = 0, edge = 0;
  for (let x = box.x + 1; x < box.x + box.width - 1 && !edge; x += 3) {
    const now = await cursor(x);
    if (now === 'grab' && !from) from = x;
    if (now === 'ew-resize') edge = x + 8;
  }
  expect(edge).toBeGreaterThan(from);
  const bar = (edge - from) / 3;
  await drag(page, from + bar, y, -bar);
  await expect.poll(() => text(page)).toContain('midi-clip chords at 1 for 3, 6 for 3, 10 for 3 {');
  expect(await text(page)).toContain('notes 1:0:1:45:96 6:0:1:47:96 10:0:1:48:96');
  expect(await text(page)).toContain('bass low at 1 for 3, 6 for 3, 10 for 3 {');
});

test('a clip of the notes that goes past the end of the instrument is told', async ({ page }) => {
  await write(page, song('1:0:1:45:96 5:0:1:47:96 9:0:1:48:96', '1 for 12').replace('midi-clip chords {', 'midi-clip chords at 1 for 4, 5 for 4, 9 for 4 {'));
  await page.evaluate(async () => { const at = '/app/playlist-actions.js'; await (await import(at)).moveClips([{ block: 'chords', index: 1 }], 8, 16); });
  await expect(page.locator('#toast')).toContainText('chords at bar 13 is not heard: low ends at bar 12.');
});

test('a new clip in front of the first one leaves the notes of the others on their bars', async ({ page }) => {
  await write(page, song('1:0:1:45:96 5:0:1:47:96', '5 for 3, 9 for 3'));
  await page.evaluate(async () => { const at = '/app/playlist-actions.js'; await (await import(at)).newClip({ clips: [{ block: 'low' }] }, 1, 3, 16); });
  await expect.poll(() => text(page)).toBe(song('1:0:1:45:96 5:0:1:45:96 9:0:1:47:96', '1 for 3, 5 for 3, 9 for 3'));
});

test('a clip that is dragged onto another one says which bars are gone, and Undo brings them back', async ({ page }) => {
  await bottomTab(page, 'arr');
  const part = page.locator('#arr .bar[data-block="low"]').nth(1), box = (await part.boundingBox())!, bar = (box.width + 2) / 3;
  // from bar 6 to bar 8: its last bar lies under the clip at bar 10; the note is in its first bar and plays on
  await drag(page, box.x + (box.width / 2), box.y + (box.height / 2), 2 * bar);
  await expect.poll(() => text(page)).toBe(song('1:0:1:45:96 7:0:1:47:96 9:0:1:48:96', '2 for 3, 8 for 3, 10 for 3'));
  await undone(page);
  await drag(page, box.x + (box.width / 2), box.y + (box.height / 2), 4 * bar);
  await expect(page.locator('#toast')).toContainText('Bars 10 to 12 of the clip that was at bar 6 lie under the clip at bar 10 and are gone.');
  await undone(page);
});
