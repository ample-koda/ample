import { test, expect, type Page } from '@playwright/test';
import { api, freshServerPerTest, node, openApp } from '../../web/tests/support';

// A name that is being typed on the board belongs to the project, the song and the module it was started in. Another one with a block of the same name
// does not get it, not when the board is drawn again and not when the field is left.
const MODULE = 'ample 3\nmodule inner version 1.0\noutput audio target.audio\n\nmidi-clip clip at 1 for 1 {\n  notes 1:0:1:60:80\n}\n'
  + 'gm target at 1 for 1 {\n  from clip.notes -> notes\n  program 0\n}\n';
const song = (tempo: number) => `composition "x" { ample 3  tempo ${tempo}  master-seed 3 }\nmidi-clip chords at 1 for 4 {\n  notes 1:0:1:45:96\n}\n`
  + 'bass target at 1 for 4 {\n  from chords.notes -> notes\n}\nuse inner@1.0 as part {\n}\n';
freshServerPerTest({ song: song(100), files: { 'other.amplet': song(120), 'modules/inner.module': MODULE } });

const field = (page: Page) => page.getByRole('textbox', { name: 'Rename block' });
const texts = async () => [
  (await api('/api/doc?path=song.amplet')).text, (await api('/api/doc?path=other.amplet')).text, (await api('/api/module/doc?path=modules/inner.module')).text];

// each goes to another place with the field still in use, as an answer that comes in late or another part of the app does
const PLACES: Record<string, (page: Page) => Promise<unknown>> = {
  document: (page) => page.evaluate(async () => { const s = await import('/app/store.js'); await s.openDoc('other.amplet'); }),
  module: (page) => page.evaluate(async () => { const s = await import('/app/store.js'); await s.enterModule(s.current().nodes.find((n: any) => n.isModule)); }),
  project: async (page) => {
    await page.route('**/api/project', async (route) => {
      const r = await route.fetch();
      await route.fulfill({ response: r, json: { ...await r.json(), id: 'another-project' } });
    });
    await page.evaluate(async () => { const s = await import('/app/store.js'); await s.loadProject(); });
  },
};

test.beforeEach(async ({ page }) => {
  await openApp(page, { reset: false });
  await page.evaluate(async () => { const s = await import('/app/store.js'); if (s.S.path !== 'song.amplet') await s.openDoc('song.amplet'); });
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await node(page, 'target').locator('.nh .t').dblclick();
  await expect(field(page)).toBeFocused();
  await page.keyboard.type('half');
});

for (const [what, go] of Object.entries(PLACES)) {
  test(`a half name does not go along to another ${what} with a block of the same name`, async ({ page }) => {
    const before = await texts();
    await go(page);
    await expect(node(page, 'target')).toBeVisible();
    await expect(field(page)).toHaveCount(0);
    await page.keyboard.press('Enter');
    await expect(node(page, 'target')).toBeVisible();
    expect(await texts()).toEqual(before);
  });
}

test('a field that is left after the place changed, and before the board is drawn, writes nothing', async ({ page }) => {
  const before = await texts();
  await page.evaluate(async () => {
    const { S } = await import('/app/store.js'), field = document.querySelector<HTMLInputElement>('.node-title-editor')!;
    const doc = await (await import('/app/api.js')).api.get('/api/doc?path=other.amplet');
    S.path = 'other.amplet';   // as openDoc does, before it draws
    S.doc = doc;
    field.blur();
  });
  await expect(field(page)).toHaveCount(0);
  await page.waitForLoadState('networkidle');
  expect(await texts()).toEqual(before);
});

test('an ordinary redraw keeps the name, in a song and in a module', async ({ page }) => {
  const draw = () => page.evaluate(async () => { const s = await import('/app/store.js'); s.notify(); (await import('/app/canvas.js')).renderGraph(); });
  await draw();
  await expect(field(page)).toBeFocused();
  await page.keyboard.type('way');
  await page.keyboard.press('Enter');
  await expect(node(page, 'halfway')).toBeVisible();
  await PLACES.module(page);
  await node(page, 'target').locator('.nh .t').dblclick();
  await page.keyboard.type('in');
  await draw();
  await expect(field(page)).toHaveValue('in');
  await page.keyboard.type('side');
  await page.keyboard.press('Enter');
  await expect(node(page, 'inside')).toBeVisible();
  expect((await texts())[2]).toContain('gm inside at 1');
});
