import { test, expect, type Page } from '@playwright/test';
import { api, freshServerPerTest, openApp } from '../../web/tests/support';

// A proposal of Koda that comes in, or is taken back, never replaces newer work of another tab or window: a recovery draft (the tabs share the storage), unsaved
// text on the server, a file that was made in the meantime. Two pages of one browser on one project, and the real routes of the server.
freshServerPerTest({ files: { 'a.txt': 'a as it was\n', 'b.txt': 'b as it was\n' } });

const workingOf = async (path: string) => (await api(`/api/wc?path=${path}`)).text as string;
const exists = async (path: string) => ((await api('/api/project/files')) as { path: string }[]).some((f) => f.path === path);
const draftOf = (page: Page, path: string) => page.evaluate(async (file) => {
  const { S } = await import('/app/store.js' as string);
  const { getRecoveryDraft } = await import('/lib/recovery-drafts.mjs' as string);
  return getRecoveryDraft(localStorage, S.project.id, file)?.text ?? null;
}, path);
/** What the editor of a tab does when the person types in a file: it writes its draft. */
const typeIn = (page: Page, path: string, text: string) => page.evaluate(async ([file, typed]) => {
  const { S } = await import('/app/store.js' as string);
  const { saveRecoveryDraft } = await import('/lib/recovery-drafts.mjs' as string);
  saveRecoveryDraft(localStorage, S.project.id, file, typed, '', Date.now());
}, [path, text]);

/** Keeps a proposal of these text files in this page and gives what Koda says about it. The write of the working copy of `failAt` fails, after `meanwhile` ran. */
async function keep(page: Page, paths: string[], options: { failAt?: string; meanwhile?: () => Promise<void>; afterRead?: () => Promise<void> } = {}) {
  let applying = false;   // afterRead runs once, when the proposal asks for the task again after it read the files
  await page.route('**/api/ai/sessions', (route) => route.fulfill({ json: { id: 's1', title: 'Koda' } }));
  await page.route('**/api/ai/tasks', (route) => route.fulfill({ json: { id: 't1', status: 'queued' } }));
  await page.route(/\/api\/ai\/tasks\/t1(\?.*)?$/, async (route) => {
    if (applying && options.afterRead) {
      const run = options.afterRead;
      options.afterRead = undefined;
      await run();
    }
    return route.fulfill({ json: { id: 't1', status: 'ready', summary: 'Notes.', staleFiles: [], changes: paths.map((path) => ({ path, diff: '+x\n' })) } });
  });
  await page.route('**/api/ai/tasks/t1/text?**', (route) => {
    const path = new URL(route.request().url()).searchParams.get('path');
    return route.fulfill({ json: { path, text: `${path} from Koda\n` } });
  });
  for (const act of ['accept', 'reject']) await page.route(`**/api/ai/tasks/t1/${act}`, (route) => route.fulfill({ json: {} }));
  await page.route('**/api/wc', async (route) => {
    if (route.request().method() !== 'PUT' || !options.failAt || !route.request().postData()?.includes(`${options.failAt} from Koda`)) return route.continue();
    await options.meanwhile?.();
    return route.fulfill({ status: 500, json: { detail: 'the disk is full' } });
  });
  await page.evaluate(async () => {
    const { serverBackend } = await import('/app/koda-server.js' as string);
    (window as any).__result = await serverBackend.run({ kind: 'song' }, 'write notes');
  });
  applying = true;
  return page.evaluate(() => (window as any).__result.apply().then(() => 'in', (e: Error) => e.message));
}

test('what the other tab typed after Koda wrote its draft stays when the proposal is taken back', async ({ page, context }) => {
  await openApp(page);
  const other = await context.newPage();
  await openApp(other, { reset: false });
  const said = await keep(page, ['a.txt', 'b.txt'], { failAt: 'b.txt', meanwhile: () => typeIn(other, 'a.txt', 'typed in the other tab') });
  expect(said).toContain('b.txt could not come into the editor');
  expect(await draftOf(other, 'a.txt')).toBe('typed in the other tab');   // before: removed, as if it were the draft of the proposal
  expect(await draftOf(page, 'a.txt')).toBe('typed in the other tab');
  expect(await workingOf('a.txt')).toBe('a as it was\n');
});

test('what the other tab typed just before the proposal came in is not written over', async ({ page, context }) => {
  await openApp(page);
  const other = await context.newPage();
  await openApp(other, { reset: false });
  // the other tab types after this page read the files and their drafts, and before it writes
  const said = await keep(page, ['a.txt'], { afterRead: () => typeIn(other, 'a.txt', 'typed in the other tab') });
  expect(said).toContain('unsaved text of another tab');
  expect(said).toContain('Nothing was changed');
  expect(await draftOf(other, 'a.txt')).toBe('typed in the other tab');   // before: replaced by the draft of the proposal
  expect(await workingOf('a.txt')).toBe('a as it was\n');
});

test('a new file of a proposal that fails later is taken away again, and one that another window typed in stays', async ({ page }) => {
  await openApp(page);
  const said = await keep(page, ['new.txt', 'b.txt'], { failAt: 'b.txt' });
  expect(said).toContain('Nothing was changed');
  expect(await exists('new.txt')).toBe(false);

  await page.unrouteAll({ behavior: 'wait' });
  const again = await keep(page, ['kept.txt', 'b.txt'], { failAt: 'b.txt', meanwhile: async () => {
    // another window writes the file that was just made
    await api('/api/file', { method: 'PUT', body: { path: 'kept.txt', text: 'saved by another window\n' } });
  } });
  expect(again).toContain('Look at kept.txt');
  expect(await exists('kept.txt')).toBe(true);
  expect((await api('/api/file?path=kept.txt')).text).toBe('saved by another window\n');
});

test('a file that another window made in the meantime, empty and with unsaved text, is not taken for a new one', async ({ page }) => {
  await openApp(page);
  // the page has read its list; then another window makes notes.txt and types in it
  await page.route('**/api/project/files', async (route) => {
    const response = await route.fetch();
    const listed = await response.json();
    await api('/api/file/new', { method: 'POST', body: { path: 'notes.txt' } });
    const copy = await api('/api/wc?path=notes.txt');
    await api('/api/wc', { method: 'PUT', body: { path: 'notes.txt', text: 'typed in another window', baseVersion: copy.version } });
    return route.fulfill({ response, json: listed });
  }, { times: 1 });
  const said = await keep(page, ['notes.txt']);
  expect(said).toContain('it was made in the meantime');
  expect(said).toContain('Nothing was changed');
  expect(await workingOf('notes.txt')).toBe('typed in another window');   // before: replaced by the proposal, because the file on the disk was empty
});
