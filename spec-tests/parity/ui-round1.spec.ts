import { test, expect } from '@playwright/test';
import { openApp } from '../../web/tests/support';

test.beforeEach(async ({ page }) => { await openApp(page); });

test('the toast is announced and sits in the top layer above an open dialog', async ({ page }) => {
  await page.evaluate(async () => {
    const { toast } = await import('/app/ui.js');
    (document.querySelector('#dlg') as HTMLDialogElement).showModal();
    toast('Something failed');
  });
  const toast = page.locator('#toast');
  await expect(toast).toHaveAttribute('aria-live', 'assertive');
  await expect(toast).toHaveAttribute('role', 'status');
  expect(await toast.evaluate((e) => e.matches(':popover-open'))).toBe(true);
});

test('Backspace in a text field does not delete canvas blocks', async ({ page }) => {
  const before = await page.locator('#cv .node').count();
  expect(before).toBeGreaterThan(0);
  await page.locator('#cv .node').first().click();
  await page.evaluate(() => { const i = document.createElement('input'); i.id = 'probe'; document.body.append(i); i.focus(); });
  await page.keyboard.press('Backspace');
  await page.keyboard.press('Delete');
  expect(await page.locator('#cv .node').count()).toBe(before);
});

test('clickable rows are keyboard operable', async ({ page }) => {
  const label = page.locator('.tlabel:not(.tempo-lane-label)').first();   // the tempo lane has a button of its own
  if (await label.count()) { await expect(label).toHaveAttribute('role', 'button'); await expect(label).toHaveAttribute('tabindex', '0'); }
  const row = page.locator('.pf.click').first();
  await expect(row).toHaveAttribute('role', 'button');
});

// one switch of views on a narrow screen (plan/web-serendipity.md): the bar at the bottom, not the switch over the canvas
test('the view places stay inside a 390 px screen, none is clipped, and there is no second switch', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 800 });
  await expect(page.locator('#vswitch')).toBeHidden();
  const places = page.locator('#phone-nav button:visible');
  await expect(places).toHaveCount(5);
  for (const place of await places.all()) {
    const box = (await place.boundingBox())!;
    expect(box.x).toBeGreaterThanOrEqual(0);
    expect(box.x + box.width).toBeLessThanOrEqual(391);
    expect(box.height).toBeGreaterThanOrEqual(44);
    expect(await place.evaluate((e) => e.scrollWidth <= e.clientWidth)).toBe(true);
  }
});

test('at 390 px the header controls stay on screen and the bottom tab strip scrolls', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 800 });
  for (const id of ['btn-projects', 'btn-save', 'btn-undo', 'btn-build', 'btn-stop', 'btn-help']) {
    const b = await page.locator('#' + id).boundingBox();
    if (!b) continue;
    expect(b.x, id).toBeGreaterThanOrEqual(0);
    expect(b.x + b.width, id).toBeLessThanOrEqual(391);
  }
  // the tabs either scroll (overflow auto) or, in the phone layout (MUI02), fit as a grid of fixed tabs
  expect(await page.locator('#btabs').evaluate((e) => getComputedStyle(e).overflowX === 'auto' || e.scrollWidth <= e.clientWidth + 1)).toBe(true);
  const m = await page.locator('#b-min').boundingBox();
  if (m) expect(m.x + m.width).toBeLessThanOrEqual(391);
  expect(await page.locator('#cv').evaluate((e) => getComputedStyle(e).touchAction)).toBe('none');
});
