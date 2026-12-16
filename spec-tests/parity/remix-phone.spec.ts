import { expect, Page, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';

// Remix on a phone: held upright (412x915) and on its side (915x412). The layout of the mockups (top bar, one big play button, Live, the file row, the log
// as a drawer, the sound strip as a band at the bottom) and the seek gesture of that band (drag to seek, pull up for a finer seek, drag down to cancel).
freshServer({ env: { AMPLE_LITE_BUILDS_PER_MINUTE: '500', AMPLE_LITE_BUILDS_PER_HOUR: '5000' } });

const liteUrl = () => launchUrl().replace('/#token=', '/remix/#token=');
const UPRIGHT = { width: 412, height: 915 }, SIDEWAYS = { width: 915, height: 412 };

async function open(page: Page) {
  await page.goto(liteUrl());
  await page.waitForSelector('html[data-lite-ready="true"]');
}

/** A new project: its starter song builds in a few seconds. */
async function starter(page: Page, name: string) {
  if (await page.locator('#rx-phone-menu').isVisible()) await page.click('#rx-phone-menu');
  await page.click('#rx-file-btn');
  await page.click('#lite-new-project');
  await page.fill('#lite-dialog-field', name);
  await page.click('#lite-dialog-ok');
  await expect(page.locator('#rx-file-pick, #lite-filename').first()).toBeAttached();
  await expect.poll(() => page.evaluate(() => (document.querySelector('#rx-file-pick') as HTMLSelectElement).value)).toBe('song.amplet');
}

async function build(page: Page) {
  await page.click('#rx-play');
  await expect(page.locator('#lite-output-info')).toContainText('seconds', { timeout: 90000 });
  await expect(page.locator('#rx-wave-empty')).toBeHidden({ timeout: 20000 });   // the peaks are read
}

const audioTime = (page: Page) => page.evaluate(() => (document.querySelector('#lite-output') as HTMLAudioElement).currentTime);
const pause = (page: Page, at: number) => page.evaluate((t) => { const a = document.querySelector('#lite-output') as HTMLAudioElement; a.pause(); a.currentTime = t; }, at);

/** A touch on the screen through the DevTools protocol (a real touch: pointerType "touch", no mouse). */
async function touch(page: Page) {
  const cdp = await page.context().newCDPSession(page);
  const send = (type: string, x = 0, y = 0) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: type === 'touchEnd' ? [] : [{ x, y }] });
  return {
    down: (x: number, y: number) => send('touchStart', x, y),
    move: (x: number, y: number) => send('touchMove', x, y),
    up: () => send('touchEnd'),
  };
}

/** Text with descenders and accents in the element: is it cut off by its box? */
const clipped = (page: Page, selector: string) => page.locator(selector).first().evaluate((element) => {
  const keep = element.innerHTML;
  const target = (element.querySelector('span:not(.rx-mark)') ?? element) as HTMLElement;
  target.textContent = 'Agjpqy ÉÅ';
  const box = target.getBoundingClientRect(), style = getComputedStyle(target), range = document.createRange();
  range.selectNodeContents(target);
  const text = range.getBoundingClientRect();
  const result = { cut: target.scrollHeight > target.clientHeight + 1 && style.overflow !== 'visible', ratio: parseFloat(style.lineHeight) / parseFloat(style.fontSize),
    inside: text.top >= box.top - 1 && text.bottom <= box.bottom + 1 || style.display === 'inline' };
  element.innerHTML = keep;
  return result;
});

test.describe('held upright', () => {
  test.use({ viewport: UPRIGHT, isMobile: true, hasTouch: true });

  test('the top bar, the play row, Live, the file row and the log bar; nothing scrolls but the editor', async ({ page }) => {
    await open(page);
    // R1: logo, project, Share, ⋯; File, Demos, Export and Help only behind ⋯
    for (const id of ['#rx-logo', '#lite-projects', '#rx-phone-menu']) await expect(page.locator(id)).toBeVisible();
    for (const id of ['#rx-file-btn', '#lite-demos-btn', '#lite-export-btn', '#rx-help-btn']) await expect(page.locator(id)).toBeHidden();
    await page.click('#rx-phone-menu');
    await expect(page.locator('#rx-phone-menu')).toHaveAttribute('aria-expanded', 'true');
    for (const id of ['#rx-file-btn', '#lite-demos-btn', '#lite-export-btn', '#rx-help-btn']) await expect(page.locator(id)).toBeVisible();
    const top = (await page.locator('#lite-projects').boundingBox())!, file = (await page.locator('#rx-file-btn').boundingBox())!;
    expect(file.y, 'the menus are a row under the bar').toBeGreaterThan(top.y + top.height - 1);
    await page.click('#rx-file-btn');
    const menu = (await page.locator('#rx-file-menu').boundingBox())!;
    expect(menu.x).toBeGreaterThanOrEqual(0);
    expect(menu.x + menu.width).toBeLessThanOrEqual(UPRIGHT.width);
    await page.keyboard.press('Escape');
    await page.click('#rx-phone-menu');
    await expect(page.locator('#rx-file-btn')).toBeHidden();
    // R2: one big play button that says what it does, Stop, Loop and Volume at 56 px; no floating button over the code
    await expect(page.locator('#rx-play-label')).toHaveText('Build & play');
    await expect(page.locator('#lite-build')).toBeHidden();
    for (const id of ['#rx-play', '#lite-stop', '#rx-loop', '#rx-vol-btn']) expect((await page.locator(id).boundingBox())!.height, id).toBeGreaterThanOrEqual(55.5);
    const play = (await page.locator('#rx-play').boundingBox())!;
    expect(play.width, 'the play button is the big one').toBeGreaterThan(150);
    await page.click('#rx-vol-btn');
    await expect(page.locator('#rx-vol')).toBeVisible();
    await page.click('#rx-vol-btn');
    await expect(page.locator('#rx-vol')).toBeHidden();
    // R6: the state in words, and no "of 0:00"
    await expect(page.locator('#rx-hintline')).toHaveText(/^Not built/);
    await expect(page.locator('#rx-lcd-info')).toHaveText('/ —');
    // R3: Live is one choice, the old Listen row is hidden
    await expect(page.locator('#rx-live')).toBeVisible();
    await expect(page.locator('#rx-live')).toHaveValue('off');
    await expect(page.locator('#lite-listen')).toBeHidden();
    // R7: the file row: the file, Files and ⋯ with the actions by name
    await expect(page.locator('#rx-file-pick')).toBeVisible();
    await expect(page.locator('#rx-files-btn')).toBeVisible();
    await expect(page.locator('#lite-filebar .lite-named').first()).toBeHidden();
    await page.click('#rx-file-more');
    await expect(page.locator('#rx-file-menu2 [role^="menuitem"]:visible')).toHaveText(['Piano roll', 'Rename', 'Download', 'Delete', /Wrap lines$/, /Line numbers$/]);
    await expect(page.locator('#rx-wrap-item')).toHaveAttribute('aria-checked', 'true');
    await page.click('#rx-file-menu2 >> text=Delete');
    await expect(page.locator('#lite-dialog')).toBeVisible();   // Delete asks first
    await page.click('#lite-dialog-cancel');
    await page.click('#rx-files-btn');
    await expect(page.locator('#lite-tree')).toBeVisible();
    await page.click('#lite-files-close');
    // R5: lines wrap on a phone
    await expect(page.locator('#lite-editor .cm-content')).toHaveClass(/cm-lineWrapping/);
    // upright, line numbers and the fold gutter are off by default: the code starts near the left edge; the ⋯ menu turns them on, and the choice is kept
    await expect(page.locator('#lite-editor .cm-gutters')).toBeHidden();
    const left = async () => (await page.locator('#lite-editor .cm-line').first().boundingBox())!.x;
    expect(await left(), 'the code starts near the edge').toBeLessThan(20);
    await page.click('#rx-file-more');
    await expect(page.locator('#rx-lines-item')).toHaveAttribute('aria-checked', 'false');
    await page.click('#rx-lines-item');
    await expect(page.locator('#lite-editor .cm-gutters')).toBeVisible();
    // a compact column: the numbers right-aligned, no fold column upright, the code within 48 px of the edge
    const code = await left();
    expect(code).toBeGreaterThan(20);
    expect(code, 'the code starts within 48 px of the edge').toBeLessThan(48);
    await expect(page.locator('#lite-editor .cm-ample-actions')).toBeHidden();
    const numbers = page.locator('#lite-editor .cm-ample-gutter-compact .cm-ample-num');
    const one = (await numbers.filter({ hasText: /^1$/ }).first().boundingBox())!, ten = (await numbers.filter({ hasText: /^10$/ }).first().boundingBox())!;
    expect(Math.abs(one.x + one.width - (ten.x + ten.width)), '1 and 10 line up on the right').toBeLessThan(1);
    expect(one.x, 'the numbers have room at the left edge').toBeGreaterThan(5);
    await page.reload();
    await page.waitForSelector('html[data-lite-ready="true"]');
    await expect(page.locator('#lite-editor .cm-gutters')).toBeVisible();
    await page.click('#rx-file-more');
    await expect(page.locator('#rx-lines-item')).toHaveAttribute('aria-checked', 'true');
    await page.click('#rx-lines-item');
    await expect(page.locator('#lite-editor .cm-gutters')).toBeHidden();
    // R4: one band with a word before a build, just above the log bar
    await expect(page.locator('#rx-wave-empty')).toHaveText('No waveform');
    const strip = (await page.locator('#rx-wavestrip').boundingBox())!, tabs = (await page.locator('.lite-tabs').boundingBox())!;
    expect(Math.round(strip.height)).toBe(48);
    expect(Math.abs(strip.y + strip.height - tabs.y)).toBeLessThan(2);
    expect(tabs.y + tabs.height).toBeLessThanOrEqual(UPRIGHT.height + 0.5);
    // R8: the log bar has the count; a tab opens a drawer over the editor, the same tab closes it; the page itself never scrolls
    await expect(page.locator('#lite-problems-pane')).toBeHidden();
    await page.click('#lite-tab-problems');
    await expect(page.locator('#lite-problems-pane')).toBeVisible();
    const pane = (await page.locator('#lite-problems-pane').boundingBox())!;
    expect(pane.y + pane.height).toBeLessThanOrEqual(tabs.y + 1);
    await page.click('#lite-tab-problems');
    await expect(page.locator('#lite-problems-pane')).toBeHidden();
    expect(await page.evaluate(() => document.scrollingElement!.scrollHeight - innerHeight)).toBeLessThanOrEqual(0);
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    // R9: touch targets of at least 44 px and text of at least 13 px for what is on the screen
    const controls = '#lite-bar button, #lite-bar select, #rx-transport button, #rx-transport select, #lite-filebar button, #lite-filebar select, .lite-tabs [role="tab"]';
    const small = await page.evaluate((selector) => [...document.querySelectorAll(selector)]
      .filter((e) => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(e).visibility !== 'hidden' && !e.classList.contains('rx-sr'); })
      .filter((e) => { const r = e.getBoundingClientRect(); return r.height < 43.5 || r.width < 43.5 || parseFloat(getComputedStyle(e).fontSize) < 13; })
      .map((e) => e.id || e.className), controls);
    expect(small).toEqual([]);
    // text is never cut: descenders and accents in the play label, a tab, the status and the empty band
    for (const selector of ['#rx-play-label', '#lite-tab-problems', '#rx-hintline', '#rx-wave-empty', '#rx-files-btn']) {
      const result = await clipped(page, selector);
      expect(result.cut, selector).toBe(false);
      expect(result.ratio, selector).toBeGreaterThanOrEqual(1.2);
    }
  });

  test('after a build: Play, Ready with the length, the waveform; the seek gesture', async ({ page }) => {
    test.setTimeout(150000);
    await open(page);
    await starter(page, 'Phone seek');
    await build(page);
    await expect(page.locator('#rx-play-label')).toHaveText('Pause');
    await page.click('#rx-play');
    await expect(page.locator('#rx-play-label')).toHaveText('Play');
    await expect(page.locator('#rx-hintline')).toHaveText(/^Paused|^Ready/);
    await page.evaluate(() => { const a = document.querySelector('#lite-output') as HTMLAudioElement; a.currentTime = 0; a.dispatchEvent(new Event('pause')); });
    await expect(page.locator('#rx-lcd-info')).toHaveText(/^\/ \d+:\d\d\.\d{3}$/);
    const duration = await page.evaluate(() => (document.querySelector('#lite-output') as HTMLAudioElement).duration);
    expect(duration).toBeGreaterThan(2);
    const finger = await touch(page);
    const band = (await page.locator('#rx-wave').boundingBox())!;
    const y = band.y + band.height / 2;
    // a touch seeks at once, at the scale of the whole song, and the band does not grow from a touch alone
    await pause(page, 0);
    await finger.down(band.x + band.width * 0.5, y);
    await expect.poll(() => audioTime(page)).toBeGreaterThan(duration * 0.45);
    expect((await page.locator('#rx-wave').boundingBox())!.height).toBeLessThan(49);
    await finger.move(band.x + band.width * 0.7, y);   // a horizontal drag seeks right away
    await expect.poll(() => audioTime(page)).toBeGreaterThan(duration * 0.65);
    await finger.up();
    // pulling the thumb up grows the band with it, over the editor, without moving the layout; up to 200 px
    const editorBefore = (await page.locator('#lite-editor').boundingBox())!;
    await pause(page, duration * 0.5);
    const x0 = band.x + band.width * 0.5;
    await finger.down(x0, y);
    const at = await audioTime(page);
    for (let i = 1; i <= 6; i++) await finger.move(x0, y - i * 15);
    const half = (await page.locator('#rx-wave').boundingBox())!;
    expect(half.height).toBeGreaterThan(80);
    expect(half.height).toBeLessThan(150);
    for (let i = 7; i <= 20; i++) await finger.move(x0, y - i * 15);
    const grown = (await page.locator('#rx-wave').boundingBox())!;
    expect(Math.round(grown.height), 'the band stops at 200 px').toBe(200);
    expect(Math.abs(grown.y + grown.height - (band.y + band.height)), 'it grows upward from where it is').toBeLessThan(1);
    await expect(page.locator('#rx-wavestrip')).toHaveClass(/rx-grown/);
    const editorNow = (await page.locator('#lite-editor').boundingBox())!;
    expect(editorNow, 'the layout does not move').toEqual(editorBefore);
    // the time is in a bubble above the thumb
    const bubble = page.locator('#rx-seek-bubble');
    await expect(bubble).toBeVisible();
    await expect(bubble).toHaveText(/^\d+:\d\d\.\d{3}$/);
    expect((await bubble.boundingBox())!.y + (await bubble.boundingBox())!.height).toBeLessThan(y - 20 * 15);
    // at full height the band shows 8 bars (or the whole sound when it is shorter): a drag of a quarter of the width moves a quarter of that, released there
    const bar = 4 * 60 / await page.evaluate(() => Number(/tempo\s+(\d+(?:\.\d+)?)/.exec(document.querySelector('#lite-editor .cm-content')!.textContent ?? '')?.[1] ?? 120));
    const span = Math.min(duration, 8 * bar);
    await finger.move(x0 + band.width * 0.25, y - 20 * 15);
    expect(Math.abs((await audioTime(page)) - at), 'pulled up, it seeks on release').toBeLessThan(0.05);
    await finger.up();
    await expect(page.locator('#rx-wavestrip')).not.toHaveClass(/rx-grown/);
    await expect(bubble).toBeHidden();
    const moved = (await audioTime(page)) - at;
    expect(moved, 'a quarter of the width at full height is a quarter of 8 bars').toBeGreaterThan(span * 0.25 * 0.8);
    expect(moved).toBeLessThan(span * 0.25 * 1.2);
    expect(Math.round((await page.locator('#rx-wave').boundingBox())!.height)).toBe(48);
    // dragging down out of the band cancels: back to where the sound was
    await pause(page, duration * 0.3);
    const before = await audioTime(page);
    await finger.down(band.x + band.width * 0.8, y);
    await finger.move(band.x + band.width * 0.9, y - 100);
    await finger.move(band.x + band.width * 0.9, band.y + band.height + 30);
    await expect(bubble).toHaveText('Cancel');
    await finger.up();
    expect(Math.abs((await audioTime(page)) - before)).toBeLessThan(0.05);
    // a mouse does the same (pointer events)
    await page.mouse.move(x0, y);
    await page.mouse.down();
    await page.mouse.move(x0, y - 300, { steps: 6 });
    expect(Math.round((await page.locator('#rx-wave').boundingBox())!.height)).toBe(200);
    await page.mouse.up();
  });

  test('the key row over the keyboard: only while typing; Suggest, Tab, a pair of braces or quotes, Undo; the text keeps its focus @quarantine', async ({ page }) => {
    await open(page);
    const keys = page.locator('#rx-keys');
    await expect(keys).toBeHidden();
    await expect(page.locator('#lite-editor .lite-suggest'), 'no round Suggestions button on a phone').toBeHidden();
    await page.locator('#lite-editor .cm-line').nth(2).tap();
    await expect(keys).toBeVisible();
    await expect(keys.locator('button')).toHaveText(['Suggest', 'Tab', '{ }', '"', 'Undo']);
    for (const box of await keys.locator('button').evaluateAll((all) => all.map((b) => [b.getBoundingClientRect().height, parseFloat(getComputedStyle(b).fontSize)]))) {
      expect(box[0]).toBeGreaterThanOrEqual(44);
      expect(box[1]).toBeGreaterThanOrEqual(13);
    }
    // a new empty line at the end, then the keys one by one
    await page.keyboard.press('Control+End');
    await page.keyboard.press('Enter');
    const caretLine = () => page.evaluate(() => [...document.querySelectorAll('#lite-editor .cm-line')].at(-1)?.textContent);   // the new last line
    const focused = () => page.evaluate(() => !!document.activeElement?.closest('#lite-editor .cm-content'));
    await keys.locator('[data-key=tab]').tap();
    await expect.poll(caretLine).toBe('  ');
    await keys.locator('[data-key=braces]').tap();
    await expect.poll(caretLine).toBe('  {  }');
    await page.waitForTimeout(600);   // a step of its own for Undo (the history joins edits within half a second)
    await keys.locator('[data-key=quotes]').tap();
    await expect.poll(caretLine).toBe('  { "" }');
    expect(await focused(), 'the text keeps its focus').toBe(true);
    await keys.locator('[data-key=undo]').tap();
    await expect.poll(caretLine).toBe('  {  }');
    await keys.locator('[data-key=suggest]').tap();
    await expect(page.locator('.lite-complete')).toBeVisible();
    expect(await focused()).toBe(true);
    // the caret line stays above the row
    const caret = await page.evaluate(() => getSelection()!.getRangeAt(0).getBoundingClientRect().bottom);
    expect(caret).toBeLessThanOrEqual((await keys.boundingBox())!.y);
    await page.evaluate(() => (document.activeElement as HTMLElement).blur());
    await expect(keys).toBeHidden();
  });

  test('Live: a choice only arms it, Play starts it; the playhead and the time follow the loop and wrap; the bars of a range can be set', async ({ page }) => {
    test.setTimeout(180000);
    await open(page);
    await page.click('#rx-phone-menu');
    await page.click('#lite-demos-btn');
    await page.locator('#lite-demo-list li[data-demo="pixel-quest"] button').click();
    await expect(page.locator('#lite-demo-dialog')).toBeHidden();
    const bar = page.locator('#lite-listen'), time = () => page.locator('#rx-time').textContent();
    const seconds = async () => { const [m, rest] = (await time())!.split(':'); return Number(m) * 60 + Number(rest); };
    await page.selectOption('#rx-live', 'song');
    await page.waitForTimeout(1500);
    await expect(page.locator('#lite-listen-play'), 'armed (Listen on)').toHaveAttribute('aria-pressed', 'true');
    await expect(page.locator('#lite-listen'), 'nothing plays yet').toHaveAttribute('data-playing', 'false');
    await expect(page.locator('#lite-listen-status')).not.toContainText('building');
    await expect(page.locator('#rx-live')).toHaveValue('song');
    await page.locator('#rx-play').tap();
    await expect(bar).toHaveAttribute('data-playing', 'true', { timeout: 120000 });
    const a = await seconds();
    await page.waitForTimeout(1500);
    expect(await seconds(), 'the time moves while Live plays').toBeGreaterThan(a + 0.5);
    await expect(page.locator('#rx-lcd-info')).toHaveText(/^\/ \d+:\d\d\.\d{3}$/);
    await expect(page.locator('#rx-play-label')).toHaveText('Stop');
    // a range of one bar: the inputs are on the screen, 44 px high, and the time goes back at the start of the loop
    await page.selectOption('#rx-live', 'bars');
    const first = page.locator('#lite-listen-first'), last = page.locator('#lite-listen-last');
    for (const input of [first, last]) {
      await expect(input).toBeVisible();
      expect((await input.boundingBox())!.height).toBeGreaterThanOrEqual(44);
    }
    await first.fill('2'); await first.dispatchEvent('change');
    await last.fill('2'); await last.dispatchEvent('change');
    const seen: number[] = [];
    for (let k = 0; k < 24; k++) { seen.push(await seconds()); await page.waitForTimeout(250); }
    const tail = seen.slice(4);
    expect(tail.some((t, i) => i > 0 && t < tail[i - 1] - 0.3), 'the time jumps back: ' + tail.join(' ')).toBe(true);
    expect(Math.max(...tail) - Math.min(...tail), 'within one bar').toBeLessThan(4);
    // Play stops Live; the choice stays armed
    await page.locator('#rx-play').tap();
    await expect(bar).toHaveAttribute('data-playing', 'false');
    await expect(page.locator('#rx-live')).toHaveValue('bars');
  });
});

test.describe('on its side', () => {
  test.use({ viewport: SIDEWAYS, isMobile: true, hasTouch: true });

  test('the two bars of a wide screen, Files folded, the named file actions, a 32 px band and the log bar', async ({ page }) => {
    await open(page);
    const shown = ['#rx-file-btn', '#lite-demos-btn', '#lite-export-btn', '#rx-help-btn', '#lite-projects', '#rx-play', '#lite-stop', '#lite-build'];
    for (const id of [...shown, '#rx-time', '#rx-loop', '#rx-vol', '#rx-live']) {
      await expect(page.locator(id), id).toBeVisible();
    }
    await expect(page.locator('#rx-phone-menu')).toBeHidden();
    // the order of the transport row is the one of a wide screen
    const xs = await Promise.all(['#rx-hint', '#rx-play', '#lite-build', '.rx-lcd', '#rx-loop', '#rx-vol', '#rx-live'].map(async (s) => (await page.locator(s).boundingBox())!.x));
    expect([...xs].sort((a, b) => a - b)).toEqual(xs);
    for (const id of ['#rx-play', '#lite-stop', '#rx-loop']) expect((await page.locator(id).boundingBox())!.height, id).toBeGreaterThanOrEqual(43.5);
    await expect(page.locator('#lite-tree')).toBeHidden();
    await expect(page.locator('#rx-files-btn')).toBeVisible();
    await expect(page.locator('#lite-filebar .lite-named:visible')).toHaveText(['Piano roll', 'Rename', 'Download', 'Delete']);
    await expect(page.locator('#rx-wrap')).toBeChecked();
    await expect(page.locator('#lite-editor .cm-gutters'), 'on its side the line numbers stay').toBeVisible();
    await expect(page.locator('#lite-editor .cm-ample-gutter-compact'), 'in the compact column').toBeVisible();
    // Live: bars shows the first and last bar on its side too, 44 px high; choosing it plays nothing
    await page.selectOption('#rx-live', 'bars');
    for (const id of ['#lite-listen-first', '#lite-listen-last']) {
      await expect(page.locator(id), id).toBeVisible();
      expect((await page.locator(id).boundingBox())!.height, id).toBeGreaterThanOrEqual(44);
    }
    await expect(page.locator('#lite-listen'), 'armed, nothing plays').toHaveAttribute('data-playing', 'false');
    await page.selectOption('#rx-live', 'off');
    await expect(page.locator('#lite-listen-play')).toHaveAttribute('aria-pressed', 'false');
    await expect(page.locator('#lite-editor .cm-ample-actions'), 'no fold column on a phone').toBeHidden();
    const line = (await page.locator('#lite-editor .cm-line').first().boundingBox())!;
    expect(line.x, 'the code starts within 48 px of the edge').toBeLessThan(48);
    const strip = (await page.locator('#rx-wavestrip').boundingBox())!, tabs = (await page.locator('.lite-tabs').boundingBox())!;
    expect(Math.round(strip.height)).toBe(32);
    expect(Math.abs(strip.y + strip.height - tabs.y)).toBeLessThan(2);
    expect(tabs.y + tabs.height).toBeLessThanOrEqual(SIDEWAYS.height + 0.5);
    expect(await page.evaluate(() => document.scrollingElement!.scrollHeight - innerHeight)).toBeLessThanOrEqual(0);
    const barOverflow = await page.evaluate(() => { const bar = document.querySelector('#rx-transport') as HTMLElement; return bar.scrollWidth - bar.clientWidth; });
    expect(barOverflow).toBeLessThanOrEqual(0);
    await page.click('#lite-tab-log');
    await expect(page.locator('#lite-log-pane')).toBeVisible();
    await page.click('#lite-tab-log');
    await expect(page.locator('#lite-log-pane')).toBeHidden();
    for (const selector of ['#lite-tab-problems', '#rx-hintline', '#rx-wave-empty', '#lite-notes']) {
      const result = await clipped(page, selector);
      expect(result.cut, selector).toBe(false);
      expect(result.ratio, selector).toBeGreaterThanOrEqual(1.2);
    }
  });

  test('the seek gesture works on its side too', async ({ page }) => {
    test.setTimeout(150000);
    await open(page);
    await starter(page, 'Sideways seek');
    await build(page);
    await pause(page, 0);
    const band = (await page.locator('#rx-wave').boundingBox())!;
    const finger = await touch(page);
    const x = band.x + band.width * 0.5, y = band.y + band.height / 2;
    await finger.down(x, y);
    for (let i = 1; i <= 12; i++) await finger.move(x, y - i * 20);
    const grown = (await page.locator('#rx-wave').boundingBox())!;
    expect(Math.round(grown.height)).toBe(200);
    await expect(page.locator('#rx-seek-bubble')).toBeVisible();
    await finger.up();
    expect(Math.round((await page.locator('#rx-wave').boundingBox())!.height)).toBe(32);
  });
});

test('a wide screen keeps its layout: the Listen row, the strip on top, the menus in the bar; the file actions have names and Wrap lines is off', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await open(page);
  for (const id of ['#rx-file-btn', '#lite-demos-btn', '#lite-export-btn', '#rx-help-btn', '#lite-build', '#lite-listen-play', '#lite-tree']) await expect(page.locator(id), id).toBeVisible();
  for (const id of ['#rx-phone-menu', '#rx-play-label', '#rx-vol-btn', '#rx-live', '#rx-files-btn', '#rx-file-pick']) await expect(page.locator(id), id).toBeHidden();
  const strip = (await page.locator('#rx-wavestrip').boundingBox())!, main = (await page.locator('#lite-main').boundingBox())!;
  expect(strip.y + strip.height).toBeLessThanOrEqual(main.y + 1);
  await page.locator('#lite-editor .cm-line').nth(2).click();
  await expect(page.locator('#rx-keys'), 'no key row on a wide screen').toBeHidden();
  await expect(page.locator('#rx-wave-empty')).toHaveText('No waveform');
  await expect(page.locator('#lite-filebar .lite-named:visible')).toHaveText(['Piano roll', 'Rename', 'Download', 'Delete']);
  await expect(page.locator('#rx-wrap')).not.toBeChecked();
  await expect(page.locator('#lite-editor .cm-gutters'), 'a wide screen keeps its line numbers').toBeVisible();
  await expect(page.locator('#lite-editor .cm-ample-gutter-compact'), 'and its own column').toHaveCount(0);
  await expect(page.locator('#lite-editor .cm-content')).not.toHaveClass(/cm-lineWrapping/);
  await page.check('#rx-wrap');
  await expect(page.locator('#lite-editor .cm-content')).toHaveClass(/cm-lineWrapping/);
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  await expect(page.locator('#rx-wrap')).toBeChecked();   // the choice is kept
  await expect(page.locator('#lite-editor .cm-content')).toHaveClass(/cm-lineWrapping/);
  await expect(page.locator('#rx-hintline')).toHaveText(/^Not built/);
  await expect(page.locator('#rx-lcd-info')).toHaveText('/ —');
  for (const selector of ['#lite-notes', '#rx-wave-empty', '.rx-wrap']) {
    const result = await clipped(page, selector);
    expect(result.cut, selector).toBe(false);
    expect(result.ratio, selector).toBeGreaterThanOrEqual(1.2);
  }
});

test('a wide screen: the Files column resizes and hides, the bottom panel folds to its tabs; both are kept', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await open(page);
  const files = page.locator('#lite-files'), editor = page.locator('#lite-editor'), handle = page.locator('#rx-files-split');
  const widthOf = async () => (await files.boundingBox())!.width;
  const start = await widthOf();
  const grip = (await handle.boundingBox())!;
  await page.mouse.move(grip.x + grip.width / 2, grip.y + 100);
  await page.mouse.down();
  await page.mouse.move(grip.x + grip.width / 2 + 120, grip.y + 100, { steps: 5 });
  await page.mouse.up();
  expect(await widthOf()).toBeCloseTo(start + 120, -1);
  // too narrow or too wide is held at 160 px and 45 % of the window; arrow keys move it too
  await handle.focus();
  await page.keyboard.press('Home');
  expect(await widthOf()).toBeCloseTo(160, 0);
  await page.keyboard.press('End');
  expect(await widthOf()).toBeCloseTo(1440 * 0.45, 0);
  await page.keyboard.press('ArrowLeft');
  const kept = await widthOf();
  expect(kept).toBeCloseTo(1440 * 0.45 - 20, 0);
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  expect(await widthOf(), 'the width is kept').toBeCloseTo(kept, 0);

  // hidden: a narrow strip with Show files; the editor gets the room
  const editorWide = (await editor.boundingBox())!.width;
  await expect(page.locator('#rx-files-collapse')).toHaveAttribute('aria-expanded', 'true');
  await page.locator('#rx-files-collapse').click();
  const strip = await widthOf();
  expect(strip).toBeGreaterThanOrEqual(28);
  expect(strip).toBeLessThanOrEqual(32);
  await expect(page.locator('#lite-tree')).toBeHidden();
  await expect(page.locator('#rx-files-expand')).toBeVisible();
  await expect(page.locator('#rx-files-expand')).toHaveAttribute('aria-expanded', 'false');
  expect((await editor.boundingBox())!.width).toBeGreaterThan(editorWide + 300);
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  await expect(page.locator('#lite-tree'), 'hidden is kept').toBeHidden();
  await page.locator('#rx-files-expand').focus();
  await page.keyboard.press('Enter');
  await expect(page.locator('#lite-tree')).toBeVisible();
  expect(await widthOf()).toBeCloseTo(kept, 0);
  // a double-click on the handle hides it too
  await handle.dblclick();
  await expect(page.locator('#lite-tree')).toBeHidden();
  await page.locator('#rx-files-expand').click();

  // the bottom panel: its button, then the tab that is open; the tab row and its counts stay
  const foot = page.locator('#lite-foot'), button = page.locator('#rx-foot-collapse');
  const tall = (await foot.boundingBox())!.height, editorTall = (await editor.boundingBox())!.height;
  await expect(button).toHaveAttribute('aria-expanded', 'true');
  await button.click();
  await expect(button).toHaveAttribute('aria-expanded', 'false');
  await expect(page.locator('#lite-log-pane')).toBeHidden();
  await expect(page.locator('#lite-tab-problems')).toBeVisible();
  expect((await foot.boundingBox())!.height).toBeLessThan(50);
  expect((await editor.boundingBox())!.height).toBeGreaterThan(editorTall + tall - 60);
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  await expect(page.locator('#lite-log-pane'), 'folded is kept').toBeHidden();
  await button.focus();
  await page.keyboard.press(' ');
  await expect(page.locator('#lite-log-pane')).toBeVisible();
  expect((await foot.boundingBox())!.height).toBeCloseTo(tall, 0);
  await page.locator('#lite-tab-log').click();
  await expect(page.locator('#lite-log-pane'), 'the open tab folds the panel').toBeHidden();
  await page.locator('#lite-tab-log').click();
  await expect(page.locator('#lite-log-pane')).toBeVisible();
  await page.locator('#lite-tab-log').click();
  await page.locator('#lite-tab-problems').click();
  await expect(page.locator('#lite-problems-pane'), 'another tab opens it again').toBeVisible();
});
