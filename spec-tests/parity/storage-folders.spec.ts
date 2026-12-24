import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { test, expect } from '@playwright/test';
import { freshServer, openApp, ownServer } from '../../web/tests/support';

// SA-05: a project names folders outside it for its takes; the Studio asks once, on this computer, and the person can use another folder in their place.
const outside = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-folders-'));
const theirs = path.join(outside, 'their-disk', 'takes');
const mine = path.join(outside, 'mine');
const network = '\\\\studio-nas.example\\ample\\archive';
const options = JSON.stringify({ dataPath: theirs, archivePath: network });
freshServer({ files: { '.ample/storage.json': options } });
test.afterAll(() => fs.rmSync(outside, { recursive: true, force: true }));

test('the folders of a received project are asked about, one is replaced, and the answers can be changed on the Storage page', async ({ page }) => {
  await openApp(page);
  const dialog = page.locator('dialog.folder-consent');
  await expect(dialog).toBeVisible();
  const cards = dialog.locator('.fc-card');
  await expect(cards).toHaveCount(2);
  await expect(cards.nth(0)).toContainText('Not on this computer');
  await expect(cards.nth(1)).toContainText('On another computer');
  await expect(cards.nth(0).getByRole('radio', { name: /Keep the takes in the project/ })).toBeChecked();
  await expect(cards.nth(1).getByRole('radio', { name: /Do not archive/ })).toBeChecked();
  await expect(dialog.locator('.fc-buttons .primary')).toBeInViewport();

  // another folder needs its path
  await cards.nth(0).getByRole('radio', { name: /Use another folder/ }).check();
  await dialog.locator('.fc-buttons .primary').click();
  await expect(cards.nth(0).getByRole('alert')).toHaveText('Fill in the folder to use.');
  await cards.nth(0).locator('.fc-target').fill('not-a-whole-path');
  await dialog.locator('.fc-buttons .primary').click();
  await expect(dialog.locator(':scope > .fc-error')).toContainText('AMP5603');
  await cards.nth(0).locator('.fc-target').fill(mine);
  await dialog.locator('.fc-buttons .primary').click();
  await expect(dialog).toHaveCount(0);
  expect(fs.existsSync(mine)).toBe(true);
  expect(fs.existsSync(theirs)).toBe(false);
  expect(fs.readFileSync(path.join(ownServer()!.folder, '.ample', 'storage.json'), 'utf8')).toBe(options);

  // no second question, and the Storage page shows and changes the answers
  await page.reload();
  await expect(page.locator('#btn-save')).toBeVisible();
  await page.evaluate(() => import('/app/projects.js').then((m) => m.openProjects('storage')));
  await expect(page.locator('.st-folder').first()).toContainText(`replaced by ${mine}`);
  await expect(dialog).toHaveCount(0);
  await page.locator('#st-folders').click();
  await cards.nth(0).getByRole('radio', { name: /Keep the takes in the project/ }).check();
  await dialog.locator('.fc-buttons .primary').click();
  await expect(page.locator('.st-folder').first()).toContainText('not used');
});

test('saving another option does not bring back an archive folder that was refused', async ({ page }) => {
  const file = path.join(ownServer()!.folder, '.ample', 'storage.json');
  const refused = path.join(outside, 'refused') + ' ';   // one space at the end is enough: a page that sends the field back trimmed names a "new" folder
  fs.writeFileSync(file, JSON.stringify({ archivePath: refused }));
  await openApp(page, { reset: false });
  const dialog = page.locator('dialog.folder-consent');
  await dialog.getByRole('radio', { name: /Do not archive/ }).check();
  await dialog.locator('.fc-buttons .primary').click();
  await expect(dialog).toHaveCount(0);
  await page.evaluate(() => import('/app/projects.js').then((m) => m.openProjects('storage')));
  await page.locator('#st-limit').fill('7');
  const sent = page.waitForRequest((r) => r.url().endsWith('/api/storage/settings') && r.method() === 'POST');
  await page.locator('#st-save').click();
  expect((await sent).postDataJSON()).not.toHaveProperty('archivePath');
  await expect(page.locator('#toast')).toContainText('Storage options saved.');
  expect(JSON.parse(fs.readFileSync(file, 'utf8'))).toMatchObject({ softLimitGb: 7, archivePath: refused });
  await expect(page.locator('.st-folder').first()).toContainText('not used');
});
