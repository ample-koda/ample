import { expect, test, type Page } from '@playwright/test';
import { api, freshServerPerTest, openApp, state } from '../../web/tests/support';

// What a person chose, copied or asked for in one song never lands in another one, and the edge of a clip is the edge on every pixel of it.
const SONG = 'composition "beats" { ample 4  tempo 120  master-seed 3 }\n\nmidi-clip chords {\n  notes 1:0:1:45:96 5:0:1:47:96\n}\n\n'
  + 'bass low at 1 for 4, 5 for 4 {\n  from chords.notes -> notes\n}\n\nmixer mix {\n  from low.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n';
freshServerPerTest({ song: SONG });

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page, { reset: false });
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(clip(page, 'low:1')).toBeVisible();
});

const shown = (page: Page) => page.evaluate(() => (window as any).AMPLE_STATE.path as string);
const clip = (page: Page, key: string) => page.locator(`#b-playlist .pl-clip[data-key="${key}"]`);
// the first edit of the song waits until it is let go
async function slowEdit(page: Page) {
  let go = () => {};
  const gate = new Promise<void>((resolve) => { go = resolve; });
  await page.route(/\/api\/doc\/(edit|edits|song-edits)$/, async (route) => { await gate; await route.continue(); });
  return go;
}
const text = async (file: string) => String((await api(`/api/doc?path=${file}`)).text);
const line = async (page: Page) => String((await state(page)).text).split('\n').find((l) => l.startsWith('bass low'));
const open = (page: Page, file: string) => page.evaluate(async (f) => { const store = '/app/store.js'; await (await import(store)).openDoc(f); }, file);
// a second song with the very same text
const twin = () => api('/api/doc/save-as', { method: 'POST', body: { path: 'song.amplet', name: 'other' } });

test('a clip that was copied in another song is not pasted, and says so', async ({ page }) => {
  await twin();
  await clip(page, 'low:0').focus();
  await page.keyboard.press('Control+c');
  await open(page, 'other.amplet');
  await expect.poll(async () => await shown(page)).toBe('other.amplet');
  await clip(page, 'low:1').focus();
  await page.keyboard.press('Control+v');
  await expect(page.locator('#toast')).toContainText('another song');
  expect(await text('other.amplet')).toBe(SONG);
  await open(page, 'song.amplet');   // back in its own song it is still there
  await expect.poll(async () => await shown(page)).toBe('song.amplet');
  await clip(page, 'low:1').focus();
  await page.keyboard.press('Control+v');
  await expect.poll(() => line(page)).toContain('9 for 4');
});

test('clips that were chosen in one song are not chosen in the next', async ({ page }) => {
  await twin();
  await clip(page, 'low:0').click();
  await clip(page, 'low:1').click({ modifiers: ['Control'] });
  await expect(page.locator('#b-playlist .pl-clip.picked')).toHaveCount(2);
  await open(page, 'other.amplet');
  await expect.poll(async () => await shown(page)).toBe('other.amplet');
  await expect(page.locator('#b-playlist .pl-clip.picked')).toHaveCount(0);
});

test('a list of edits that waits behind another one stays out of the song that is opened meanwhile', async ({ page }) => {
  await twin();
  await page.evaluate(async () => {
    const at = '/app/store.js', store = await import(at);
    let go = () => {};
    const gate = new Promise<void>((resolve) => { go = resolve; });
    const real = window.fetch;
    window.fetch = async (input, init) => { if (String(input).includes('/api/doc/edit') && !String(input).includes('/edits')) await gate; return real(input, init); };
    const first = store.edit([{ type: 'setParameter', block: 'low', name: 'gain', value: '-3' }]);
    const batch = store.editAll([{ type: 'addFlag', block: 'low', flag: 'disabled' }]);
    const opened = store.openDoc('other.amplet');
    await Promise.race([opened, new Promise((done) => setTimeout(done, 1500))]);
    go();
    await Promise.allSettled([first, batch, opened]);
  });
  await expect.poll(async () => await shown(page)).toBe('other.amplet');
  expect(await text('other.amplet')).toBe(SONG);
});

for (const from of [1, 4, 7]) {
  test(`a drag from ${from} pixels before the right edge makes the clip longer`, async ({ page }) => {
    const box = (await clip(page, 'low:1').boundingBox())!, bar = box.width / 4;
    await page.mouse.move(box.x + box.width - from, box.y + (box.height / 2));
    await page.mouse.down();
    await page.mouse.move(box.x + box.width - from + bar, box.y + (box.height / 2), { steps: 5 });
    await page.mouse.up();
    await expect.poll(() => line(page)).not.toContain('5 for 4 {');
    expect(await line(page)).toContain('5 for 5');
  });
}

const OTHER = 'Another song was opened during the drag, so nothing was changed.', CHANGED = 'The song changed during the drag, so nothing was changed. Drag again.';
/** Holds a clip two bars to the right (or its right edge one bar), does what happens meanwhile, and lets go. */
async function heldWhile(page: Page, grip: boolean, meanwhile: () => Promise<unknown>) {
  const box = (await clip(page, 'low:1').boundingBox())!, bar = box.width / 4, y = box.y + (box.height / 2), x = grip ? box.x + box.width - 2 : box.x + (box.width / 2);
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x + (bar * (grip ? 1 : 2)), y, { steps: 5 });
  await meanwhile();
  await page.mouse.up();
}

for (const [name, grip] of [['a move', false], ['a longer clip', true]] as const) {
  test(`${name} that is let go in another song changes neither song`, async ({ page }) => {
    await twin();
    await heldWhile(page, grip, async () => { await open(page, 'other.amplet'); await expect.poll(() => shown(page)).toBe('other.amplet'); });
    await expect(page.locator('#toast')).toContainText(OTHER);
    expect(await text('song.amplet')).toBe(SONG);
    expect(await text('other.amplet')).toBe(SONG);
  });

  test(`${name} is not made when the song changed during the drag`, async ({ page }) => {
    const next = SONG.replace('at 1 for 4, 5 for 4', 'at 1 for 2, 3 for 1, 13 for 4');   // clip 1 is another clip by then
    await heldWhile(page, grip, async () => {
      await page.evaluate(async (t) => { const store = '/app/store.js'; await (await import(store)).applyText(t); }, next);
      await expect.poll(() => line(page)).toContain('3 for 1');
    });
    await expect(page.locator('#toast')).toContainText(CHANGED);
    expect(await text('song.amplet')).toBe(next);
  });
}

test('a clip that is drawn while another song opens is made in neither song', async ({ page }) => {
  await twin();
  const box = (await clip(page, 'low:1').boundingBox())!, bar = box.width / 4, y = box.y + (box.height / 2);
  await page.mouse.move(box.x + (bar * 5), y);
  await page.mouse.down();
  await page.mouse.move(box.x + (bar * 7), y, { steps: 5 });
  await open(page, 'other.amplet');
  await expect.poll(() => shown(page)).toBe('other.amplet');
  await page.mouse.up();
  await expect(page.locator('#toast')).toContainText(OTHER);
  expect(await text('other.amplet')).toBe(SONG);
});

test('a name that is typed while another song opens renames nothing there', async ({ page }) => {
  await twin();
  await page.locator('#b-playlist .pl-label[data-focus-name^="line "]').first().focus();
  await page.keyboard.press('F2');
  const name = page.locator('#dlg-extra input[aria-label="Name of the line"]');
  await name.fill('tuba');
  await open(page, 'other.amplet');
  await expect.poll(() => shown(page)).toBe('other.amplet');
  await page.locator('#dlg').getByRole('button', { name: 'OK', exact: true }).click();
  await expect(page.locator('#toast')).toContainText('no longer open');
  expect(await text('other.amplet')).toBe(SONG);
});

test('a drag that begins while the edit before it is on its way is made as well', async ({ page }) => {
  await page.evaluate(async (t) => { const store = '/app/store.js'; await (await import(store)).applyText(t); }, SONG.replace('at 1 for 4, 5 for 4', 'at 1 for 4, 9 for 4'));
  await expect(page.locator('#b-playlist .pl-clip[data-place="low@9+4"]')).toBeVisible();
  const go = await slowEdit(page);
  const box = (await clip(page, 'low:1').boundingBox())!, bar = box.width / 4, y = box.y + (box.height / 2);
  const last = (await clip(page, 'low:0').boundingBox())!;
  // the second clip becomes longer, and the first one is pressed before the answer
  await page.mouse.move(box.x + box.width - 2, y);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width - 2 + bar, y, { steps: 5 });
  await page.mouse.up();
  await page.mouse.move(last.x + last.width - 2, y);
  await page.mouse.down();
  await page.mouse.move(last.x + last.width - 2 + (bar * 2), y, { steps: 5 });
  go();
  await expect.poll(() => line(page)).toContain('9 for 5');
  await page.mouse.up();
  await expect.poll(() => line(page)).toContain('at 1 for 6, 9 for 5');
});

const DRUMS = 'composition "beats" { ample 4  tempo 120  master-seed 3 }\n\ndrums kit at 1 for 16 {\n  patterns verse=x...x...x...x... / fill=xxxxxxxxxxxxxxxx\n  song verse*4 fill*2\n}\n\n'
  + 'mixer mix {\n  from kit.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n';
const write = (page: Page, to: string) => page.evaluate(async (t) => { const store = '/app/store.js'; await (await import(store)).applyText(t); }, to);

test('a section of a drums song: Escape puts it back, and another song that opens gets nothing', async ({ page }) => {
  await write(page, DRUMS);
  await page.locator('#b-playlist .pl-line', { hasText: 'kit' }).locator('.pl-fold').click();
  const piece = page.locator('#b-playlist .pl-pattern.editable').first();
  const hold = async () => {
    await piece.scrollIntoViewIfNeeded();
    const box = (await piece.boundingBox())!, bar = box.width / 4, y = box.y + (box.height / 2);
    await page.mouse.move(box.x + box.width - 2, y);
    await page.mouse.down();
    await page.mouse.move(box.x + box.width - 2 + bar, y, { steps: 5 });
    await expect.poll(async () => (await piece.boundingBox())!.width).toBeGreaterThan(box.width + (bar / 2));
    return box.width;
  };
  const wide = await hold();
  await page.keyboard.press('Escape');
  await expect.poll(async () => (await piece.boundingBox())!.width).toBeCloseTo(wide, 0);
  await page.mouse.up();
  expect(String((await state(page)).text)).toContain('verse*4 fill*2');
  await api('/api/doc/save-as', { method: 'POST', body: { path: 'song.amplet', name: 'other' } });
  await hold();
  await open(page, 'other.amplet');
  await expect.poll(() => shown(page)).toBe('other.amplet');
  await page.mouse.up();
  await expect(page.locator('#toast')).toContainText(OTHER);
  expect(await text('other.amplet')).toBe(DRUMS);
});

test('a sweep that is let go in another song takes no clip away', async ({ page }) => {
  await page.evaluate(async () => { const at = '/app/workflow.js'; (await import(at)).setBehaviour('mouse.scheme', 'nectar'); });
  await twin();
  const box = (await clip(page, 'low:1').boundingBox())!, y = box.y + (box.height / 2);
  await page.mouse.move(box.x + (box.width / 2), y);
  await page.mouse.down({ button: 'right' });
  await page.mouse.move(box.x + (box.width / 4), y, { steps: 5 });
  await expect(page.locator('#b-playlist .pl-clip.wiping')).toHaveCount(1);
  await open(page, 'other.amplet');
  await expect.poll(() => shown(page)).toBe('other.amplet');
  await page.mouse.up({ button: 'right' });
  await expect(page.locator('#toast')).toContainText(OTHER);
  expect(await text('other.amplet')).toBe(SONG);
});
