import { expect, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';

// External review 5, finding 20: the public Lite (serve --lite-only) serves only an allowlist of files, so a module that the Lite page imports and the list lacks
// breaks the whole module graph there while every other spec (full server) passes. This one loads the page the way the public Lite does and fails on a refused
// request, a failed request or a script error. The problems and the console are listed also when the page never gets ready.
freshServer({ liteOnly: true });

// @quarantine stays (tried 2026-12-30 for #3622): the test is green on a machine with the sound packs and an mp3 encoder, and red without either. Without
// the packs the demo gets no sound (#lite-output never has a src, no problem is listed); without ffmpeg the mp3 of the output answers 503 (as in ample#780).
// It can leave quarantine when it says which of the two is missing, as a PackFact does, or when the place that runs it always has both.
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
    // the button comes back after a build that failed too: the demo is built when the player has its sound
    await expect(page.locator('#lite-output')).toHaveAttribute('src', /^blob:/, { timeout: 30000 });
  } finally {
    console.log(`lite-only-graph problems (${problems.length}):\n${problems.join('\n')}`);
  }
  expect(problems).toEqual([]);
});
