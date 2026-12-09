import { expect, Page, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';

// The Studio-style layout of Remix: the menu row, the hint panel, the build segment, the fold of the transport bar and the phone layout.
freshServer({ env: { AMPLE_LITE_BUILDS_PER_MINUTE: '500', AMPLE_LITE_BUILDS_PER_HOUR: '5000' } });

const liteUrl = () => launchUrl().replace('/#token=', '/remix/#token=');

async function open(page: Page) {
  await page.goto(liteUrl());
  await page.waitForSelector('html[data-lite-ready="true"]');
}

const hint = (page: Page) => page.locator('#rx-hintline');
const overflow = (page: Page) => page.evaluate(() => {
  const bar = document.querySelector('#rx-transport') as HTMLElement;
  return { page: document.documentElement.scrollWidth - innerWidth, bar: bar.scrollWidth - bar.clientWidth };
});

test('the hint panel follows the mouse and the focus, and falls back to the run state', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await open(page);
  await expect(page.locator('#rx-hint')).toHaveAttribute('aria-hidden', 'true');
  await expect(hint(page)).toHaveText('Ready');
  await page.hover('#lite-stop');
  await expect(hint(page)).toHaveText('Stop the sound');
  await page.hover('#rx-play');
  await expect(hint(page)).toHaveText(/Build the song and play it/);   // data-hint wins over the aria-label
  await page.hover('#rx-loop');
  await expect(hint(page)).toHaveText('Loop: play the sound again and again');
  await page.mouse.move(700, 500);
  await page.mouse.move(701, 505);
  await expect(hint(page)).toHaveText('Ready');
  await page.focus('#rx-view-notes, #lite-demos-btn');
  await expect(hint(page)).not.toHaveText('Ready');
  await expect(page.locator('#rx-song')).not.toHaveText('');
});

test('the logo menu picks the theme and keeps it; File, Demos, Export and Help are there', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await open(page);
  await expect(page.locator('html')).toHaveAttribute('data-rx-theme', 'neon');
  await page.click('#rx-logo');
  await expect(page.locator('#rx-logo-menu')).toBeVisible();
  await expect(page.locator('#rx-logo-menu [role^="menuitem"]:visible')).toHaveText([/Theme: Neon/, /Theme: Dark/, /Docs/]);
  await page.click('[data-theme-pick="dark"]');
  await expect(page.locator('#rx-logo-menu')).toBeHidden();
  await expect(page.locator('html')).toHaveAttribute('data-rx-theme', 'dark');
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  await expect(page.locator('html')).toHaveAttribute('data-rx-theme', 'dark');
  await expect(page.locator('#lite-bar > .rx-menu > button, #lite-bar > button')).toContainText(['Remix', 'File', 'Demos', 'Export', 'Help']);
  // File: its items, Escape closes, and opening Export closes it
  await page.click('#rx-file-btn');
  await expect(page.locator('#rx-file-menu [role="menuitem"]:visible')).toHaveText(['New project', 'New file', 'Upload files', 'Download the project', 'Reset workspace']);
  await page.keyboard.press('Escape');
  await expect(page.locator('#rx-file-menu')).toBeHidden();
  await page.click('#rx-file-btn');
  await page.click('#lite-export-btn');
  await expect(page.locator('#rx-file-menu')).toBeHidden();
  await expect(page.locator('#lite-export-menu')).toBeVisible();
  await page.click('#rx-help-btn');
  await expect(page.locator('#lite-export-menu')).toBeHidden();
  await expect(page.locator('#rx-help-menu')).toBeVisible();
  await page.mouse.click(700, 500);
  await expect(page.locator('#rx-help-menu')).toBeHidden();
  // Demos opens the demo window directly
  await page.click('#lite-demos-btn');
  await expect(page.locator('#lite-demo-dialog')).toBeVisible();
});

test('the build segment fills with the progress of the build and the hint says what runs', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await open(page);
  await page.click('#rx-file-btn');   // the starter song of a new project builds in a few seconds
  await page.click('#lite-new-project');
  await page.fill('#lite-dialog-field', 'Layout');
  await page.click('#lite-dialog-ok');
  await expect(page.locator('#lite-filename')).toHaveText('song.amplet');
  await page.evaluate(() => {
    const segment = document.querySelector('.rx-segment') as HTMLElement, line = document.querySelector('#rx-hintline') as HTMLElement;
    const seen = { states: new Set<string>(), fill: 0, hints: new Set<string>() };
    (window as unknown as { __rx: typeof seen }).__rx = seen;
    const look = () => {
      seen.states.add(segment.dataset.state ?? '');
      seen.fill = Math.max(seen.fill, parseFloat(segment.style.getPropertyValue('--rx-fill')) || 0);
      seen.hints.add(line.textContent ?? '');
    };
    new MutationObserver(look).observe(segment, { attributes: true });
    new MutationObserver(look).observe(line, { childList: true, characterData: true, subtree: true });
    look();
  });
  await page.click('#lite-build');
  await expect(page.locator('#lite-output-info')).toContainText('seconds', { timeout: 90000 });
  await expect(page.locator('.rx-segment')).toHaveAttribute('data-state', 'idle');
  const seen = await page.evaluate(() => {
    const s = (window as unknown as { __rx: { states: Set<string>; fill: number; hints: Set<string> } }).__rx;
    return { states: [...s.states], fill: s.fill, hints: [...s.hints] };
  });
  expect(seen.states).toContain('building');
  expect(seen.fill, 'the real progress of the build reached the segment').toBeGreaterThan(0);
  expect(seen.hints.some((text) => /^Building/.test(text))).toBe(true);
  await expect(hint(page)).toHaveText(/^Playing \u00b7 built in [\d.]+ s$/);   // the built-in line moved here from the top right
  await expect(page.locator('#lite-build')).toHaveText('Build');   // the segment says nothing about playing: Stop is its own button
  // a pause at 0 s says nothing (the same as Stop): wait until the sound has moved
  await expect.poll(() => page.evaluate(() => (document.querySelector('#lite-output') as HTMLAudioElement).currentTime), { timeout: 10000 }).toBeGreaterThan(0.2);
  await page.click('#rx-play');   // one button: pause
  await page.mouse.move(700, 500);   // the hint line shows the run state when the mouse is on nothing
  await expect(hint(page)).toHaveText(/^Paused/);
  await expect(page.locator('#rx-play')).toHaveAttribute('aria-label', 'Play');
  await page.click('#rx-play');
  await page.mouse.move(700, 500);
  await expect(hint(page)).toHaveText(/^Playing/);
  // the strip: a click on it moves the sound, the display shows the time and the tempo
  const before = await page.evaluate(() => (document.querySelector('#lite-output') as HTMLAudioElement).currentTime);
  const box = (await page.locator('#rx-wave').boundingBox())!;
  await page.mouse.click(box.x + box.width * 0.8, box.y + box.height / 2);
  const after = await page.evaluate(() => (document.querySelector('#lite-output') as HTMLAudioElement).currentTime);
  expect(after).toBeGreaterThan(before + 1);
  await expect(page.locator('#rx-lcd-info')).toContainText('BPM');
  await expect(page.locator('#rx-download')).toBeEnabled();
  await page.click('#lite-stop');
  await page.mouse.move(700, 505);
  await expect(hint(page)).toHaveText(/^Ready/);
});

test('the Not saved pill is short, with the full text in its tooltip', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.addInitScript(() => { Object.defineProperty(window, 'indexedDB', { value: undefined, configurable: true }); });
  await page.goto(liteUrl());
  await page.waitForSelector('html[data-lite-ready="true"]');
  const pill = page.locator('#lite-notice');
  await expect(pill).toBeVisible();
  {
    await expect(pill).toHaveText('Not saved \u00b7 download to keep');
    await expect(pill).toHaveAttribute('title', /this browser does not let Remix keep files/);
  }
});

test('the transport bar never overflows at 900, 1280 and 1600 px, and zones fold in the order views, toggles, meter @quarantine', async ({ page }) => {
  await open(page);
  for (const width of [1600, 1280, 900]) {
    await page.setViewportSize({ width, height: 800 });
    await page.waitForTimeout(150);
    expect(await overflow(page), `at ${width}`).toEqual({ page: expect.any(Number), bar: 0 });
    expect((await overflow(page)).page, `the page at ${width}`).toBeLessThanOrEqual(0);
    for (const id of ['#rx-play', '#lite-build', '#rx-time']) await expect(page.locator(id)).toBeVisible();
  }
  const hiddenZones = async () => page.evaluate(() => ['views', 'toggles', 'meter'].map((name) => (document.querySelector(`[data-fold="${name}"]`) as HTMLElement).hidden));
  let last = 0;
  for (let width = 1600; width >= 761; width -= 10) {
    await page.setViewportSize({ width, height: 800 });
    await page.waitForTimeout(100);
    const hidden = await hiddenZones();
    const count = hidden.filter(Boolean).length;
    expect(hidden, `the folded zones at ${width} are the first ones in the order`).toEqual([count > 0, count > 1, count > 2]);
    expect(count, `a narrower window never unfolds (${width})`).toBeGreaterThanOrEqual(last);
    last = count;
    expect((await overflow(page)).bar, `the bar at ${width}`).toBeLessThanOrEqual(0);
  }
  expect(last, 'at 761 px something has folded').toBeGreaterThan(0);
  // the » menu holds what folded
  await page.setViewportSize({ width: 900, height: 800 });
  await page.waitForTimeout(150);
  await page.setViewportSize({ width: 800, height: 800 });
  await page.waitForTimeout(150);
  if (await page.locator('#rx-more-wrap').isVisible()) {
    await page.click('#rx-more');
    await expect(page.locator('#rx-more-menu [role="menuitem"]').first()).toBeVisible();
  }
});

test('a phone: the bar wraps, the file tree is collapsed and nothing runs past the edge', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await open(page);
  expect((await overflow(page)).page).toBeLessThanOrEqual(0);
  await expect(page.locator('#lite-tree')).toBeHidden();
  await expect(page.locator('#lite-files-toggle')).toBeVisible();
  for (const id of ['#rx-play', '#lite-stop', '#rx-time', '#lite-build', '#rx-logo', '#rx-file-btn', '#lite-demos-btn', '#lite-export-btn']) {
    const box = await page.locator(id).boundingBox();
    expect(box, id).not.toBeNull();
    expect(box!.x + box!.width, `${id} is inside the screen`).toBeLessThanOrEqual(391);
  }
  await page.click('#rx-file-btn');
  const menu = (await page.locator('#rx-file-menu').boundingBox())!;
  expect(menu.x).toBeGreaterThanOrEqual(0);
  expect(menu.x + menu.width).toBeLessThanOrEqual(391);
});

for (const [width, height] of [[390, 844], [360, 640]]) {
  test(`a phone ${width}x${height}: the floating Build button is whole, covers nothing, and its label has room for descenders`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await open(page);
    const button = page.locator('#lite-build');
    const inside = async () => {
      const box = (await button.boundingBox())!;
      expect(box.x, 'left').toBeGreaterThanOrEqual(0);
      expect(box.y, 'top').toBeGreaterThanOrEqual(0);
      expect(box.x + box.width, 'right').toBeLessThanOrEqual(width);
      expect(box.y + box.height, 'bottom').toBeLessThanOrEqual(height - 12 + 0.5);
      return box;
    };
    await inside();
    // the label is not clipped: no fixed height smaller than its text, and a roomy line height; checked with descenders and accents
    const clip = await button.evaluate((element) => {
      const real = element.textContent;
      element.textContent = 'Agjpqy \u00c9\u00c5';
      const style = getComputedStyle(element);
      const result = {
        clipped: element.scrollHeight > element.clientHeight + 1,
        ratio: parseFloat(style.lineHeight) / parseFloat(style.fontSize),
        padding: parseFloat(style.paddingTop) + parseFloat(style.paddingBottom),
        height: element.clientHeight,
      };
      element.textContent = real;
      return result;
    });
    expect(clip.clipped).toBe(false);
    expect(clip.ratio).toBeGreaterThanOrEqual(1.2);
    expect(clip.height).toBeGreaterThanOrEqual(40);
    // the end of the page stays above the button, and the last line of the editor can be scrolled to without the button on it
    await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight));
    const foot = (await page.locator('#lite-foot').boundingBox())!;
    const floating = (await button.boundingBox())!;
    expect(foot.y + foot.height, 'the console ends above the button').toBeLessThanOrEqual(floating.y + 0.5);
    await page.locator('#lite-editor .cm-content').click();
    await page.keyboard.press('Control+End');
    const last = page.locator('#lite-editor .cm-line').last();
    await last.scrollIntoViewIfNeeded();
    await page.evaluate(() => { const line = [...document.querySelectorAll('#lite-editor .cm-line')].pop()!; line.scrollIntoView({ block: 'center' }); });
    const line = (await last.boundingBox())!;
    const now = (await button.boundingBox())!;
    const overlap = line.x < now.x + now.width && line.x + line.width > now.x && line.y < now.y + now.height && line.y + line.height > now.y;
    expect(overlap, 'the last editor line is not under the button').toBe(false);
  });

  test(`a phone ${width}: Listen and its picker are in the bar, the old row is hidden, a section plays, nothing is clipped`, async ({ page }) => {
    await page.setViewportSize({ width, height: 800 });
    await open(page);
    await page.click('#lite-demos-btn');
    await page.locator('#lite-demo-list li[data-demo="pixel-quest"] button').click();
    await expect(page.locator('#lite-editor .cm-content')).toContainText('PIXEL QUEST');
    await expect(page.locator('#lite-listen')).toBeHidden();
    await expect(page.locator('#rx-transport #lite-listen-play')).toBeVisible();
    await expect(page.locator('#rx-transport #lite-listen-target')).toBeVisible();
    await page.selectOption('#lite-listen-target', 'bars');
    await expect(page.locator('#rx-transport #lite-listen-range')).toBeVisible();
    await page.fill('#lite-listen-first', '1'); await page.locator('#lite-listen-first').dispatchEvent('change');
    await page.fill('#lite-listen-last', '2'); await page.locator('#lite-listen-last').dispatchEvent('change');
    await page.click('#lite-listen-play');
    await page.mouse.move(200, 600);   // the hint shows the Listen status when the mouse is on nothing
    await expect(hint(page)).toContainText('hearing build #1 (bars 1-2)', { timeout: 90000 });   // the Listen status is in the hint panel
    await expect(page.locator('#lite-listen')).toHaveAttribute('data-playing', 'true');
    for (const id of ['#lite-listen-play', '#lite-listen-target', '#lite-listen-first', '#lite-listen-last']) {
      const box = (await page.locator(id).boundingBox())!;
      expect(box.x, id).toBeGreaterThanOrEqual(0);
      expect(box.x + box.width, id).toBeLessThanOrEqual(width);
    }
    expect((await overflow(page)).page).toBeLessThanOrEqual(0);
    await page.click('#lite-listen-play');   // Stop
    await page.mouse.move(220, 620);
    await expect(hint(page)).toHaveText('Stopped');
    // on a wide window the row is back and the controls are in it
    await page.setViewportSize({ width: 1280, height: 800 });
    await expect(page.locator('#lite-listen #lite-listen-play')).toBeVisible();
    await expect(page.locator('#lite-listen')).toBeVisible();
  });
}

test('a long build log scrolls inside the panel, the page does not scroll', async ({ page }) => {
  await page.setViewportSize({ width: 1600, height: 900 });
  await open(page);
  await page.click('#lite-tab-log');
  await page.evaluate(() => {
    const log = document.querySelector('#lite-log')!;
    for (let i = 0; i < 500; i++) { const line = document.createElement('div'); line.textContent = `+${i}.0 s  line ${i} Agjpqy ÉÅ`; log.append(line); }
  });
  const sizes = await page.evaluate(() => ({
    page: document.scrollingElement!.scrollHeight - innerHeight,
    pane: (document.querySelector('#lite-log-pane') as HTMLElement).scrollHeight - (document.querySelector('#lite-log-pane') as HTMLElement).clientHeight,
  }));
  expect(sizes.page).toBeLessThanOrEqual(0);
  expect(sizes.pane).toBeGreaterThan(0);
});

test('the splitter resizes the bottom panel, keeps the height over a reload and leaves the editor its minimum', async ({ page }) => {
  await page.setViewportSize({ width: 1400, height: 800 });
  await open(page);
  const foot = page.locator('#lite-foot');
  const split = page.locator('#rx-split');
  const start = (await foot.boundingBox())!.height;
  const box = (await split.boundingBox())!;
  const x = box.x + box.width / 2;
  const y = box.y + box.height / 2;
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x, y - 100, { steps: 5 });
  await page.mouse.up();
  const taller = (await foot.boundingBox())!.height;
  expect(taller).toBeGreaterThan(start + 80);
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  expect(Math.abs((await foot.boundingBox())!.height - taller)).toBeLessThan(2);
  await split.focus();
  await page.keyboard.press('ArrowDown');
  expect((await foot.boundingBox())!.height).toBeLessThan(taller);
  await page.keyboard.press('End');
  const top = (await page.locator('#lite-main').boundingBox())!;
  expect(top.height, 'the editor keeps its minimum').toBeGreaterThanOrEqual(119);
  await page.keyboard.press('Home');
  const tabs = (await page.locator('.lite-tabs').boundingBox())!;
  expect((await foot.boundingBox())!.height).toBeLessThan(tabs.height + 8);
  await split.dblclick();
  expect(Math.abs((await foot.boundingBox())!.height - start)).toBeLessThan(2);
});

for (const [width, height] of [[390, 844], [360, 640]]) {
  test(`a phone ${width}x${height}: the opening state does not run past the edge and the log scrolls on its own`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await page.goto(liteUrl());
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    await page.waitForSelector('html[data-lite-ready="true"]');
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    const bad = await page.evaluate(() => [...document.querySelectorAll('button, select, input, a')].filter((e) => {
      const r = e.getBoundingClientRect();
      return r.width > 0 && r.height > 0 && getComputedStyle(e).visibility !== 'hidden' && (r.right > innerWidth + 0.5 || r.left < -0.5);
    }).map((e) => e.id || e.className));
    expect(bad).toEqual([]);
    await page.click('#lite-tab-log');
    await page.evaluate(() => {
      const log = document.querySelector('#lite-log')!;
      for (let i = 0; i < 300; i++) { const line = document.createElement('div'); line.textContent = `line ${i}`; log.append(line); }
    });
    const pane = await page.evaluate(() => { const p = document.querySelector('#lite-log-pane') as HTMLElement; return p.scrollHeight > p.clientHeight; });
    expect(pane).toBe(true);
  });
}
