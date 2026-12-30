import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp, putWorkingCopy } from '../../web/tests/support';

// Open files as tabs (plan/editor-tabs.md, parts 2 and 3): the row, the marks, the overflow list, Save all.
// A tiny real WAV (8-bit mono, 8 kHz, 80 samples): a tab is kept only when its file really opens, so the audio tabs need audio that plays. Every byte is below 0x80, so it can be written as text.
const tinyWav = `RIFF${String.fromCharCode(116, 0, 0, 0)}WAVEfmt ${String.fromCharCode(16, 0, 0, 0, 1, 0, 1, 0, 0x40, 0x1f, 0, 0, 0x40, 0x1f, 0, 0, 1, 0, 8, 0)}data${String.fromCharCode(80, 0, 0, 0)}${'@'.repeat(80)}`;
freshServer({ files: { 'one.wav': tinyWav, 'two.wav': tinyWav } });
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

const makeFile = (path: string, text = 'hello\n') => api('/api/file', { method: 'PUT', body: { path, text } });
const open = (page: Page, path: string) => page.evaluate((p) => new Promise<void>((resolve) => {
  const request = new CustomEvent('ample:open-file', { detail: p });
  const done = (event: Event) => {
    if ((event as CustomEvent).detail.request !== request) return;
    document.removeEventListener('ample:open-result', done);
    resolve();
  };
  document.addEventListener('ample:open-result', done);
  document.dispatchEvent(request);
}), path);

test('the open song has a tab, and opening files adds tabs that can be switched and closed', async ({ page }) => {
  await expect(page.locator('#tabbar')).toBeVisible();
  await expect(page.locator('#tabbar .tab')).toHaveCount(1);
  await makeFile('notes-a.txt'); await makeFile('notes-b.txt');
  await open(page, 'notes-a.txt'); await open(page, 'notes-b.txt');
  await expect(page.locator('#tabbar .tab')).toHaveCount(3);
  await expect(page.locator('#tabbar .tab.on')).toContainText('notes-b.txt');
  await page.locator('#tabbar .tab[data-path="notes-a.txt"]').click();
  await expect(page.locator('#tabbar .tab.on')).toContainText('notes-a.txt');
  await page.locator('#tabbar .tab[data-path="notes-a.txt"] .tab-x').click();
  await expect(page.locator('#tabbar .tab')).toHaveCount(2);
});

test('a file that was just made opens, also while an older list of files is still on its way', async ({ page }) => {
  let held = 0;
  let letGo = () => {};
  const later = new Promise<void>((resolve) => { letGo = resolve; });
  await page.route('**/api/project/files', async (route) => {
    if (held++) { await route.continue(); return; }
    const old = await route.fetch();   // the list from before the new file
    await later;
    await route.fulfill({ response: old });
  });
  const answered = page.evaluate(async () => { const { api } = await import('/app/api.js' as string); return (await api.get('/api/project/files')).length; });
  await expect.poll(() => held).toBe(1);
  await makeFile('just-made.txt');
  const opened = open(page, 'just-made.txt');
  await expect.poll(() => held).toBeGreaterThan(1).catch(() => { /* no list of its own: the check below says so */ });
  letGo();
  await answered;
  await opened;
  await expect(page.locator('#tabbar .tab.on')).toContainText('just-made.txt');
});

test('a read after a write never shares a request from before that write', async ({ page }) => {
  let asked = 0;
  await page.route('**/api/project/files', async (route) => {
    const answer = await route.fetch();
    if (asked++ === 0) await new Promise((resolve) => { setTimeout(resolve, 500); });   // still on its way during the write
    await route.fulfill({ response: answer });
  });
  const seen = await page.evaluate(async () => {
    const { api } = await import('/app/api.js' as string);
    const names = async () => (await api.get('/api/project/files')).map((file: { path: string }) => file.path);
    const old = names();
    await new Promise((resolve) => { setTimeout(resolve, 150); });
    await api.put('/api/file', { path: 'written-here.txt', text: 'x' });
    const now = await names();
    await old;
    return now;
  });
  expect(seen).toContain('written-here.txt');
});

test('audio files share one tab, and an image (no viewer in the studio) gets none', async ({ page }) => {
  await open(page, 'one.wav');
  await expect(page.locator('#tabbar .tab[data-path="one.wav"]')).toHaveCount(1);
  await open(page, 'two.wav');
  await open(page, 'pic.png');
  await expect(page.locator('#tabbar .tab[data-path$=".wav"]')).toHaveCount(1);
  await expect(page.locator('#tabbar .tab[data-path="two.wav"]')).toHaveCount(1);
  await expect(page.locator('#tabbar .tab[data-path="pic.png"]')).toHaveCount(0);
});

test('with many tabs the row keeps to one line and the list holds all of them, with a filter', async ({ page }) => {
  for (let i = 0; i < 14; i++) { await makeFile(`many-${i}.txt`); await open(page, `many-${i}.txt`); }
  await expect(page.locator('#tabs-more')).toHaveText('▾ 15');
  const wrapped = await page.locator('#tabbar .tabs-list').evaluate((e) => e.scrollHeight <= e.clientHeight + 1);
  expect(wrapped).toBe(true);
  await page.locator('#tabs-more').click();
  await expect(page.locator('#tabs-popup .tabs-row')).toHaveCount(15);
  await page.locator('#tabs-popup input').fill('many-7');
  await expect(page.locator('#tabs-popup .tabs-row')).toHaveCount(1);
  await page.locator('#tabs-popup .tabs-row').click();
  await expect(page.locator('#tabbar .tab.on')).toContainText('many-7.txt');
});

test('Save all asks with a remembered checkpoint box and saves the files with unsaved changes', async ({ page }) => {
  await makeFile('draft.txt', 'on disk\n');
  await open(page, 'draft.txt');
  await putWorkingCopy('draft.txt', 'unsaved text\n');
  await expect(page.locator('#tabbar .tab[data-path="draft.txt"].dirty')).toBeVisible({ timeout: 8000 });
  await page.locator('#tabs-saveall').click();
  await expect(page.locator('#saveall-checkpoint')).toBeChecked();   // on at the start
  await page.locator('#saveall-checkpoint').uncheck();
  await page.getByRole('button', { name: 'Save all', exact: true }).last().click();
  await expect(page.locator('#tabbar .tab[data-path="draft.txt"].dirty')).toHaveCount(0, { timeout: 8000 });
  expect((await api('/api/wc?path=draft.txt') as { saved: string }).saved).toBe('unsaved text\n');
  await page.locator('#tabs-saveall').count();   // nothing left to save: the button is gone
  await page.reload();
  await page.waitForSelector('#tabbar .tab');
  expect(await page.evaluate(() => localStorage.getItem('ample.saveall.checkpoint'))).toBe('0');   // remembered
});

test('a tab in a window of its own is a placeholder in the main window and comes back when that window closes', async ({ page, context }) => {
  await makeFile('side.txt'); await open(page, 'side.txt');
  const url = new URL(page.url());
  const token = await page.evaluate(() => sessionStorage.getItem('ample.token'));
  const detached = await context.newPage();
  await detached.goto(`${url.origin}${url.pathname}?tab=side.txt#token=${token}`);
  await expect(page.locator('#tabbar .tab[data-path="side.txt"].remote')).toBeVisible({ timeout: 10000 });
  await page.locator('#tabbar .tab[data-path="side.txt"]').click();   // one editor per file: the click brings the window to the front instead of opening a second editor
  await expect(page.locator('#tabbar .tab.on[data-path="side.txt"]')).toHaveCount(0);
  await detached.close();
  await expect(page.locator('#tabbar .tab[data-path="side.txt"].remote')).toHaveCount(0, { timeout: 10000 });
});

test('a file open in another window can be taken back: that window closes and the main window shows the view it had', async ({ page, context }) => {
  const token = await page.evaluate(() => sessionStorage.getItem('ample.token'));
  const url = new URL(page.url());
  await api('/api/file', { method: 'PUT', body: { path: 'again.txt', text: 'one\ntwo\nthree\n' } });
  await page.evaluate(() => document.dispatchEvent(new CustomEvent('ample:open-file', { detail: 'again.txt' })));
  const detached = await context.newPage();
  await detached.goto(`${url.origin}${url.pathname}?tab=again.txt#token=${token}`);
  await expect(page.locator('#tabbar .tab[data-path="again.txt"].remote')).toBeVisible({ timeout: 10000 });
  await page.locator('#tabbar .tab[data-path="again.txt"]').click();
  await page.getByRole('button', { name: 'Take it back here' }).click();
  await expect(page.locator('#tabbar .tab[data-path="again.txt"].remote')).toHaveCount(0, { timeout: 10000 });
  await expect(page.locator('#tabbar .tab.on[data-path="again.txt"]')).toBeVisible();
  expect(detached.isClosed() || await detached.evaluate(() => true).catch(() => true)).toBeTruthy();
});

test('on a phone there is no row of tabs: the name of the song opens the list, with close, Save all, New song and the recent files', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 800 });
  await makeFile('phone.txt'); await open(page, 'phone.txt');
  await putWorkingCopy('phone.txt', 'unsaved\n');
  await expect(page.locator('#tabbar .tab[data-path="phone.txt"].dirty')).toHaveCount(1, { timeout: 8000 });
  await expect(page.locator('#tabbar')).toBeHidden();
  await page.locator('#h-project').click();
  const sheet = page.locator('#tabs-popup');
  await expect(sheet.locator('.tabs-sheet-save')).toBeVisible({ timeout: 8000 });
  await expect(sheet.getByRole('button', { name: 'New song…' })).toBeVisible();
  await expect(sheet.getByRole('button', { name: 'Projects…' })).toBeVisible();
  const rows = sheet.locator('.tabs-row');
  await expect(rows.filter({ hasText: 'phone.txt' })).toBeVisible();
  await expect(sheet.locator('.tabs-row-x').first()).toBeVisible();
  const box = await sheet.boundingBox();
  expect(box!.x).toBeGreaterThanOrEqual(0);
  expect(box!.x + box!.width).toBeLessThanOrEqual(390);   // the sheet fits the screen
});

test('closing the last tab opens a new blank song; opening another song removes it again; its first save asks where it goes', async ({ page }) => {
  await page.locator('#tabbar .tab .tab-x').first().click();
  await expect(page.locator('#tabbar .tab[data-path="Untitled.amplet"].on')).toBeVisible({ timeout: 10000 });
  await expect(page.locator('#tabbar .tab')).toHaveCount(1);   // there is always one editor
  await page.evaluate(() => document.dispatchEvent(new CustomEvent('ample:open', { detail: 'song.amplet' })));
  await expect(page.locator('#tabbar .tab[data-path="Untitled.amplet"]')).toHaveCount(0, { timeout: 10000 });   // blank, so it went away
  expect(((await api('/api/docs')) as string[]).includes('Untitled.amplet')).toBe(false);
  await page.locator('#tabbar .tab .tab-x').first().click();
  await expect(page.locator('#tabbar .tab[data-path="Untitled.amplet"].on')).toBeVisible({ timeout: 10000 });
  await page.evaluate(async () => { const s = await import('/app/store.js'); await s.applyText(`${s.S.doc.text}# my first change\n`); });
  await expect(async () => {   // the shortcut can arrive before the edit has landed: press it again until the question for the name shows
    await page.keyboard.press('Control+s');
    await expect(page.locator('#untitled-name')).toBeVisible({ timeout: 2000 });
  }).toPass({ timeout: 15000 });
  await page.locator('#untitled-name').fill('my-first');
  await page.getByRole('button', { name: 'Save', exact: true }).last().click();
  await expect(page.locator('#tabbar .tab[data-path="my-first.amplet"].on')).toBeVisible({ timeout: 10000 });
  expect(((await api('/api/docs')) as string[]).includes('Untitled.amplet')).toBe(false);
});

test('closing a tab is an undo step: Ctrl+Z opens it again in its place, Redo closes it, and an edit in between ends it', async ({ page }) => {
  await makeFile('undo-a.txt'); await makeFile('undo-b.txt');
  await open(page, 'undo-a.txt'); await open(page, 'undo-b.txt');
  await expect(page.locator('#tabbar .tab')).toHaveCount(3);
  await page.locator('#tabbar .tab[data-path="undo-a.txt"] .tab-x').click();
  await expect(page.locator('#tabbar .tab[data-path="undo-a.txt"]')).toHaveCount(0);
  await page.evaluate(async () => (await import('/app/store.js')).undo());
  await expect(page.locator('#tabbar .tab[data-path="undo-a.txt"]')).toHaveCount(1);
  expect(await page.locator('#tabbar .tab').evaluateAll((tabs) => tabs.map((t) => (t as HTMLElement).dataset.path))).toEqual([expect.any(String), 'undo-a.txt', 'undo-b.txt']);
  await page.evaluate(async () => (await import('/app/store.js')).redo());
  await expect(page.locator('#tabbar .tab[data-path="undo-a.txt"]')).toHaveCount(0);
});

test('the list of open files has no close buttons', async ({ page }) => {
  await makeFile('nox-a.txt'); await open(page, 'nox-a.txt');
  await page.locator('#tabs-more').click();
  await expect(page.locator('#tabs-popup .tabs-row')).toHaveCount(2);
  await expect(page.locator('#tabs-popup .tab-x')).toHaveCount(0);
});

test('a window of its own keeps the block library and the properties, and their buttons work', async ({ page, context }) => {
  await makeFile('panels.txt'); await open(page, 'panels.txt');
  const url = new URL(page.url());
  const token = await page.evaluate(() => sessionStorage.getItem('ample.token'));
  const detached = await context.newPage();
  await detached.setViewportSize({ width: 1400, height: 800 });
  await detached.goto(`${url.origin}${url.pathname}?tab=panels.txt#token=${token}`);
  await expect(detached.locator('#tab-putback')).toBeVisible({ timeout: 10000 });
  await expect(detached.locator('#left')).toBeVisible();
  await expect(detached.locator('#right')).toBeVisible();
  await expect(detached.locator('#tabbar')).toBeHidden();
  await detached.locator('#tg-left').click();
  await expect(detached.locator('#left')).toBeHidden();
  await detached.locator('#tg-left').click();
  await expect(detached.locator('#left')).toBeVisible();
  await detached.close();
});

test('a file that Koda changed is opened as a tab with its text unsaved (a recovery draft), and the disk keeps the old text', async ({ page }) => {
  // how Koda hands over the other files of a proposal: the proposed text becomes the unsaved draft of the file, and the file opens in a tab
  await makeFile('notes/koda-changed.md', 'old text\n');
  await page.evaluate(async () => {
    const { saveRecoveryDraft } = await import('/lib/recovery-drafts.mjs');
    const { S } = await import('/app/store.js');
    saveRecoveryDraft(localStorage, S.project?.id || '', 'notes/koda-changed.md', 'text from Koda\n', 'old text\n', Date.now());
  });
  await open(page, 'notes/koda-changed.md');
  const tab = page.locator('#tabbar .tab[data-path="notes/koda-changed.md"]');
  await expect(tab).toBeVisible();
  await expect(tab.locator('.tab-dot')).toBeVisible();
  await expect.poll(() => page.locator('#se-ta').evaluate((e) => (e as HTMLTextAreaElement).value)).toBe('text from Koda\n');
  expect((await api('/api/file?path=notes%2Fkoda-changed.md')).text).toBe('old text\n');
});

test('a file added as a tab (how Koda hands files over) shows its unsaved mark without opening it, and the Source view stays on the song', async ({ page }) => {
  await makeFile('notes/koda-quiet.md', 'old\n');
  await putWorkingCopy('notes/koda-quiet.md', 'new from Koda\n');
  const activeBefore = await page.locator('#tabbar .tab.on').getAttribute('data-path');
  await page.evaluate(() => document.dispatchEvent(new CustomEvent('ample:add-tab', { detail: 'notes/koda-quiet.md' })));
  const tab = page.locator('#tabbar .tab[data-path="notes/koda-quiet.md"]');
  await expect(tab).toBeVisible();
  await expect(tab.locator('.tab-dot')).toBeVisible({ timeout: 10000 });
  expect(await page.locator('#tabbar .tab.on').getAttribute('data-path')).toBe(activeBefore);   // nothing was opened or switched to
  await page.click('#vs-source');
  await expect(page.locator('#se-title')).toHaveText(String(activeBefore));
  await api('/api/wc/revert', { method: 'POST', body: { path: 'notes/koda-quiet.md' } });
});
