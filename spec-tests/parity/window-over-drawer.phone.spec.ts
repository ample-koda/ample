import { expect, test, type Page } from '@playwright/test';
import { addTemplateBlock, freshServer, node, openApp } from '../../web/tests/support';

// A window that is opened from the Properties drawer of a phone lies over the drawer, not under it, and every way to close the window gives the drawer back.
freshServer();
const drawer = (page: Page) => page.locator('#work.dr-R #right');
/** What a finger meets at a place inside the drawer: the window or the drawer. */
const onTop = (page: Page) => page.evaluate(() => {
  const { left, width, top, height } = document.querySelector('#right')!.getBoundingClientRect();
  const at = document.elementFromPoint(left + width / 2, top + height / 3);
  return at?.closest('dialog') ? 'window' : at?.closest('#right') ? 'drawer' : at?.id || at?.tagName;
});
async function openDrawer(page: Page, type: string) {
  await addTemplateBlock(page, type, `d-${type}`);
  await node(page, `d-${type}`).evaluate((e: HTMLElement) => { for (const t of ['pointerdown', 'pointerup']) e.dispatchEvent(new PointerEvent(t, { bubbles: true, button: 0, pointerId: 1 })); });
  await page.locator('#btn-more').tap();
  await page.locator('#more-popup').getByRole('menuitem', { name: 'Properties' }).tap();
  await expect(drawer(page)).toBeVisible();
  await expect(drawer(page)).toContainText(`${type === 'bass' ? 'Bass' : 'MIDI clip'}`);
}

for (const [how, close] of [
  ['Back', (page: Page) => page.goBack()],
  ['Esc', (page: Page) => page.keyboard.press('Escape')],
  ['its own button', (page: Page) => page.locator('dialog.studio-floating[open] .studio-close').tap()],
] as const) {
  test(`the large window of a block lies over the drawer, and ${how} gives the drawer back`, async ({ page }) => {
    await openApp(page, { reset: false });
    await openDrawer(page, 'bass');
    for (let round = 0; round < 2; round++) {   // the second time the window opens again over the same drawer
      await drawer(page).getByRole('button', { name: 'Open advanced controls' }).tap();
      const window = page.locator('dialog.studio-floating[open]');
      await expect(window).toBeVisible();
      await expect.poll(() => onTop(page)).toBe('window');
      await window.getByRole('slider', { name: 'gain' }).tap();   // a control in it can be reached
      await close(page);
      await expect(window).toHaveCount(0);
      await expect(drawer(page)).toBeVisible();
      expect(await onTop(page)).toBe('drawer');
    }
  });
}

test('AMPLE Jam opens over the drawer too, and a drawer that is opened later lies over the windows', async ({ page }) => {
  await openApp(page, { reset: false });
  await openDrawer(page, 'midi-clip');
  await drawer(page).getByRole('button', { name: 'Open advanced controls' }).tap();
  await expect.poll(() => onTop(page)).toBe('window');
  await page.evaluate(() => { (document.querySelector('#drawer-back') as HTMLElement).click(); (document.querySelector('#tg-right') as HTMLElement).click(); });
  await expect(drawer(page)).toBeVisible();
  expect(await onTop(page)).toBe('drawer');
  await drawer(page).getByRole('button', { name: 'AMPLE Jam' }).tap();
  await expect.poll(() => onTop(page)).toBe('window');
});
