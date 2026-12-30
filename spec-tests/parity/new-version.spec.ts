import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// After an update a plain load of the page is enough: every file has the version in its address, and a tab that stayed open says that there is a new version.
freshServer();

test('every file of the page has its version in the address, and a module is there only once', async ({ page }) => {
  const plain: string[] = [];
  const folder = /^\/(app|lib|styles|codemirror|vendor)\//;
  page.on('request', (request) => { const { pathname } = new URL(request.url()); if (folder.test(pathname)) plain.push(pathname); });
  await openApp(page, { reset: false });
  expect(plain).toEqual([]);
  const seen = await page.evaluate(async () => {
    const version = document.querySelector<HTMLMetaElement>('meta[name="ample-version"]')!.content;
    const main = document.querySelector<HTMLScriptElement>('script[type="module"]')!.getAttribute('src');
    const own = await import(/* @vite-ignore */ `/v/${version}/app/store.js`), plainly = await import('/app/store.js' as string);
    return { version, main, same: own.S === plainly.S, song: Boolean(plainly.S.path) };
  });
  expect(seen).toEqual({ version: expect.stringMatching(/^[0-9a-f]{16}$/), main: `/v/${seen.version}/app/main.js?v=${seen.version}`, same: true, song: true });
});

test('a tab that stayed open during an update says so; Later keeps it quiet and Reload loads the page again', async ({ page }) => {
  let web = '';
  await page.route('**/api/about', async (route) => {
    const response = await route.fetch(), about = await response.json();
    await route.fulfill({ response, json: { ...about, web: web || about.web } });
  });
  await openApp(page, { reset: false });
  const ask = () => page.evaluate(async () => { await (await import('/app/new-version.js' as string)).askNewVersion(); });
  const bar = page.locator('#new-version');
  await ask();
  await expect(bar).toHaveCount(0);
  web = '0123456789abcdef';
  await ask();
  await expect(bar).toContainText('AMPLE was updated');
  const play = (await page.locator('#transport-bar').boundingBox())!, told = (await bar.boundingBox())!;
  expect(told.y).toBeGreaterThanOrEqual(play.y + play.height);   // it never lies over Play and Stop
  await bar.getByRole('button', { name: 'Later' }).click();
  await ask();
  await expect(bar).toHaveCount(0);
  web = 'fedcba9876543210';   // a newer one still is told
  await ask();
  const loaded = page.waitForEvent('load');
  await bar.getByRole('button', { name: 'Reload' }).click();
  await loaded;
});
