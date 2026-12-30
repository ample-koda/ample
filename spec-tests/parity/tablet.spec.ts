import { test, expect, type Page } from '@playwright/test';
import { api, bottomTab, freshServer, openApp } from '../../web/tests/support';

// A tablet has the layout of the desktop and is used with a finger: what is tapped there is at least 40 by 40, and the board does not open bare.
test.use({ hasTouch: true, isMobile: true });
freshServer();

const small = (page: Page) => page.evaluate(() => {
  const what = ':is(header,#tabbar,#btabs,#ltabs,#vswitch,#zoomctl,.pl-toolbar) :is(button,select,[role=tab]), .panel-close, .tab-x, '
    + '.tplstar, .pl-ms, .pl-fold';
  const narrow = [...document.querySelectorAll('.mixms button')].map((e) => ({ e, r: e.getBoundingClientRect() }));
  const overlaps = narrow.filter(({ r }, i) => r.width > 0 && (r.height < 39.5 || r.width < 31.5
    || (narrow[i + 1] && narrow[i + 1].r.top === r.top && narrow[i + 1].r.left < r.right - 0.5))).map(({ r }) => `mute or solo ${r.width}x${r.height}`);
  return overlaps.concat([...document.querySelectorAll(what)].filter((e) => {
    const r = e.getBoundingClientRect();
    return r.width > 0 && r.top >= 0 && r.bottom <= innerHeight && r.right <= innerWidth && (r.width < 39.5 || r.height < 39.5);
  }).map((e) => { const r = e.getBoundingClientRect(); return `${e.id || e.className} ${Math.round(r.width)}x${Math.round(r.height)}`; }));
});

for (const [width, height] of [[1024, 768], [768, 1024], [1180, 820]] as const) {
  test(`${width} by ${height}: what is tapped is big enough for a finger`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
    await openApp(page);
    await expect(page.locator('#cv .node').first()).toBeVisible();
    const inSight = () => page.locator('#cv .node').evaluateAll((all) => {
      const c = document.querySelector('#cv')!.getBoundingClientRect();
      return all.filter((n) => { const r = n.getBoundingClientRect(); return r.right > c.left && r.left < c.right && r.bottom > c.top && r.top < c.bottom; }).length;
    });
    await expect.poll(inSight).toBeGreaterThan(0);
    await expect.poll(() => small(page)).toEqual([]);
    for (const tab of ['playlist', 'mixer']) {
      await bottomTab(page, tab);
      await expect.poll(() => small(page), { message: tab }).toEqual([]);
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width + 1);
    expect((await page.locator('header').boundingBox())!.height, 'the header leaves the room to the work').toBeLessThan(height * 0.2);
  });
}

test('768 by 1024: after a fit no block lies under the row of views', async ({ page }) => {
  await page.setViewportSize({ width: 768, height: 1024 });
  // many sources into one mixer: a board that is higher than wide, so the fit uses the whole height
  const names = Array.from({ length: 14 }, (_, i) => `s${i + 1}`);
  const sources = names.map((n) => `synth ${n} {\n  wave saw\n}`).join('\n');
  const mixer = `mixer m {\n  inputs 14\n${names.map((n, i) => `  from ${n}.audio -> audio${i + 1}`).join('\n')}\n}`;
  const now = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: now.version,
    text: `composition "tall" { ample 4  tempo 125  master-seed 1 }\n${sources}\n${mixer}\n` } });
  await openApp(page, { reset: false });
  await expect(page.locator('#cv .node').first()).toBeVisible();
  await page.evaluate(async () => (await import('/app/canvas.js' as string)).fit(true));
  const under = () => page.evaluate(() => {
    const v = document.querySelector('#vswitch')!.getBoundingClientRect();
    return [...document.querySelectorAll('#cv .node')].filter((n) => {
      const r = n.getBoundingClientRect();
      return r.left < v.right && r.right > v.left && r.top < v.bottom && r.bottom > v.top;
    }).map((n) => (n as HTMLElement).dataset.id);
  });
  await expect.poll(under).toEqual([]);
});
