import { expect, test, type Page } from '@playwright/test';
import { api, bottomTab, freshServer, openApp, state } from '../../web/tests/support';

// The song edits (docs/song-edits.md) when the answers are slow and another tab writes too. The page is driven through its own store, so that two edits
// really start before the first answer is there; an answer is held back until the test lets it go, never for a time.
freshServer();

const song = `composition "slow" { ample 3  tempo 120  master-seed 7 }

drums a at 1 for 2 {
}
drums b at 1 for 2 {
}

view {
  section "One" at 1 for 4
  section "Two" at 5 for 4
  section "Three" at 9 for 4
  group g1 {
    member a
    member b
  }
}
`;
type Op = Record<string, unknown>;
type Slow = { arrived: Promise<void>; letGo: () => void };

const text = async (page: Page) => (await state(page)).text as string;
const names = (t: string) => [...t.matchAll(/section "(\w+)"/g)].map((m) => m[1]).join(' ');
const edits = (page: Page, lists: Op[][]) => page.evaluate(async (all) => {
  const store = await import('/app/store.js' as string);
  return (await Promise.all(all.map((ops) => store.songEdits(ops)))).map((made) => !!made);
}, lists);
const step = (page: Page, what: 'undo' | 'redo') => page.evaluate(async (name) => { await (await import('/app/store.js' as string))[name](); }, what);
const other = async (change: (t: string) => string) => {
  const doc = await api('/api/doc?path=song.amplet');
  return api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text: change(doc.text), baseVersion: doc.version } });
};

/** Holds the first answer of the song edits back; the server has made the edit when `arrived` is done. */
async function slow(page: Page): Promise<Slow> {
  let letGo = () => {}, here = () => {}, first = true;
  const go = new Promise<void>((done) => { letGo = done; }), arrived = new Promise<void>((done) => { here = done; });
  await page.route('**/api/doc/song-edits', async (route) => {
    const response = await route.fetch();
    if (first) { first = false; here(); await go; }
    await route.fulfill({ response });
  });
  return { arrived, letGo: () => letGo() };
}

test.beforeEach(async ({ page }) => {
  await openApp(page);
  await other(() => song);
  await expect.poll(() => text(page)).toBe(song);
});

test('song edits: a remove that is asked twice before the answer takes one section, and the person is told', async ({ page }) => {
  const held = await slow(page);
  const both = edits(page, [[{ type: 'view.section-remove', index: 0 }], [{ type: 'view.section-remove', index: 0 }]]);
  await held.arrived;
  held.letGo();
  expect(await both).toEqual([true, false]);
  expect(names(await text(page))).toBe('Two Three');
  await expect(page.getByText('The song changed while this change was on its way').first()).toBeVisible();
  expect((await api('/api/doc?path=song.amplet')).text).toBe(await text(page));
});

test('song edits: a section that is chosen in a menu is not another one when the song changed before the click', async ({ page }) => {
  await bottomTab(page, 'arr');
  await page.locator('#arr .arr-section', { hasText: 'Two' }).first().click({ button: 'right' });
  await other((t) => t.replace('  section "One" at 1 for 4\n', ''));
  await expect.poll(async () => names(await text(page))).toBe('Two Three');
  await page.locator('#menu .menu-item-with-icon', { hasText: 'Remove section' }).evaluate((e) => (e as HTMLElement).click());
  await expect(page.getByText('The song changed while this change was on its way').first()).toBeVisible();
  expect(names(await text(page))).toBe('Two Three');
});

test('song edits: edits by name queue behind a slow answer, each is one step of Undo and Redo', async ({ page }) => {
  const held = await slow(page);
  const all = edits(page, [
    [{ type: 'view.rename-group', group: 'g1', title: 'Beat' }], [{ type: 'view.expand', group: 'g1', on: true }], [{ type: 'view.ungroup', group: 'nobody' }],
  ]);
  await held.arrived;
  const undone = step(page, 'undo');   // asked while the first answer is still on its way: it takes back the last edit, not the one before it
  held.letGo();
  expect(await all).toEqual([true, true, false]);
  await undone;
  const beat = await text(page);
  expect(beat).toContain('title "Beat"');
  await step(page, 'redo');
  const shown = await text(page);
  expect(shown).not.toBe(beat);
  await step(page, 'undo');
  expect(await text(page)).toBe(beat);
  await step(page, 'undo');
  expect(await text(page)).toBe(song);
  expect((await api('/api/doc?path=song.amplet')).text).toBe(song);
});

test('song edits: a refused list changes nothing and is no step of Undo', async ({ page }) => {
  expect(await edits(page, [[{ type: 'view.expand', group: 'g1', on: false }, { type: 'view.ungroup', group: 'nobody' }, { type: 'no.such' }]])).toEqual([false]);
  expect(await text(page)).toBe(song);
  expect(await page.evaluate(async () => (await import('/app/store.js' as string)).S.undo.length)).toBe(0);
});

test('song edits: the page reads what another tab wrote while an answer was on its way, and the next edit is made on it', async ({ page }) => {
  const held = await slow(page);
  const first = edits(page, [[{ type: 'view.rename-group', group: 'g1', title: 'Beat' }], [{ type: 'view.expand', group: 'g1', on: false }]]);
  await held.arrived;
  await other((t) => t.replace('tempo 120', 'tempo 98'));
  // the event of the other tab is here before the answer: the page may not forget it
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js' as string)).quiet.missed?.version ?? 0)).toBeGreaterThan(0);
  const version = (await api('/api/doc?path=song.amplet')).version;
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js' as string)).quiet.missed?.version ?? 0)).toBe(version);
  held.letGo();
  expect(await first).toEqual([true, true]);
  const now = await text(page);
  expect(now).toContain('tempo 98');
  expect(now).toContain('title "Beat"');
  expect((await api('/api/doc?path=song.amplet')).text).toBe(now);
});
