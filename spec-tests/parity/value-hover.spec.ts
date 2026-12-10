import { test, expect, type Page } from '@playwright/test';
import { freshServer, launchUrl, openApp, setSrc, srcText } from '../../web/tests/support';

// Pointing at a value says what it means: a note, a lane of a drum pattern, a point of auto(...), a number of a note operator, a plain number on a parameter.
// The source editor of the web app and the editor of Remix both ask the language server (Ample.Language.ValueHover).
freshServer();
// the one-line text is checked here: the details come later than these checks (hover-placement.spec.ts checks the details)
test.beforeEach(async ({ page }) => { await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '5')); });

const SONG = [
  'composition "p" { ample 1  tempo 120  master-seed 3 }',
  '',
  'midi-clip lead at 1 for 2 {',
  '  notes 1:0:1:45:100 1:1:0.5:47:90',
  '}',
  '',
  'midi-clip lead2 at 1 for 2 {',
  '  notes lead.notes |> transpose(12)',
  '}',
  '',
  'drums beat at 1 for 2 {',
  '  pattern kick:x.......x.......@l-2 snare:....x.......x...',
  '}',
  '',
  'reverb room {',
  '  mix auto(1:100, 2:0 exp 40, 4:30)',
  '}',
  '',
  'delay echo {',
  '  time 250',
  '}',
  '',
].join('\n');

/** The centre of the first character of a piece of text in an editor, in client coordinates. */
async function pointOf(page: Page, scope: string, needle: string) {
  return page.evaluate(({ scope, needle }) => {
    for (const line of Array.from(document.querySelectorAll(`${scope} .cm-line`))) {
      const text = line.textContent ?? '';
      const at = text.indexOf(needle);
      if (at < 0) continue;
      (line as HTMLElement).scrollIntoView({ block: 'center' });
      const walker = document.createTreeWalker(line, NodeFilter.SHOW_TEXT);
      let start = 0;
      for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        const length = node.textContent?.length ?? 0;
        if (at < start + length) {
          const range = document.createRange();
          range.setStart(node, at - start);
          range.setEnd(node, at - start + 1);
          const r = range.getBoundingClientRect();
          return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
        }
        start += length;
      }
    }
    return null;
  }, { scope, needle });
}

async function hover(page: Page, scope: string, needle: string, tipSelector: string) {
  await page.mouse.move(5, 5);
  await expect(page.locator(tipSelector), 'the tip before closes once the pointer is away').toBeHidden({ timeout: 3000 });
  const p = await pointOf(page, scope, needle);
  expect(p, `"${needle}" is in the editor`).not.toBeNull();
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator(tipSelector);
  await expect(tip).toBeVisible({ timeout: 8000 });
  return tip;
}

test('the source editor says what a note, a drum lane, a point of auto and a plain number mean', async ({ page }) => {
  await openApp(page, { reset: false });
  await page.click('#vs-source');
  await expect.poll(() => srcText(page)).toMatch(/\S/);
  await setSrc(page, SONG);
  await expect(page.locator('.cm-content')).toContainText('kick:x');
  const cases: [string, string][] = [
    ['45:100', 'A2 (45) · vel 100 · 1 beat at bar 1, beat 0'],
    ['12)', '12 semitones'],
    ['kick:', 'kick · beats 1, 3 · level -2 dB'],
    ['1:100', 'bar 1 → 100 %'],
    ['250', '250 ms · 1 to 2000 ms'],
  ];
  for (const [needle, text] of cases) {
    const tip = await hover(page, '', needle, '#se-doctip');
    await expect(tip).toContainText(text);
    if (needle === '45:100') await page.screenshot({ path: test.info().outputPath('web-note.png') });
    if (needle === 'kick:') await page.screenshot({ path: test.info().outputPath('web-drums.png') });
    if (needle === '1:100') await page.screenshot({ path: test.info().outputPath('web-auto.png') });
  }
});

test('Remix says what a value means', async ({ page }) => {
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG);
  await expect(content).toContainText('kick:x');
  let tip = await hover(page, '#lite-editor', '45:100', '.lite-tip');
  await expect(tip).toContainText('A2 (45) · vel 100 · 1 beat at bar 1, beat 0');
  await page.screenshot({ path: test.info().outputPath('remix-note.png') });
  tip = await hover(page, '#lite-editor', 'kick:', '.lite-tip');
  await expect(tip).toContainText('kick · beats 1, 3 · level -2 dB');
  tip = await hover(page, '#lite-editor', '1:100', '.lite-tip');
  await expect(tip).toContainText('bar 1 → 100 %');
  await page.screenshot({ path: test.info().outputPath('remix-auto.png') });
});
