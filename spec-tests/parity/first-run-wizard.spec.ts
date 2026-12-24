import { test, expect, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// The first start of a new project (issue 26): one question, before anything else can be used. "Not now" keeps AMPLE as it was and is not asked again.
freshServer({ firstRun: true });
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

const pending = (page: Page) => page.evaluate(async () =>
  (await (await fetch('/api/project/first-run', { headers: { 'X-Ample-Token': sessionStorage.getItem('ample.token') || '' } })).json()).pending);
const openPath = (page: Page) => page.evaluate(async () => (await import('/app/store.js')).S.path);
const workflow = (page: Page) => page.evaluate(async () => (await import('/app/workflow.js')).workflow());

test('the question shows first, no card is chosen, and nothing behind it can be used', async ({ page }) => {
  await expect(page.locator('#fr')).toBeVisible();
  await expect(page.locator('#fr-title')).toHaveText('How do you like to work?');
  await expect(page.locator('#fr [role="radio"][aria-checked="true"]')).toHaveCount(0);
  await expect(page.locator('#fr-start')).toBeDisabled();
  expect(await page.evaluate(() => [...document.body.children].some((node) => (node as HTMLElement).inert))).toBe(true);
  await expect(page.locator('#fr')).not.toContainText(/\bFL\b/);
});

test('the arrows choose a card and it can be changed before Start', async ({ page }) => {
  await expect(page.locator('#fr')).toBeVisible();   // a key before the question is there goes nowhere
  await page.keyboard.press('ArrowRight');
  await expect(page.locator('#fr-card-ample')).toHaveAttribute('aria-checked', 'true');
  await page.keyboard.press('ArrowRight');
  await expect(page.locator('#fr-card-nectar')).toHaveAttribute('aria-checked', 'true');
  await expect(page.locator('#fr-card-ample')).toHaveAttribute('aria-checked', 'false');
  await expect(page.locator('#fr-start')).toBeEnabled();
  await page.reload();
  await expect(page.locator('#fr')).toBeVisible();   // nothing was started: it asks again
  expect(await pending(page)).toBe(true);
});

test('Esc is "Not now": the demo song opens, the workflow stays AMPLE, and the next start does not ask', async ({ page }) => {
  await expect(page.locator('#fr')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.locator('#fr')).toHaveCount(0);
  await expect.poll(() => openPath(page)).toBe('demo.amplet');
  expect(await workflow(page)).toBe('ample');
  expect(await page.evaluate(() => localStorage.getItem('ample.workflow'))).toBeNull();
  await expect.poll(() => pending(page)).toBe(false);
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await expect(page.locator('#fr')).toHaveCount(0);
});
