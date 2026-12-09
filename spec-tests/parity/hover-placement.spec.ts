import { test, expect, type Page, type Locator } from '@playwright/test';
import { appendFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { freshServer, launchUrl, openApp, setSrc, srcText } from '../../web/tests/support';

// The owner's placement rule for every tip of the code editors (2026-12-08), in the web editor and in Remix: a tip never covers the hovered token (plus a
// margin of 8 px) and, below or above it, never the hovered line; the pointer on the token is not over the tip; one step off the token is free of the tip;
// also on the last visible line and at the right edge. The hover of a value grows into its details (title, rows, Play and Loop), and Play of a drum lane
// in Remix says why it cannot play.
freshServer();

const LONG = Array.from({ length: 16 }, (_, i) => `3:${i % 4}:1:${50 + i}:90`).join(' ');
const SONG = [
  'composition "p" { ample 2  tempo 120  master-seed 3 }',
  '',
  'midi-clip lead at 1 for 4 {',
  '  notes 1:0:1:45:100',
  '}',
  '',
  'transpose up {',
  '  from lead.notes -> notes',
  '  semitones 12',
  '}',
  '',
  'piano keys {',
  '  from up.notes -> notes',
  '}',
  ...Array.from({ length: 50 }, (_, i) => `# filler ${i + 1}`),
  'midi-clip lead2 at 1 for 4 {',
  '  notes 2:0:1:47:100',
  '}',
  'midi-clip lead3 at 1 for 4 {',
  `  notes ${LONG}`,
  '}',
  '',
  'drums beat at 1 for 2 {',
  '  pattern kick:x.......x.......@l-2 snare:....x.......x...',
  '}',
  '',
].join('\n');

type Box = { left: number; top: number; right: number; bottom: number };
const overlaps = (a: Box, b: Box) => a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;

/** The box of a piece of text in an editor, after scrolling its line to a place in the view ('center' or 'end'). */
async function boxOf(page: Page, scope: string, needle: string, block: 'center' | 'end' = 'center'): Promise<Box | null> {
  return page.evaluate(({ scope, needle, block }) => {
    for (const line of Array.from(document.querySelectorAll(`${scope} .cm-line`))) {
      const text = line.textContent ?? '';
      const at = text.indexOf(needle);
      if (at < 0) continue;
      (line as HTMLElement).scrollIntoView({ block, inline: 'nearest' });
      const sideways = line.closest('.cm-scroller') as HTMLElement | null;
      if (sideways) sideways.scrollLeft = 0;   // from the start of the line; a long line is scrolled below
      const walker = document.createTreeWalker(line, NodeFilter.SHOW_TEXT);
      let start = 0;
      for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        const length = node.textContent?.length ?? 0;
        if (at < start + length) {
          const range = document.createRange();
          range.setStart(node, at - start);
          range.setEnd(node, Math.min(length, at - start + needle.length));
          // a long line: scroll the editor sideways until the text is in view, near its right edge
          const scroller = line.closest('.cm-scroller') as HTMLElement | null;
          const view = scroller?.getBoundingClientRect();
          const before = range.getBoundingClientRect();
          if (scroller && view && before.right > view.right - 4) scroller.scrollLeft += before.right - view.right + 12;
          const r = range.getBoundingClientRect();
          return { left: r.left, top: r.top, right: r.right, bottom: r.bottom };
        }
        start += length;
      }
    }
    return null;
  }, { scope, needle, block });
}

/** Hovers a piece of text and checks the rule on the tip, small and grown; gives the tip. */
async function check(page: Page, scope: string, needle: string, tipSelector: string, block: 'center' | 'end' = 'center', grown = '.vh-title'): Promise<Locator> {
  await page.mouse.move(2, 2);
  await expect(page.locator(tipSelector), 'the tip before closes once the pointer is away').toBeHidden({ timeout: 3000 });
  const token = await boxOf(page, scope, needle, block);
  expect(token, `"${needle}" is in the editor`).not.toBeNull();
  const at = { x: token!.left + 2, y: (token!.top + token!.bottom) / 2 };
  await page.mouse.move(at.x - 30, at.y + 30);
  await page.mouse.move(at.x, at.y, { steps: 4 });
  const tip = page.locator(tipSelector);
  await expect(tip).toBeVisible({ timeout: 8000 });
  if (grown) await expect(tip.locator(grown)).toBeVisible({ timeout: 4000 });   // the details after the delay (0.6 s), while the pointer stays put
  const box = await tip.evaluate((e) => { const r = e.getBoundingClientRect(); return { left: r.left, top: r.top, right: r.right, bottom: r.bottom }; });
  const where = `${needle}: tip ${JSON.stringify(box)} token ${JSON.stringify(token)}`;
  expect(overlaps(box, { ...token!, left: token!.left - 8, right: token!.right + 8 }), `covers the token (${where})`).toBe(false);
  const beside = box.top < token!.bottom && box.bottom > token!.top;
  if (!beside) expect(overlaps(box, { left: -1e4, right: 1e4, top: token!.top, bottom: token!.bottom }), `covers the line (${where})`).toBe(false);
  const over = await page.evaluate(({ x, y, sel }) => !!document.elementFromPoint(x, y)?.closest(sel), { x: at.x, y: at.y, sel: tipSelector });
  expect(over, `the pointer on the token is over the tip (${where})`).toBe(false);
  const h = token!.bottom - token!.top;
  const steps: Box[] = [{ ...token!, top: token!.top - h, bottom: token!.top }, { ...token!, top: token!.bottom, bottom: token!.bottom + h },
    { ...token!, left: token!.left - 8, right: token!.left }, { ...token!, left: token!.right, right: token!.right + 8 }];
  expect(steps.some((s) => !overlaps(box, s)), `no free way off the token (${where})`).toBe(true);
  await page.waitForTimeout(400);
  await expect(tip, 'the tip stays while the pointer stays on the token').toBeVisible();
  return tip;
}

test('the web editor places its tips off the hovered line and token and grows the hover of a note into its details', async ({ page }) => {
  const consoleLog = join(tmpdir(), 'ample-hover-values-console.txt');
  page.on('console', (m) => appendFileSync(consoleLog, `${m.type()} ${m.text().slice(0, 300)}\n`));
  page.on('pageerror', (e) => appendFileSync(consoleLog, `PAGEERROR ${e.message}\n`));
  await openApp(page, { reset: false });
  await page.click('#vs-source');
  await expect.poll(() => srcText(page)).toMatch(/\S/);
  await setSrc(page, SONG);
  await expect(page.locator('.cm-content')).toContainText('kick:x');
  const tip = await check(page, '', '45:100', '#se-doctip');
  await expect(tip.locator('.vh-title')).toHaveText('A2 · MIDI 45');
  await expect(tip).toContainText('100 of 127');
  await expect(tip).toContainText('lead → keys (piano)');
  await expect(tip.locator('.vh-play')).toBeVisible();
  await page.screenshot({ path: test.info().outputPath('web-note-details.png') });
  const alone = await check(page, '', '47:100', '#se-doctip', 'end');   // the last visible line
  await expect(alone, 'no instrument: the fallback tone').toContainText('lead2 → tone (no instrument, fallback)');
  await expect(alone.locator('.vh-play')).not.toHaveAttribute('aria-disabled', 'true');
  await page.screenshot({ path: test.info().outputPath('web-last-line.png') });
  await check(page, '', '65:90', '#se-doctip');   // the right edge of a long line
  const lane = await check(page, '', 'kick:', '#se-doctip');
  await expect(lane).toContainText('Steps');
  await page.screenshot({ path: test.info().outputPath('web-drum-lane.png') });
  await page.mouse.move(2, 2);
  await expect(page.locator('#se-doctip'), 'off the token and not into the tip: it closes').toBeHidden({ timeout: 3000 });
});

test('Remix places its tips by the same rule and says why Play of a drum lane cannot play', async ({ page }) => {
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG);
  await expect(content).toContainText('kick:x');
  const tip = await check(page, '#lite-editor', '45:100', '.lite-tip');
  await expect(tip.locator('.vh-title')).toHaveText('A2 · MIDI 45');
  await page.screenshot({ path: test.info().outputPath('remix-note-details.png') });
  const alone = await check(page, '#lite-editor', '47:100', '.lite-tip', 'end');
  await expect(alone.locator('.vh-play')).not.toHaveAttribute('aria-disabled', 'true');
  await page.screenshot({ path: test.info().outputPath('remix-last-line.png') });
  await check(page, '#lite-editor', '65:90', '.lite-tip');
  const lane = await check(page, '#lite-editor', 'kick:', '.lite-tip');
  await expect(lane.locator('.vh-play')).toHaveAttribute('title', 'No drum sound in Remix');
});
