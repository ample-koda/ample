import { test, expect, type Page } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// A project from before the first-run field gets no question: it opens as it was, with one line that says the other way to work exists. Nothing plays by itself.
freshServer({
  firstRun: true,
  prepare: (_cli, folder) => {
    const file = path.join(folder, '.ample', 'project.json');
    const json = JSON.parse(fs.readFileSync(file, 'utf8'));
    delete json.settings.firstRun;
    fs.writeFileSync(file, JSON.stringify(json, null, 2) + '\n');
  },
});

const state = (page: Page) => page.evaluate(async () =>
  (await fetch('/api/project/first-run', { headers: { 'X-Ample-Token': sessionStorage.getItem('ample.token') || '' } })).json());

test('an existing project is not asked, says once that Nectar exists, and keeps AMPLE', async ({ page }) => {
  await openApp(page, { reset: false });
  await expect(page.locator('#fr')).toHaveCount(0);
  await expect(page.locator('#toast')).toContainText('Nectar');
  await expect(page.locator('#btxt')).toHaveText('idle');
  expect(await page.evaluate(async () => (await import('/app/workflow.js')).workflow())).toBe('ample');
  await expect.poll(async () => (await state(page)).pending).toBe(false);
  expect((await state(page)).origin).toBe('existing');
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await expect(page.locator('#toast')).not.toContainText('Nectar');
});
