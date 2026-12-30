import { expect, test, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// Turning the phone (D4) keeps the song, the view, the chosen block, the place in the view and what plays.
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

const STANDING = { width: 390, height: 844 }, LYING = { width: 844, height: 390 };
const run = <T,>(page: Page, code: string) => page.evaluate(`(async () => { ${code} })()`) as Promise<T>;
const state = (page: Page) => run<{ view: string; chosen: string | null; path: string; text: string; part: string }>(page, `
  const { S } = await import('/app/store.js'); const { V } = await import('/app/views.js');
  return { view: V.mode, chosen: S.sel, path: S.path, text: S.doc.text, part: document.querySelector('#phone-nav [aria-current]')?.dataset.place ?? '' };`);
const goTo: Record<string, string> = {
  rack: "(await import('/app/nectar-layout.js')).showPart('rack')",
  playlist: "(await import('/app/nectar-layout.js')).showPart('playlist')",
  mixer: "(await import('/app/nectar-layout.js')).showPart('mixer')",
  roll: "await (await import('/app/roll-views.js')).openRollFor()",
  blocks: "(await import('/app/views.js')).setView('blocks')",
  source: "(await import('/app/views.js')).setView('src')",
};

for (const [from, to] of [[STANDING, LYING], [LYING, STANDING]]) {
  for (const place of Object.keys(goTo)) {
    test(`turning from ${from.width} to ${to.width} wide keeps the ${place}, the chosen block and the song`, async ({ page }) => {
      await page.setViewportSize(from);
      await run(page, goTo[place]);
      await run(page, "const s = await import('/app/store.js'); s.select('bass')");
      await page.waitForTimeout(300);
      const before = await state(page);
      await page.setViewportSize(to);
      await expect(page.locator('body')).toHaveAttribute('data-frame', to === LYING ? 'rail' : 'bar');
      await page.waitForTimeout(300);
      const after = await state(page);
      expect({ ...after, part: '' }).toEqual({ ...before, part: '' });
      if (before.part && after.part !== 'more') expect(['', before.part]).toContain(after.part);
    });
  }
}

test('what plays goes on playing while the phone is turned', async ({ page }) => {
  await run(page, "(await import('/app/arrangement.js')).previewSong()");
  const playing = () => run<{ playing: boolean; time: number }>(page, "const s = (await import('/app/player.js')).playerState(); return { playing: s.playing, time: s.time };");
  await expect.poll(async () => (await playing()).playing, { timeout: 30_000 }).toBe(true);
  for (const size of [LYING, STANDING]) {
    const at = (await playing()).time;
    await page.setViewportSize(size);
    await expect.poll(async () => (await playing()).time, { timeout: 10_000 }).toBeGreaterThan(at);
    expect((await playing()).playing).toBe(true);
  }
});

// the place in the view: what was in the middle of the work is still in sight
for (const [from, to] of [[STANDING, LYING], [LYING, STANDING]]) {
  const turned = `turning from ${from.width} to ${to.width} wide`;
  const turn = async (page: Page) => {
    await page.setViewportSize(to);
    await expect(page.locator('body')).toHaveAttribute('data-frame', to === LYING ? 'rail' : 'bar');
    await page.waitForTimeout(600);
  };

  test(`${turned} keeps the chosen block of the board in sight`, async ({ page }) => {
    await page.setViewportSize(from);
    await run(page, goTo.blocks);
    await run(page, "const s = await import('/app/store.js'); s.select('master'); (await import('/app/canvas.js')).focusNode(s.current().nodes.find((n) => n.id === 'master'))");
    await page.waitForTimeout(600);
    await expect(page.locator('#cv .node[data-id="master"]')).toBeInViewport({ ratio: 0.9 });
    await turn(page);
    await expect(page.locator('#cv .node[data-id="master"]')).toBeInViewport({ ratio: 0.9 });
  });

  test(`${turned} keeps the caret of the source in sight`, async ({ page }) => {
    await page.setViewportSize(from);
    await run(page, goTo.source);
    await expect(page.locator('#se-cm .cm-content')).toContainText('master');
    await run(page, `const ta = document.querySelector('#se-ta'); const at = ta.value.lastIndexOf('master'); ta.focus(); ta.setSelectionRange(at, at + 6);
      document.querySelector('#se-cm .cm-scroller').scrollTop = 1e6`);
    await page.waitForTimeout(400);
    const caret = () => run<{ at: number; seen: boolean }>(page, `const ta = document.querySelector('#se-ta'), box = document.querySelector('#se-cm .cm-scroller').getBoundingClientRect();
      const r = ta.lineBox(ta.value.slice(0, ta.selectionStart).split('\\n').length - 1); return { at: ta.selectionStart, seen: Boolean(r) && r.top >= box.top - 2 && r.bottom <= box.bottom + 2 };`);
    const before = await caret();
    expect(before.seen).toBe(true);
    await turn(page);
    expect(await caret()).toEqual(before);
  });

  test(`${turned} keeps the bar of the playlist that was in view`, async ({ page }) => {
    await page.setViewportSize(from);
    await run(page, goTo.playlist);
    const scroller = page.locator('.pl-scroll').first();
    await expect(scroller).toBeVisible();
    // wider bars, so that there is something to scroll to in both positions
    for (let i = 0; i < 6; i++) await page.getByRole('button', { name: 'Wider bars' }).first().dispatchEvent('click');
    await page.waitForTimeout(400);
    await scroller.evaluate((node) => { node.scrollLeft = 120; });
    await page.waitForTimeout(300);
    expect(await scroller.evaluate((node) => node.scrollLeft)).toBe(120);
    await turn(page);
    const [left, most] = await page.locator('.pl-scroll').first().evaluate((node) => [node.scrollLeft, node.scrollWidth - node.clientWidth]);
    expect(Math.abs(left - Math.min(120, most))).toBeLessThanOrEqual(2);
  });
}
