import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// NT18 part 2 and NT19b through the real path: a clip whose notes are a pipeline of another clip (the server gives the notes and their steps), its read-only roll,
// a click on a generated note, and Alt+A. Both were unreachable before: the server fallback gave no steps and a read-only roll selected nothing.
const SONG = [
  'composition "why" { ample 1  tempo 120  master-seed 1 }',
  '',
  'midi-clip chords at 1 for 2 {',
  '  notes "1:0:0.5:48:100 1:0:0.5:52:100 1:0:0.5:55:100 2:0:0.5:53:100 2:0:0.5:57:100 2:0:0.5:60:100"',
  '}',
  '',
  'midi-clip made at 1 for 2 {',
  '  notes chords.notes |> strum(40ms) |> echo(1beat, 2)',
  '}',
  '',
].join('\n');

freshServer({ song: SONG });

test('a generated note says which step made it, and Alt+A selects its chord, in the read-only roll of a pipeline', async ({ page }) => {
  await page.setViewportSize({ width: 1400, height: 900 });
  await openApp(page, { reset: false });
  await page.evaluate(async (t) => { const store = await import('/app/store.js'); await store.applyText(t); }, SONG);
  await page.evaluate(async () => { const rv = await import('/app/roll-views.js'); await rv.openRoll('made'); });
  const panel = page.locator('dialog.mls-panel');
  await expect(panel).toBeVisible({ timeout: 20000 });
  const status = panel.getByText(/notes · \d+ bars?/);
  await expect(status).toContainText('read-only');
  const p = (await panel.boundingBox())!;
  await page.mouse.move(p.x + 198, p.y + 344);   // hover: the tip says which step made the note (owner), even with the editor's tips off
  await expect(panel.locator('.mls-tip')).toContainText('E3 · made by echo#1');
  await page.mouse.click(p.x + 198, p.y + 344);   // the first echo of E3 (one beat after the strummed E3)
  await expect(status).toContainText('1 selected');
  await expect(status).toContainText('made by echo#1');
  await page.keyboard.press('Alt+a');
  await expect(status).toContainText('3 selected');
  await page.mouse.click(p.x + 82, p.y + 344);   // the strummed E3 of the source chord
  await expect(status).toContainText('made by strum +40000µb');
  // the roll is read-only (owner finding 2026-12-01 in the native roll): a click on empty grid adds nothing and a right-click removes nothing
  await page.mouse.click(p.x + 700, p.y + 200);
  await page.mouse.click(p.x + 198, p.y + 344, { button: 'right' });
  await expect(status).toContainText('18 notes');
  await expect(status).toContainText('read-only');
});
