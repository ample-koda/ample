import { test, expect, type Page } from '@playwright/test';
import { freshServerPerTest, openApp } from '../../web/tests/support';

// The keys of the computer play notes (issue 57), with real key presses. startTypingKeys() is what main.js calls. No sound is heard: the keys of the screen show it.
freshServerPerTest();

const start = (page: Page) => page.evaluate(async () => { (await import('/app/typing-keys.js')).startTypingKeys(); });
const lit = (page: Page) => page.locator('#keys-dock .vkb-key.typed').evaluateAll((keys) => keys.map((key) => Number((key as HTMLElement).dataset.pitch)));

test('off for a person who never chose; on, Z plays the lowest C, and the choice is kept', async ({ page }) => {
  await openApp(page);
  await start(page);
  await page.locator('#btn-keys').click();
  const button = page.locator('#keys-dock .keys-typing');
  await expect(button).toHaveText('Keys: off');
  await page.keyboard.down('z');
  expect(await lit(page)).toEqual([]);
  await page.keyboard.up('z');
  await button.click();
  await expect(button).toHaveText('Keys: on');
  await expect(page.locator('#keys-dock .vkb-cap').first()).toHaveText('Z');
  await page.keyboard.down('z');
  expect(await lit(page)).toEqual([48]);
  await page.keyboard.down('q');
  expect(await lit(page)).toEqual([48, 60]);
  await page.keyboard.up('z');
  await page.keyboard.up('q');
  expect(await lit(page)).toEqual([]);
  await page.locator('#btn-keys').click();
  await page.locator('#btn-keys').click();
  await expect(button).toHaveText('Keys: on');
});

test('typing in a field plays nothing, a key with Ctrl plays nothing, and leaving the window ends the note', async ({ page }) => {
  await page.addInitScript(() => {
    localStorage.setItem('ample.workflow', JSON.stringify('nectar'));
    localStorage.setItem('ample.workflow.own', JSON.stringify({ layout: 'ample' }));   // the library with its search field
  });
  await openApp(page);
  await start(page);
  await page.locator('#btn-keys').click();
  const button = page.locator('#keys-dock .keys-typing');
  await expect(button).toHaveText('Keys: on');   // Nectar begins with it on
  await page.locator('#lib-q').click();
  await page.keyboard.down('z');
  expect(await lit(page)).toEqual([]);
  await expect(button).toHaveClass(/dim/);
  await page.keyboard.up('z');
  await expect(page.locator('#lib-q')).toHaveValue('z');
  await page.locator('#lib-q').blur();
  await page.keyboard.down('Control');
  await page.keyboard.down('x');
  expect(await lit(page)).toEqual([]);
  await page.keyboard.up('x');
  await page.keyboard.up('Control');
  await page.keyboard.down('z');
  expect(await lit(page)).toEqual([48]);
  await page.evaluate(() => window.dispatchEvent(new Event('blur')));
  expect(await lit(page)).toEqual([]);
  await page.keyboard.up('z');
});

test('the brackets move an octave and a key outside the layout keeps its own work', async ({ page }) => {
  await openApp(page);
  await start(page);
  await page.evaluate(async () => { (await import('/app/typing-keys.js')).toggleTypingKeys(); });   // opens the keyboard too
  await expect(page.locator('#keys-dock .keys-typing')).toHaveText('Keys: on');
  await page.keyboard.press(']');
  await page.keyboard.down('z');
  expect(await lit(page)).toEqual([60]);
  await page.keyboard.up('z');
  await page.keyboard.press('/');
  await expect(page.locator('#lib-q')).toBeFocused();
});
