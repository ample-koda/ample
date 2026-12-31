import { test, expect } from '@playwright/test';
import { freshServer, openApp, srcText, state } from '../../web/tests/support';

// The typed text of a song goes into the song by itself, and that takes a moment. What is changed in that moment was taken for text the song already had: the next message put the older
// text back in the editor, and the change was gone for good. Seen as a red menu-source.spec.ts on a slow computer (2026-12-31).
freshServer();
const SONG = `composition "demo" { ample 1  tempo 92  master-seed 424242 }
lyrics words {
  lang nl
}
ai-voice lead at 9 for 8 as "chorus voice" lock {
  voice anna
  lm_seed 3297468772
  guidance 1
  from words.words -> lyrics
}
`;

test('a change that is made while the text goes into the song stays, and goes into the song too', async ({ page }) => {
  await openApp(page);
  await page.click('#vs-source');
  await expect.poll(() => srcText(page)).toMatch(/composition/);
  // the second write of the text (the one 1.5 s after typing) stays on its way until the change is made, and the writes after it take a moment
  let writes = 0, answer = () => {};
  const held = new Promise<void>((done) => { answer = done; });
  await page.route('**/api/doc', async (route) => {
    if (route.request().method() !== 'PUT') return route.continue();
    const mine = ++writes;
    if (mine === 2) await held;
    if (mine > 2) await new Promise((done) => { setTimeout(done, 1000); });
    return route.continue();
  });
  await page.locator('#se-cm .cm-content').fill(SONG);
  await expect.poll(() => writes, { timeout: 15000 }).toBe(2);
  await page.locator('#se-prob [data-code="L009"]').click({ button: 'right' });
  await page.locator('#menu').getByText('Disable L009 for this block', { exact: true }).click();
  await expect.poll(() => srcText(page)).toContain('# ample-ignore L009');
  answer();
  await expect.poll(async () => (await state(page)).text, { timeout: 15000 }).toContain('# ample-ignore L009');
  expect(await srcText(page)).toContain('# ample-ignore L009');
});
