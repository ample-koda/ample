import { test, expect, type Page } from '@playwright/test';
import { api, bottomTab, freshServer, openApp } from '../../web/tests/support';

// What a finger taps answers 16 px to each side of its middle (a target of 32), also where its drawing is smaller.
freshServer();
test.use({ hasTouch: true, isMobile: true });

const SONG = `composition "band" { ample 4  tempo 120  master-seed 3 }

midi-clip riff at 1 for 4 {
  notes 1:0:1:45:96 2:0:1:41:96 3:0:1:48:96 4:0:1:43:96
}

synth bass at 1 for 4 {
  from riff.notes -> notes
}

drums beat at 1 for 4 {
  pattern kick:x...x...x...x... snare:....x.......x...
}

mixer console {
  inputs 4
  from bass.audio -> audio1
  from beat.audio -> audio2
}

master out {
  from console.audio -> audio
}
`;

const EVERY = 'button, select, input, [role="slider"], [role="button"]';
const small = (page: Page, within: string, what = EVERY) => page.evaluate(([root, kinds]) => {
  const found: string[] = [];
  for (const e of document.querySelectorAll<HTMLElement>(`${root} :is(${kinds})`)) {
    const r = e.getBoundingClientRect(), x = r.left + r.width / 2, y = r.top + r.height / 2;
    if (!r.width || e.closest('[hidden]') || getComputedStyle(e).visibility === 'hidden') continue;
    const hit = (dx: number, dy: number) => {
      const at = document.elementFromPoint(x + dx, y + dy);
      return Boolean(at && (e === at || e.contains(at) || (e.closest('label')?.contains(at) ?? false)));
    };
    const scrolled = (px: number, py: number) => {   // beyond the edge of a list that scrolls: the finger scrolls it there
      for (let p = e.parentElement; p; p = p.parentElement) {
        const o = getComputedStyle(p), b = p.getBoundingClientRect();
        if (/auto|scroll/.test(o.overflowY) && (py < b.top || py > b.bottom)) return true;
        if (/auto|scroll/.test(o.overflowX) && (px < b.left || px > b.right)) return true;
      }
      return false;
    };
    if (!hit(0, 0)) continue;   // scrolled out of its list, or under a window
    const miss = [[-15, 0], [15, 0], [0, -15], [0, 15]].filter(([dx, dy]) => !hit(dx, dy)
      && !scrolled(x + dx, y + dy) && x + dx > 0 && y + dy > 0 && x + dx < innerWidth && y + dy < innerHeight - 1);
    const name = `${e.className || e.tagName} "${(e.textContent || e.getAttribute('aria-label') || '').trim().slice(0, 14)}"`;
    if (miss.length) found.push(`${name} ${Math.round(r.width)}x${Math.round(r.height)} at ${Math.round(x)},${Math.round(y)}: `
      + miss.map(([dx, dy]) => `${dx},${dy}=${(document.elementFromPoint(x + dx, y + dy) as HTMLElement | null)?.getAttribute('class')}`).join(' '));
  }
  return [...new Set(found)];
}, [within, what]);

async function start(page: Page, width: number, height: number, workflow: string) {
  await page.setViewportSize({ width, height });
  await page.addInitScript((w) => localStorage.setItem('ample.workflow', JSON.stringify(w)), workflow);
  const now = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text: SONG, baseVersion: now.version } });
  await openApp(page, { reset: false });
}

const steps = (page: Page, host: string) => page.locator(`${host} .rack-list`).evaluate((list) => {
  const box = list.getBoundingClientRect(), all = [...list.querySelectorAll('.rack-steps .seqc')].map((s) => s.getBoundingClientRect());
  return { narrowest: Math.floor(Math.min(...all.map((r) => r.width))), lowest: Math.floor(Math.min(...all.map((r) => r.height))),
    row: Math.floor(Math.min(...[...list.querySelectorAll('.rack-row')].map((r) => r.getBoundingClientRect().height))),
    reach: all.every((r) => r.right - box.left <= list.scrollWidth + 1),
    cut: all.filter((r) => r.right > box.left + list.clientWidth + 0.5).length,
    widths: [...list.querySelectorAll('.rack-steps')].map((w) => `${w.clientWidth}/${w.scrollWidth} in ${w.parentElement!.clientWidth} of ${list.clientWidth}`)[0] };
});

for (const [width, height] of [[768, 1024], [1024, 768], [1180, 820]] as const) {
  for (const theme of ['metal', 'neon', 'dark']) {
    test(`${width} by ${height} in ${theme}: the Nectar rack takes a finger`, async ({ page }) => {
      await page.addInitScript((t) => localStorage.setItem('ample.theme', t), theme);
      await start(page, width, height, 'nectar');
      await expect(page.locator('#nectar-rack .rack-row').first()).toBeVisible();
      await expect.poll(() => small(page, '#nectar-work'), { message: 'rack' }).toEqual([]);
      const seen = await steps(page, '#nectar-rack');
      expect(seen.row, 'rows').toBeGreaterThanOrEqual(40);
      expect(Math.min(seen.narrowest, seen.lowest), 'steps').toBeGreaterThanOrEqual(40);
      expect(seen.reach, 'every step can be scrolled to').toBe(true);
      expect(seen.cut, `16 steps fit, so none is beyond the edge (${seen.widths})`).toBe(0);
    });
  }

  test(`${width} by ${height}: the floating rack takes a finger`, async ({ page }) => {
    await start(page, width, height, 'ample');
    await page.evaluate(async () => { await (await import('/app/sequencer.js' as string)).openRack({}); });
    await expect(page.locator('.rack-window .rack-row').first()).toBeVisible();
    await expect.poll(() => small(page, '.rack-window'), { message: 'floating rack' }).toEqual([]);
    expect((await steps(page, '.rack-window')).narrowest, 'steps').toBeGreaterThanOrEqual(32);
    // the window is as high as its rows ask, so a song of a few channels is whole, and the open files stay in sight above it
    const cut = await page.locator('.rack-window .rack-list').evaluate((list) => list.scrollHeight - list.clientHeight);
    expect(cut, 'what falls outside the list').toBeLessThanOrEqual(1);
    const at = (await page.locator('.rack-window').boundingBox())!, tabs = (await page.locator('#tabbar').boundingBox())!;
    expect(at.y, 'the row of open files').toBeGreaterThanOrEqual(tabs.y + tabs.height);
    expect(at.y + at.height).toBeLessThanOrEqual(height);
  });
}

for (const [width, height, workflow, host] of [[1024, 768, 'ample', '#bottom'], [768, 1024, 'ample', '#bottom'], [1180, 820, 'ample', '#bottom'],
  [768, 1024, 'nectar', '#nectar-work'], [844, 390, 'ample', '.mixview']] as const) {
  test(`${width} by ${height} ${workflow}: the mixer takes a finger`, async ({ page }) => {
    await start(page, width, height, workflow);
    if (workflow === 'nectar') await page.locator('.nectar-choose button', { hasText: 'Mixer' }).tap();
    else if (width === 844) await page.locator('#phone-nav button[data-place="mixer"]').tap();
    else await bottomTab(page, 'mixer');
    await expect(page.locator('.mixchan').filter({ visible: true }).first()).toBeVisible();
    // a phone has no height to spare for the numbers under the knobs: there the buttons are what a finger is asked to hit
    await expect.poll(() => small(page, host, width === 844 ? 'button:not(.studio-knob-value)' : EVERY), { message: 'mixer', timeout: 3000 }).toEqual([]);
  });
}

test('with a mouse the rack stays as it is', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 1180, height: 820 }, hasTouch: false, isMobile: false });
  const page = await context.newPage();
  await start(page, 1180, 820, 'nectar');
  await expect(page.locator('#nectar-rack .rack-row').first()).toBeVisible();
  const seen = await steps(page, '#nectar-rack');
  expect([seen.row, seen.narrowest, seen.lowest]).toEqual([30, 22, 22]);
  await context.close();
});

for (const [width, height] of [[844, 390], [390, 844]] as const) {
  test(`a phone ${width} by ${height}: the stars of the toolbox and the crosses take a finger`, async ({ page }) => {
    await start(page, width, height, 'ample');
    if (width === 844) await page.locator('#phone-nav button[data-place="blocks"]').tap();
    await page.locator('#lip-left').tap();
    await expect(page.locator('.tplstar').filter({ visible: true }).first()).toBeVisible();
    await expect.poll(() => small(page, '#left', '.tplstar, .panel-close'), { message: 'toolbox', timeout: 3000 }).toEqual([]);
  });
}
