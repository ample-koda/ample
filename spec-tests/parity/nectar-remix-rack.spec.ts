import { expect, Page, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';

// The channel rack of Remix (issue 61): Code is first for who never chose, a click changes one character of the song and Undo gives it back.
freshServer();
const liteUrl = () => launchUrl().replace('/#token=', '/remix/#token=');

async function start(page: Page, keep: Record<string, string> = {}) {
  await page.addInitScript((values) => { for (const [key, value] of Object.entries(values)) if (localStorage.getItem(key) === null) localStorage.setItem(key, value); }, keep);
  await page.goto(liteUrl());
  await page.waitForSelector('html[data-lite-ready="true"]');
}
async function newProject(page: Page) {
  await page.click('#rx-file-btn');
  await page.click('#lite-new-project');
  await page.fill('#lite-dialog-field', 'Rack');
  await page.click('#lite-dialog-ok');
  await expect(page.locator('#lite-filename')).toHaveText('song.amplet');
}
const code = (page: Page) => page.locator('.rx-rack-lines').first().innerText();

test('without a choice the code is open, and the tab that is chosen stays after a reload', async ({ page }) => {
  await start(page);
  await newProject(page);
  await expect(page.locator('#rx-song-code')).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('#lite-editor')).toBeVisible();
  await page.click('#rx-song-rack');
  await expect(page.locator('#lite-editor')).toBeHidden();
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  await expect(page.locator('#rx-song-rack')).toHaveAttribute('aria-selected', 'true');
});

test('with Nectar the rack is first, a click changes one character and Ctrl+Z gives it back', async ({ page }) => {
  await start(page, { 'ample.workflow': '"nectar"' });
  await newProject(page);
  await expect(page.locator('#rx-song-rack')).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('.rx-rack-row')).toHaveCount(4);
  const before = await code(page);
  const step = page.getByRole('button', { name: 'Hat step 6', exact: true });
  await step.click();
  await expect(step).toHaveAttribute('aria-pressed', 'true');
  const after = await code(page);
  expect(after.length).toBe(before.length);
  expect([...after].filter((c, i) => c !== before[i]).length).toBe(1);
  await expect(page.locator('.rx-rack-lines mark')).toHaveText('x');
  await step.focus();
  await page.keyboard.press('Control+z');
  await expect(step).toHaveAttribute('aria-pressed', 'false');
  expect(await code(page)).toBe(before);
});

test('Workflow: Nectar in the menu shows the rack, starts a new project with the beat and is kept', async ({ page }) => {
  await start(page);
  await newProject(page);
  await page.click('#rx-logo');
  await page.getByRole('menuitemradio', { name: 'Workflow: Nectar' }).click();
  await expect(page.locator('#rx-song-rack')).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('.rx-song-panel')).toContainText('This song has no drums yet');   // the open song is not touched
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  await expect(page.locator('#rx-song-rack')).toHaveAttribute('aria-selected', 'true');
  await newProject(page);
  await expect(page.locator('.rx-rack-row')).toHaveCount(4);
  await page.click('#rx-logo');
  await expect(page.getByRole('menuitemradio', { name: 'Workflow: Nectar' })).toHaveAttribute('aria-checked', 'true');
  await page.getByRole('menuitemradio', { name: 'Workflow: AMPLE' }).click();
  await expect(page.locator('#rx-song-code')).toHaveAttribute('aria-selected', 'true');
});

test('a song without drums offers a beat, and the code of the rack leads to its lines', async ({ page }) => {
  await start(page);
  await newProject(page);   // the starter song has its beat as notes
  await page.click('#rx-song-rack');
  await page.getByRole('button', { name: 'Add a beat' }).click();
  await expect(page.locator('.rx-rack-row')).toHaveCount(4);
  await page.locator('.rx-rack-lines').first().click();
  await expect(page.locator('#lite-editor')).toBeVisible();
  await expect(page.locator('#lite-editor .cm-content')).toContainText('kit ample-circuit');
  await expect(page.locator('#lite-problem-count')).toHaveText('none');
});
