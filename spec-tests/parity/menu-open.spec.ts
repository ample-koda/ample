import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// One way in for every menu (web/lib/menu-shell.mjs, wireThingMenu): a right click, Shift+F10, the menu key and a long press open the menu of the thing under them, and the
// browser's own menu does not appear on a thing. The clicks and keys here are real ones: the menu is not opened by a made-up event.
freshServer();

test.beforeEach(async ({ page }) => {
  await openApp(page, { reset: false });
  await page.evaluate(async () => {
    const w = window as any;
    const { wireThingMenu } = await import('/app/ui.js');
    document.body.insertAdjacentHTML('beforeend',
      '<div id="things" style="position:fixed;left:700px;top:200px;width:300px;height:160px;background:#334">'
      + '<div class="thing" id="th1" tabindex="0" style="width:120px;height:60px;background:#556">one</div>'
      + '<input id="txt" value="text" style="margin-top:10px"></div>');
    w.__did = [];
    w.__ctx = [];
    wireThingMenu(document.getElementById('things')!, 'rack-row',
      (event: any) => (event.target?.closest?.('.thing') ? 'th1' : null),
      (thing: string) => ['Open', 'Rename...', 'Delete'].map((label) => ({ label, fn: () => w.__did.push(`${thing}:${label}`) })));
    // after the wiring, on the same element: it sees whether the wiring blocked the menu of the browser
    document.getElementById('things')!.addEventListener('contextmenu', (e) => w.__ctx.push(e.defaultPrevented));
  });
});

const menu = (page) => page.locator('#menu');

test('a right click on a thing opens its menu and the browser menu is blocked; beside a thing nothing opens', async ({ page }) => {
  await page.locator('#th1').click({ button: 'right' });
  await expect(menu(page)).toBeVisible();
  await expect(menu(page).getByText('Rename…', { exact: true })).toBeVisible();
  expect(await page.evaluate(() => (window as any).__ctx)).toEqual([true]);
  await menu(page).getByText('Delete').click();
  expect(await page.evaluate(() => (window as any).__did)).toEqual(['th1:Delete']);
  await page.locator('#things').click({ button: 'right', position: { x: 250, y: 120 } });
  await expect(menu(page)).toBeHidden();
});

test('a text field keeps the menu of the browser, and Shift with the right button is left for MIDI Learn', async ({ page }) => {
  await page.locator('#txt').click({ button: 'right' });
  await expect(menu(page)).toBeHidden();
  await page.locator('#th1').click({ button: 'right', modifiers: ['Shift'] });
  await expect(menu(page)).toBeHidden();
});

test('Shift+F10 and the menu key open the menu of the thing that has the focus, with the focus on its first row, and Escape gives the focus back', async ({ page }) => {
  await page.focus('#th1');
  await page.keyboard.press('Shift+F10');
  await expect(menu(page)).toBeVisible();
  await expect(menu(page).locator('[role=menuitem]').first()).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(menu(page)).toBeHidden();
  await expect(page.locator('#th1')).toBeFocused();
  await page.keyboard.press('ContextMenu');
  await expect(menu(page)).toBeVisible();
  await page.keyboard.press('Enter');
  expect(await page.evaluate(() => (window as any).__did)).toEqual(['th1:Open']);
  const box = await page.locator('#th1').boundingBox();
  await page.keyboard.press('Shift+F10');
  const at = await menu(page).boundingBox();
  expect(Math.abs(at!.x - box!.x)).toBeLessThan(120);
  expect(Math.abs(at!.y - box!.y)).toBeLessThan(120);
});

test('a long press with a finger opens the menu once, and the tap that follows it is not a click on the page', async ({ page }) => {
  const press = (type: string, x: number, y: number) => page.evaluate(({ type, x, y }) => {
    const target = document.getElementById('th1')!;
    target.dispatchEvent(new PointerEvent(type, { bubbles: true, cancelable: true, pointerType: 'touch', isPrimary: true, pointerId: 7, clientX: x, clientY: y }));
  }, { type, x, y });
  await page.evaluate(() => { (window as any).__clicks = 0; document.getElementById('th1')!.addEventListener('click', () => { (window as any).__clicks++; }); });
  await press('pointerdown', 730, 230);
  await page.waitForTimeout(300);
  await expect(menu(page)).toBeHidden();
  await expect(menu(page)).toBeVisible({ timeout: 1500 });
  await press('pointerup', 730, 230);
  await page.locator('#th1').dispatchEvent('click');
  expect(await page.evaluate(() => (window as any).__clicks)).toBe(0);
});

test('a finger that moves away does not open the menu', async ({ page }) => {
  const send = (type: string, x: number, y: number) => page.evaluate(({ type, x, y }) => {
    document.getElementById('th1')!.dispatchEvent(new PointerEvent(type, { bubbles: true, cancelable: true, pointerType: 'touch', isPrimary: true, pointerId: 7, clientX: x, clientY: y }));
  }, { type, x, y });
  await send('pointerdown', 730, 230);
  await send('pointermove', 830, 330);
  await page.waitForTimeout(800);
  await expect(menu(page)).toBeHidden();
});
