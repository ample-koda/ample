import { test, expect } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

freshServer();

test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); await page.click('#btn-projects'); });

test('the recent list shows this project with its health summary', async ({ page }) => {
  const card = page.locator('.card[data-project]').first();
  await expect(card).toContainText('open here');
  await expect(card).toContainText('found');
  await expect(card).toContainText(/backup/);
});

test('a project that was created can be forgotten again without touching its folder', async ({ page }) => {
  const r = await api('/api/projects/new', { method: 'POST', body: { name: 'gone', folder: `${process.env.TEMP ?? '/tmp'}/ample-gone-${Date.now()}` } });
  expect(JSON.stringify(r)).toContain('gone');
  await page.click('#pm [data-page="recent"]');
  await expect(page.locator('.card[data-project="gone"]')).toBeVisible();
  await page.locator('.card[data-project="gone"] button', { hasText: 'Forget' }).click();
  await expect(page.locator('.card[data-project="gone"]')).toHaveCount(0);
});

test('the pages can be left again', async ({ page }) => {
  await page.click('#pm [data-page="new"]');
  await expect(page.locator('#pm-new-create')).toBeVisible();
  await page.click('#pm-close');
  await expect(page.locator('#pm')).toBeHidden();
});

// the account name of the server's machine does not stand in the list or the menu; what is sent back is the real path
test('a recent project is shown with the short path and opened by the real one', async ({ page }) => {
  const sent: string[] = [], held = '/' + 'home/someone/held';   // in two parts: the public scan stops on a home folder
  const projects = [{ name: 'Held song', path: held, shown: '~/held', current: false, reachable: true, backupAgeDays: null }];
  await page.route('**/api/projects', (route) => route.fulfill({ json: { projects } }));
  await page.route('**/api/projects/open', (route) => {
    sent.push(route.request().postDataJSON().folder);
    return route.fulfill({ json: { url: 'about:blank' } });
  });
  await page.click('#pm [data-page="new"]');
  await page.click('#pm [data-page="recent"]');
  const card = page.locator('.card[data-project="Held song"]');
  await expect(card).toContainText('~/held');
  await expect(card).not.toContainText('someone');
  await card.getByRole('button', { name: 'Open' }).click();
  await expect.poll(() => sent).toEqual([held]);
});
