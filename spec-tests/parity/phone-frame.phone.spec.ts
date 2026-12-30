import { test, expect, Page } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// The frame of a phone (plan/web-serendipity.md, "The phone"): a rail when it lies down, a bar when it stands up, one view at a time, everything else in More.
const PORTRAIT = { width: 390, height: 844 }, LANDSCAPE = [{ width: 844, height: 390 }, { width: 667, height: 375 }, { width: 915, height: 412 }];
test.beforeEach(async ({ page }) => { await openApp(page); });

const box = async (page: Page, selector: string) => (await page.locator(selector).boundingBox())!;
const places = (page: Page) => page.locator('#phone-nav button:visible').allTextContents().then((all) => all.map((text) => text.slice(1)));
const noneHidden = (page: Page) => expect(page.locator('#statusbar, #btabs, #vswitch, .nectar-choose').filter({ visible: true })).toHaveCount(0);

test('standing up: one row at the top, five places at the bottom, no status line and no second row of tabs', async ({ page }) => {
  await expect(page.locator('body')).toHaveAttribute('data-frame', 'bar');
  expect(await places(page)).toEqual(['Rack', 'Playlist', 'Mixer', 'Piano roll', 'More']);
  expect((await box(page, 'header')).height).toBeLessThanOrEqual(46);
  const nav = await box(page, '#phone-nav');
  expect(nav.y + nav.height).toBeGreaterThanOrEqual(PORTRAIT.height - 1);
  await noneHidden(page);
});

test('lying down: a rail of 56 at the left, the view gets at least three quarters of the height, nothing scrolls sideways', async ({ page }) => {
  for (const size of LANDSCAPE) {
    await page.setViewportSize(size);
    await expect(page.locator('body')).toHaveAttribute('data-frame', 'rail');
    expect(await places(page)).toEqual(['Rack', 'Playlist', 'Mixer', 'Piano roll', 'Blocks', 'Source']);
    const nav = await box(page, '#phone-nav'), view = await box(page, '#canvaswrap'), top = await box(page, 'header');
    expect([Math.round(nav.x), Math.round(nav.width)]).toEqual([0, 56]);
    expect(view.x).toBeGreaterThanOrEqual(56);
    expect(top.height).toBeLessThanOrEqual(46);
    expect(view.height / size.height).toBeGreaterThanOrEqual(0.75);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(size.width);
    for (const control of ['#menubar .mb-all', '#btn-undo', '#btn-preview', '#tb-record', '#tb-place', '#tb-tempo', '#btn-more']) {
      await expect(page.locator(control), `${control} at ${size.width}`).toBeInViewport({ ratio: 1 });
      expect((await box(page, control)).height, control).toBeGreaterThanOrEqual(43.5);
    }
    await noneHidden(page);
  }
});

test('each place shows its view and says that it is the one in view, in both positions', async ({ page }) => {
  for (const size of [LANDSCAPE[0], PORTRAIT]) {
    await page.setViewportSize(size);
    for (const [place, view] of [['rack', '#nectar-rack'], ['playlist', '#nectar-playlist'], ['mixer', '#nectar-mixer']]) {
      await page.locator(`#phone-nav [data-place="${place}"]`).tap();
      await expect(page.locator(view)).toBeVisible();
      await expect(page.locator('.nectar-part:visible')).toHaveCount(1);
      await expect(page.locator('#phone-nav [aria-current="page"]')).toHaveAttribute('data-place', place);
    }
  }
  await page.setViewportSize(LANDSCAPE[0]);
  for (const [place, view] of [['source', '#se'], ['blocks', '#cv']]) {
    await page.locator(`#phone-nav [data-place="${place}"]`).tap();
    await expect(page.locator(view)).toBeVisible();
    await expect(page.locator('#phone-nav [aria-current="page"]')).toHaveAttribute('data-place', place);
  }
});

test('More holds the panels and the other views, and a panel opens as a sheet', async ({ page }) => {
  await page.locator('#phone-nav [data-place="more"]').tap();
  for (const name of ['Arrangement', 'Branches', 'History', 'Project', 'Variants', 'Assistant', 'Log', 'Blocks', 'Source', 'Assets', 'Branch manager',
    'Redo', 'New song', 'Projects…']) await expect(page.locator('#more-popup').getByRole('menuitem', { name, exact: true }), name).toBeVisible();
  await page.locator('#more-popup [data-panel="hist"]').tap();
  await expect(page.locator('#b-hist')).toBeVisible();
  const sheet = await box(page, '#bbody'), nav = await box(page, '#phone-nav');
  expect(sheet.y + sheet.height).toBeLessThanOrEqual(nav.y + 2);
});

test('a screen that is no phone has the layout of the desktop', async ({ page }) => {
  await page.locator('#phone-nav [data-place="rack"]').tap();
  await expect(page.locator('#nectar-rack')).toBeVisible();
  await page.setViewportSize({ width: 1180, height: 820 });
  await expect(page.locator('body')).not.toHaveAttribute('data-frame', /./);
  await expect(page.locator('#phone-nav')).toBeHidden();
  await expect(page.locator('#cv')).toBeVisible();
  await expect(page.locator('#vswitch')).toBeVisible();
});

// Lying down the height goes to the view: what is worked on in it, under its own row of tools, gets three quarters of the screen.
const SURFACES: [string, string][] = [['Rack', '.rack-list'], ['Playlist', '#b-playlist .pl-scroll'], ['Mixer', '.mix-host .mixview'],
  ['Blocks', '#cv'], ['Source', '#se-cm'], ['Piano roll', 'dialog.mls-panel[open] .mls-body']];
for (const [width, height] of [[844, 390], [667, 375]]) {
  for (const [place, surface] of SURFACES) {
    test(`${place} at ${width}x${height}: the view has the height, nothing is wider than the screen, the rail stays clear`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      if (place === 'Piano roll') {
        await page.locator('#phone-nav button', { hasText: place }).tap();
        const clip = page.locator('#menu [role="menuitem"]').first();
        if (await clip.isVisible().catch(() => false)) await clip.tap();
      } else await page.locator('#phone-nav button', { hasText: place }).tap();
      const view = page.locator(surface).first();
      await expect(view).toBeVisible();
      await page.waitForTimeout(500);   // the view is drawn again when the song and the frame have settled
      const at = (await view.boundingBox())!;
      expect(at.height / height, `${place}: ${Math.round(at.height)} of ${height}`).toBeGreaterThanOrEqual(0.75);
      expect(at.x + at.width).toBeLessThanOrEqual(width + 1);
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
      if (place === 'Piano roll') return;   // it covers the frame: its own close button leads back
      const nav = await box(page, '#phone-nav'), top = await box(page, 'header');
      expect(at.x).toBeGreaterThanOrEqual(nav.x + nav.width - 1);
      expect(at.y).toBeGreaterThanOrEqual(top.y + top.height - 1);
    });
  }
}

test('the sixteenth step of the rack lies inside the view lying down', async ({ page }) => {
  for (const { width, height } of LANDSCAPE) {
    await page.setViewportSize({ width, height });
    await page.locator('#phone-nav button', { hasText: 'Rack' }).tap();
    // the rows are drawn anew when the size changes, so the two edges are read in one go
    await expect.poll(() => page.evaluate(() => {
      const list = document.querySelector('.rack-list')?.getBoundingClientRect();
      const last = document.querySelector('.rack-steps')?.querySelectorAll('.seqc')[15]?.getBoundingClientRect();
      return last && list ? last.right - list.right : Infinity;
    }), { message: `${width}` }).toBeLessThanOrEqual(0.5);
  }
});

test('the blocks never open on bare canvas: when the view holds none, a block is brought into it', async ({ page }) => {
  await page.setViewportSize({ width: 844, height: 390 });
  await page.locator('#phone-nav button', { hasText: 'Blocks' }).tap();
  await page.evaluate(async () => { const { S } = await import('/app/store.js' as any); S.view = { ...S.view, x: -20000, y: -20000 }; });
  await page.locator('#phone-nav button', { hasText: 'Rack' }).tap();
  await page.locator('#phone-nav button', { hasText: 'Blocks' }).tap();
  await expect(page.locator('#cv .node').first()).toBeVisible();
  await expect.poll(() => page.locator('#cv .node').evaluateAll((all) => all.filter((n) => {
    const r = n.getBoundingClientRect(), c = document.querySelector('#cv')!.getBoundingClientRect();
    return r.right > c.left && r.left < c.right && r.bottom > c.top && r.top < c.bottom;
  }).length)).toBeGreaterThan(0);
});
