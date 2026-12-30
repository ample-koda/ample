import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp, setSrc, srcText } from '../../web/tests/support';

// A text file that another window, another program or the assistant changed while it is open in the Source editor is never written over without a question.
const FILE = 'notes.txt', START = 'one\ntwo\nthree\nfour\nfive\n', THEIRS = 'one\nTHEIRS\nthree\nfour\nfive\n', MINE = `${START}MINE\n`;
freshServer({ files: { [FILE]: START } });

const elsewhere = (text: string) => api('/api/file', { method: 'PUT', body: { path: FILE, text } });
const inFile = async () => (await api(`/api/file?path=${FILE}`)).text as string;
const open = async (page: Page, text: string) => {
  await page.evaluate((path) => document.dispatchEvent(new CustomEvent('ample:open-file', { detail: path })), FILE);
  await expect.poll(() => srcText(page)).toBe(text);
};
/** Writes what is typed, as Save and Save all do first; the answer comes when the question is answered. */
const write = (page: Page) => page.evaluate(() => {
  (window as unknown as { wrote: unknown }).wrote = 'busy';
  import('/app/source.js' as string).then((m) => m.flushTypedSource()).then((r) => { (window as unknown as { wrote: unknown }).wrote = r; });
});
const wrote = (page: Page) => expect.poll(() => page.evaluate(() => (window as unknown as { wrote: unknown }).wrote));
const question = (page: Page) => page.getByRole('dialog', { name: `${FILE} changed while you were typing` });

test.beforeEach(async () => {
  await elsewhere(START);
  await api('/api/wc/revert', { method: 'POST', body: { path: FILE } });
});

const answers = [
  { button: 'Keep both', file: `${THEIRS}MINE\n`, done: FILE },
  { button: 'Use my typed text', file: MINE, done: FILE },
  { button: 'Keep the file as it is', file: THEIRS, done: FILE },
  { button: 'Back to the editor', file: THEIRS, done: false },
];
for (const { button, file, done } of answers) {
  test(`a file that changed elsewhere is asked about before it is written: ${button}`, async ({ page }) => {
    await openApp(page);
    await open(page, START);
    await setSrc(page, MINE);
    await elsewhere(THEIRS);
    await write(page);
    await expect(question(page)).toContainText('THEIRS');
    expect(await inFile()).toBe(THEIRS);
    await question(page).getByRole('button', { name: button }).click();
    await wrote(page).toBe(done);
    expect(await inFile()).toBe(file);
    expect(await srcText(page)).toBe(done ? file : MINE);
    if (!done) return;
    // the next change is made for the text that is there now: no second question
    await setSrc(page, `${file}LATER\n`);
    await write(page);
    await wrote(page).toBe(FILE);
    expect(await inFile()).toBe(`${file}LATER\n`);
  });
}

test('changes to the same lines cannot be merged: the person takes one of the two', async ({ page }) => {
  await openApp(page);
  await open(page, START);
  await setSrc(page, START.replace('two', 'MINE'));
  await elsewhere(THEIRS);
  await write(page);
  await expect(question(page).getByRole('button', { name: 'Keep both' })).toBeDisabled();
  await question(page).getByRole('button', { name: 'Use my typed text' }).click();
  await wrote(page).toBe(FILE);
  expect(await inFile()).toBe(START.replace('two', 'MINE'));
});

test('a file that changes once more while the question is open is asked about again', async ({ page }) => {
  await openApp(page);
  await open(page, START);
  await setSrc(page, MINE);
  await elsewhere(THEIRS);
  await write(page);
  await expect(question(page)).toBeVisible();
  await elsewhere(THEIRS.replace('four', 'ONCE MORE'));
  await question(page).getByRole('button', { name: 'Keep both' }).click();
  await expect(question(page)).toContainText('ONCE MORE');
  await question(page).getByRole('button', { name: 'Keep both' }).click();
  await wrote(page).toBe(FILE);
  expect(await inFile()).toBe(`${THEIRS.replace('four', 'ONCE MORE')}MINE\n`);
});

test('an open file without typed changes shows the new text when the window is looked at again', async ({ page }) => {
  await openApp(page);
  await open(page, START);
  await elsewhere(THEIRS);
  await page.evaluate(() => { window.dispatchEvent(new Event('focus')); });
  await expect.poll(() => srcText(page)).toBe(THEIRS);
  // typed text stays: the new text of the file waits for the question
  await setSrc(page, `${THEIRS}MINE\n`);
  await elsewhere(START);
  const read = page.waitForResponse((r) => r.url().includes(`/api/file?path=${FILE}`), { timeout: 1500 }).catch(() => null);
  await page.evaluate(() => { window.dispatchEvent(new Event('focus')); });
  expect(await read).toBeNull();
  expect(await srcText(page)).toBe(`${THEIRS}MINE\n`);
});

test('unsaved text that comes back over a newer file says so, asks, and is not the working copy of the file meanwhile', async ({ page }) => {
  await openApp(page);
  await open(page, START);
  await setSrc(page, MINE);
  await expect.poll(() => page.evaluate(() => Object.keys(localStorage).some((key) => key.startsWith('ample.source-draft:')))).toBe(true);
  await elsewhere(THEIRS);
  await openApp(page, { reset: false });
  await open(page, MINE);
  await expect(page.locator('#toast')).toContainText('The file was changed since you made them');
  expect((await api(`/api/wc?path=${FILE}`)).text).toBe(THEIRS);
  await write(page);
  await question(page).getByRole('button', { name: 'Keep both' }).click();
  await wrote(page).toBe(FILE);
  expect(await inFile()).toBe(`${THEIRS}MINE\n`);
});

test('unsaved text that comes back and is written is not an unsaved working copy any more', async ({ page }) => {
  await openApp(page);
  await open(page, START);
  await setSrc(page, MINE);
  await expect.poll(() => page.evaluate(() => Object.keys(localStorage).some((key) => key.startsWith('ample.source-draft:')))).toBe(true);
  await openApp(page, { reset: false });
  await open(page, MINE);
  await expect.poll(async () => (await api(`/api/wc?path=${FILE}`)).dirty).toBe(true);
  await write(page);
  await wrote(page).toBe(FILE);
  expect(await inFile()).toBe(MINE);
  expect((await api(`/api/wc?path=${FILE}`)).dirty).toBe(false);
});

/** The text that this browser keeps of the file and the text it says it was made from. */
const kept = (page: Page) => page.evaluate((file) => {
  const key = Object.keys(localStorage).find((k) => k.startsWith('ample.source-draft:') && k.endsWith(`:${file}`));
  return key ? { key, ...JSON.parse(localStorage.getItem(key)!) as { text: string, baseText: string } } : null;
}, FILE);
const copy = () => api(`/api/wc?path=${FILE}`) as Promise<{ text: string, version: number, dirty: boolean }>;
const setCopy = async (text: string) => api('/api/wc', { method: 'PUT', body: { path: FILE, text, baseVersion: (await copy()).version } });
/** Types a text that is not saved, and opens the page again as after a crash or a closed tab. */
const leaveUnsaved = async (page: Page, text = MINE) => {
  await openApp(page);
  await open(page, START);
  await setSrc(page, text);
  await expect.poll(async () => (await kept(page))?.text).toBe(text);
};
const comeBack = async (page: Page, text = MINE) => { await openApp(page, { reset: false }); await open(page, text); };

test('unsaved text that came back keeps the text it was made from: typed on, page left, opened again, written', async ({ page }) => {
  await leaveUnsaved(page);
  await elsewhere(THEIRS);
  await comeBack(page);
  await setSrc(page, `${MINE}MORE\n`);
  await page.evaluate(() => { window.dispatchEvent(new Event('pagehide')); });
  expect(await kept(page)).toMatchObject({ text: `${MINE}MORE\n`, baseText: START });
  await comeBack(page, `${MINE}MORE\n`);
  await write(page);
  await expect(question(page)).toContainText('THEIRS');
  expect(await inFile()).toBe(THEIRS);
});

test('unsaved text whose kept copy was removed by another tab is kept again with the text it was made from', async ({ page }) => {
  await leaveUnsaved(page);
  await elsewhere(THEIRS);
  await comeBack(page);
  await page.evaluate((key) => localStorage.removeItem(key), (await kept(page))!.key);
  await setSrc(page, `${MINE}MORE\n`);
  await page.evaluate(() => { window.dispatchEvent(new Event('pagehide')); });
  expect(await kept(page)).toMatchObject({ text: `${MINE}MORE\n`, baseText: START });
  // a checkpoint asks about it and does not write it over the newer file
  await page.evaluate(() => { import('/app/source.js' as string).then((m) => m.saveRecoveryDraftsForCheckpoint()).catch(() => {}); });
  await expect(page.getByRole('dialog', { name: 'Unsaved text no longer fits the saved file' })).toContainText(FILE);
  expect(await inFile()).toBe(THEIRS);
});

test('unsaved text that comes back does not take the place of what another window has not saved', async ({ page }) => {
  await leaveUnsaved(page);
  await setCopy(`${START}OF ANOTHER WINDOW\n`);
  await comeBack(page);
  await expect(page.locator('#toast')).toContainText('Another window has other unsaved changes');
  expect((await copy()).text).toBe(`${START}OF ANOTHER WINDOW\n`);
  // the text of this window is still there, and writing it leaves the other one alone
  await write(page);
  await wrote(page).toBe(FILE);
  expect(await inFile()).toBe(MINE);
  expect(await copy()).toMatchObject({ text: `${START}OF ANOTHER WINDOW\n`, dirty: true });
});

test('unsaved text that comes back a second time takes the place of what this window made the working copy the first time', async ({ page }) => {
  await leaveUnsaved(page);
  await comeBack(page);
  await expect.poll(async () => (await copy()).text).toBe(MINE);
  await setSrc(page, `${MINE}MORE\n`);
  await expect.poll(async () => (await kept(page))?.text).toBe(`${MINE}MORE\n`);
  await comeBack(page, `${MINE}MORE\n`);
  await expect.poll(async () => (await copy()).text).toBe(`${MINE}MORE\n`);
});

test('a write clears the working copy only when it is still the text that came back', async ({ page }) => {
  await leaveUnsaved(page);
  await comeBack(page);
  await expect.poll(async () => (await copy()).dirty).toBe(true);
  // another window writes the working copy after this one looked at it and before it takes it back
  await page.route('**/api/wc/revert', async (route) => { await setCopy(`${START}OF ANOTHER WINDOW\n`); await route.continue(); });
  const taken = page.waitForResponse((r) => r.url().includes('/api/wc/revert'));
  await write(page);
  expect((await taken).status()).toBe(409);
  await wrote(page).toBe(FILE);
  expect(await copy()).toMatchObject({ text: `${START}OF ANOTHER WINDOW\n`, dirty: true });
});

// two windows with the same text: that text is no sign of who made the working copy, only its version is
test('a working copy with the same text that another window made is not taken for the one of this window', async ({ page }) => {
  await leaveUnsaved(page);
  await setCopy(MINE);   // another window (or an assistant) made it, with the very same text
  const theirs = await copy();
  await comeBack(page);
  await page.waitForLoadState('networkidle');
  expect((await kept(page) as unknown as { copied?: object })?.copied).toBeUndefined();
  await write(page);
  await wrote(page).toBe(FILE);
  expect(await copy()).toMatchObject({ text: MINE, version: theirs.version });   // it is still there for the window that made it
});

test('a write takes back only the working copy that this window made, not a later one with the same text', async ({ page }) => {
  await leaveUnsaved(page);
  await comeBack(page);
  await expect.poll(async () => (await copy()).dirty).toBe(true);
  await setCopy('something else\n');
  await setCopy(MINE);   // of another window now, though it reads the same
  const theirs = await copy();
  await write(page);
  await wrote(page).toBe(FILE);
  expect(await copy()).toMatchObject({ text: MINE, version: theirs.version });
});

test('unsaved text is not the working copy of a file that another window saved while it came back', async ({ page }) => {
  await leaveUnsaved(page);
  // saved between the reading of the file by the editor and its look at the working copy
  await page.route('**/api/wc?path=**', async (route) => { await elsewhere(THEIRS); await route.continue(); }, { times: 1 });
  await comeBack(page);
  await expect(page.locator('#toast')).toContainText('was changed since you made them');
  expect(await copy()).toMatchObject({ text: THEIRS, dirty: false });
  await write(page);
  await expect(question(page)).toContainText('THEIRS');
});

test('unsaved text is not the working copy of a file that another window saved right before the write of the copy', async ({ page }) => {
  await leaveUnsaved(page);
  await page.route('**/api/wc', async (route) => { await elsewhere(THEIRS); await route.continue(); }, { times: 1 });   // only the PUT has no path in its address
  await comeBack(page);
  await expect(page.locator('#toast')).toContainText('was changed since you made them');
  expect(await copy()).toMatchObject({ text: THEIRS, dirty: false });
  expect(await inFile()).toBe(THEIRS);
});
