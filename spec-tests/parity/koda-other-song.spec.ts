import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

// A result of Koda belongs to the song it was asked in, and to the text of then (plan/koda, KP-100 and KP-101).
const OTHER = 'composition "other" { ample 4  tempo 100  master-seed 17 }\nmidi-clip other {\n  chords Dm\n  bars 2\n}\n';
freshServer({ files: { 'zz-other.amplet': OTHER } });
const textOf = async (path: string) => (await api(`/api/doc?path=${path}`)).text as string;

/** A task of the assistant that the test ends itself: `state.status` is what the next look at it says. */
async function task(page: Page) {
  const state = { status: 'running', proposed: '', stale: true, calls: [] as string[] };
  await page.route('**/api/ai/sessions', (route) => route.fulfill({ json: { id: 's1', title: 'Koda' } }));
  await page.route('**/api/ai/tasks', (route) => route.fulfill({ json: { id: 't1', status: 'queued' } }));
  await page.route(/\/api\/ai\/tasks\/t1(\?.*)?$/, (route) => route.fulfill({
    json: { id: 't1', status: state.status, summary: 'A room.', changes: [{ path: 'song.amplet', diff: '--- a\n+++ b\n+# a room\n' }] },
  }));
  await page.route('**/api/ai/tasks/t1/text?**', (route) => route.fulfill({ json: { path: 'song.amplet', text: state.proposed } }));
  for (const act of ['accept', 'reject', 'rebase', 'cancel']) {
    await page.route(`**/api/ai/tasks/t1/${act}`, (route) => { state.calls.push(act); return route.fulfill({ json: { stale: state.stale, song: 'song.amplet', songText: null } }); });
  }
  return state;
}

async function ask(page: Page) {
  await page.locator('#btn-koda').click();
  await expect(page.locator('#koda-layer .bub')).toBeVisible();
  await page.keyboard.press('Escape');
  await page.locator('.node').first().click();
  await page.keyboard.press('Control+k');
  await page.locator('#koda-layer .bub.k-menu').getByRole('button', { name: 'Do this…' }).click();
  await page.locator('#koda-layer .bub.k-choice input').fill('put a room after it');
  await page.keyboard.press('Enter');
  await expect(page.locator('#koda-layer .bub.k-thought')).toBeVisible();
}

const type = (page: Page, line: string) => page.evaluate(async (l) => {
  const { S, applyText } = await import('/app/store.js' as string);
  await applyText(`${S.doc.text}\n${l}\n`);
}, line);

test('a question that is still worked on is let go when another song is opened', async ({ page }) => {
  await openApp(page);
  const state = await task(page);
  state.proposed = `${await textOf('song.amplet')}\n# a room\n`;
  await ask(page);
  await page.evaluate(() => document.dispatchEvent(new CustomEvent('ample:open', { detail: 'zz-other.amplet' })));
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE?.path)).toBe('zz-other.amplet');
  state.status = 'ready';
  await expect.poll(() => state.calls).toEqual(['cancel']);   // the page lets a question go when another song is opened
  await expect(page.locator('#koda-layer .bub.k-draft')).toHaveCount(0);
  expect(await textOf('zz-other.amplet')).toBe(OTHER);
});

test('a proposal on the table is not put in a song that was opened after it', async ({ page }) => {
  await openApp(page);
  const state = await task(page);
  state.proposed = `${await textOf('song.amplet')}\n# a room\n`;
  const refused = await page.evaluate(async (other) => {
    const { serverBackend } = await import('/app/koda-server.js' as string);
    const { S } = await import('/app/store.js' as string);
    const going = serverBackend.run({ kind: 'song' }, 'a room');
    (window as any).__go = async () => {
      const result = await going;
      document.dispatchEvent(new CustomEvent('ample:open', { detail: other }));
      while (S.path !== other || S.doc?.path !== other) await new Promise((done) => { requestAnimationFrame(done); });
      const says: string[] = [];
      for (const act of [() => result.apply(), () => result.applyPartial(result.proposed)]) await act().then(() => says.push('in'), (e: Error) => says.push(e.message));
      return says;
    };
    return true;
  }, 'zz-other.amplet');
  expect(refused).toBe(true);
  state.status = 'ready';
  const says = await page.evaluate(() => (window as any).__go());
  for (const said of says) expect(said).toContain('This proposal is for song.amplet');
  expect(await textOf('zz-other.amplet')).toBe(OTHER);
  expect(state.calls).toEqual([]);
});

test('what was typed while Koda worked is not replaced by its proposal', async ({ page }) => {
  await openApp(page);
  const state = await task(page);
  state.proposed = `${await textOf('song.amplet')}\n# a room\n`;
  await ask(page);
  await type(page, '# typed meanwhile');
  state.status = 'ready';
  const draft = page.locator('#koda-layer .bub.k-draft');
  await expect(draft).toBeVisible({ timeout: 10000 });
  expect(state.calls).toEqual(['rebase']);   // it could not be brought up to date (stale stays true)
  await draft.evaluate((bubble) => Promise.all(bubble.getAnimations().map((a) => a.finished)));   // it grows while it opens: a click before the end lands beside the button
  await draft.getByRole('button', { name: /Yes, keep it|Let.s go/ }).first().click({ force: true });
  await expect(page.locator('#koda-layer .bub.k-draft')).toHaveCount(0);
  expect(await textOf('song.amplet')).toContain('# typed meanwhile');
  expect(await textOf('song.amplet')).not.toContain('# a room');
  expect(state.calls).not.toContain('accept');
});

test('a conversation that ends after another song was opened is not carried to it', async ({ page }) => {
  await openApp(page);
  const state = await task(page);
  const before = await textOf('song.amplet');
  let asked = () => {}, answer = () => {};
  const isAsked = new Promise<void>((done) => { asked = done; }), mayAnswer = new Promise<void>((done) => { answer = done; });
  await page.route('**/api/ai/tasks/t1/text?**', async (route) => {
    asked();
    await mayAnswer;
    await route.fulfill({ json: { path: 'song.amplet', text: `${before}\n# a room\n` } });
  });
  await page.evaluate(async () => {
    const { serverBackend, setBare } = await import('/app/koda-server.js' as string);
    setBare(true);
    (window as any).__going = serverBackend.run({ kind: 'song' }, 'a room');
  });
  await isAsked;
  await page.evaluate(async (other) => {
    const { S } = await import('/app/store.js' as string);
    document.dispatchEvent(new CustomEvent('ample:open', { detail: other }));
    while (S.path !== other || S.doc?.path !== other) await new Promise((done) => { requestAnimationFrame(done); });
  }, 'zz-other.amplet');
  state.status = 'ready';
  answer();
  await page.evaluate(() => (window as any).__going);
  expect(await textOf('zz-other.amplet')).toBe(OTHER);
  expect(await page.evaluate(async () => (await import('/app/koda-server.js' as string)).serverBackend.hanging())).toBe(false);
});
