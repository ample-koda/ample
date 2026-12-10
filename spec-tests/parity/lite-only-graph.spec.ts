import { expect, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';

// External review 5, finding 20: the public Lite (serve --lite-only) serves only an allowlist of files, so a module that the Lite page imports and the list lacks
// breaks the whole module graph there while every other spec (full server) passes. This one loads the page the way the public Lite does and fails on a refused
// request, a failed request or a script error. The problems and the console are listed also when the page never gets ready.
freshServer({ liteOnly: true });

test('the Lite page loads its whole module graph from the Lite-only allowlist and builds a demo @quarantine', async ({ page }) => {
  test.setTimeout(120000); // includes a whole demo build; 43-52 s here, default limit is 45 s
  const problems: string[] = [];
  page.on('pageerror', (error) => problems.push(`pageerror: ${error.message}`));
  page.on('console', (message) => { if (message.type() === 'error' || message.type() === 'warning') problems.push(`console ${message.type()}: ${message.text()}`); });
  page.on('requestfailed', (request) => problems.push(`failed: ${request.url()} ${request.failure()?.errorText ?? ''}`));
  page.on('response', (response) => { if (response.status() >= 400 && !response.url().endsWith('/favicon.ico')) problems.push(`${response.status()}: ${response.url()}`); });
  try {
    await page.goto(new URL('/remix/', launchUrl()).toString());
    await page.waitForSelector('html[data-lite-ready="true"]', { timeout: 45000 });
    await page.click('#lite-build');
    await expect(page.locator('#lite-build')).toBeEnabled({ timeout: 60000 });
  } finally {
    console.log(`lite-only-graph problems (${problems.length}):\n${problems.join('\n')}`);
  }
  expect(problems).toEqual([]);
});
