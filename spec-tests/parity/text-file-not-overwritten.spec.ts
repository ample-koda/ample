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
