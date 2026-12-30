import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

// A proposal with other files comes in whole, or not at all and with the reason (plan/koda, KP-102).
freshServer({ files: { 'a.txt': 'a as it was\n', 'b.txt': 'b as it was\n' } });
const workingOf = async (path: string) => (await api(`/api/wc?path=${path}`)).text as string;

const type = (page: Page) => page.evaluate(async () => {
  const { S, applyText } = await import('/app/store.js' as string);
  await applyText(`${S.doc.text}\n# typed\n`);
});

/** Keeps a proposal of two text files and gives what Koda says about it. */
async function keep(page: Page, options: { stale?: string[]; song?: string; meanwhile?: (p: Page) => Promise<void> } = {}) {
  const calls: string[] = [];
  const changes = [...(options.song ? ['song.amplet'] : []), 'a.txt', 'b.txt'].map((path) => ({ path, diff: '+x\n' }));
  await page.route('**/api/ai/sessions', (route) => route.fulfill({ json: { id: 's1', title: 'Koda' } }));
  await page.route('**/api/ai/tasks', (route) => route.fulfill({ json: { id: 't1', status: 'queued' } }));
  await page.route(/\/api\/ai\/tasks\/t1(\?.*)?$/, (route) => route.fulfill({
    json: { id: 't1', status: 'ready', summary: 'Two notes.', staleFiles: options.stale ?? [], changes },
  }));
  await page.route('**/api/ai/tasks/t1/text?**', (route) => {
    const path = new URL(route.request().url()).searchParams.get('path');
    return route.fulfill({ json: { path, text: path === 'song.amplet' ? options.song : `${path} from Koda\n` } });
  });
  for (const act of ['accept', 'reject']) {
    await page.route(`**/api/ai/tasks/t1/${act}`, (route) => { calls.push(act); return route.fulfill({ json: {} }); });
  }
  await page.evaluate(async () => {
    const { serverBackend } = await import('/app/koda-server.js' as string);
    (window as any).__result = await serverBackend.run({ kind: 'song' }, 'write two notes');
  });
  await options.meanwhile?.(page);
  const said = await page.evaluate(() => (window as any).__result.apply().then(() => 'in', (e: Error) => e.message));
  const drafts = await page.evaluate(() => Object.keys(localStorage).filter((k) => k.startsWith('ample.source-draft:') && /[ab]\.txt$/.test(k)).length);
  return { said, calls, drafts };
}

test('a file that changed since is not replaced, and the reason is said', async ({ page }) => {
  await openApp(page);
  const { said, calls, drafts } = await keep(page, { stale: ['b.txt'] });
  expect(said).toContain('b.txt changed since');
  expect(drafts).toBe(0);
  expect(calls).toEqual([]);
  expect(await workingOf('a.txt')).toBe('a as it was\n');
});

test('when the second file fails, the first is put back', async ({ page }) => {
  await openApp(page);
  await page.route('**/api/wc', (route) => (route.request().method() === 'PUT' && route.request().postData()?.includes('b.txt from Koda')
    ? route.fulfill({ status: 500, json: { detail: 'the disk is full' } }) : route.continue()));
  const { said, calls, drafts } = await keep(page);
  expect(said).toContain('b.txt could not come into the editor');
  expect(said).toContain('the disk is full');
  expect(said).toContain('Nothing was changed');
  expect(drafts).toBe(0);
  expect(calls).toEqual([]);   // not taken over by another way in silence, and the proposal is still there
  expect(await workingOf('a.txt')).toBe('a as it was\n');
});

test('what is put back is only what this window put in: another window can have the very same text', async ({ page }) => {
  await openApp(page);
  await page.route('**/api/wc', async (route) => {
    if (route.request().method() !== 'PUT' || !route.request().postData()?.includes('b.txt from Koda')) return route.continue();
    for (const text of ['typed elsewhere\n', 'a.txt from Koda\n']) {   // another window, after the first file went in
      const { version } = await api('/api/wc?path=a.txt');
      await api('/api/wc', { method: 'PUT', body: { path: 'a.txt', text, baseVersion: version } });
    }
    return route.fulfill({ status: 500, json: { detail: 'the disk is full' } });
  });
  const { said } = await keep(page);
  expect(said).toContain('b.txt could not come into the editor');
  expect(await workingOf('a.txt')).toBe('a.txt from Koda\n');
});

test('a proposal of other files only goes in next to what was typed in the song', async ({ page }) => {
  await openApp(page);
  const { said, drafts } = await keep(page, { meanwhile: type });
  expect(said).toBe('in');   // the proposal does not touch the song
  expect(drafts).toBe(2);
  expect((await api('/api/doc?path=song.amplet')).text).toContain('# typed');
  expect(await workingOf('a.txt')).toBe('a.txt from Koda\n');
});

test('a proposal for the song and other files does not replace what was typed since', async ({ page }) => {
  await openApp(page);
  const song = `${(await api('/api/doc?path=song.amplet')).text}\n# a room\n`;
  const { said, calls, drafts } = await keep(page, { song, meanwhile: type });
  expect(said).toContain('The song changed since');
  expect(drafts).toBe(0);
  expect(calls).toEqual([]);
  const now = (await api('/api/doc?path=song.amplet')).text;
  expect(now).toContain('# typed');
  expect(now).not.toContain('# a room');
});
