import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// Security finding 229: the review shows the files of a proposal that are no text, and what becomes of each. The task is a made up one: no Codex is started here.
freshServer();

const task = {
  id: 'mock1', status: 'ready', identity: 'Codex', modeLabel: 'Auto', prompt: 'x', summary: 'Two files', thought: '', queueAhead: 0, canMessage: true, approvals: [], checks: [],
  changes: [{ path: 'notes/new.txt', kind: 'add', diff: '+a text', added: 1, removed: 0 }], diagnostics: [], offered: [], moves: [], clips: [], logSeq: 0, log: [],
  staged: [{ path: 'samples/kick.wav', kind: 'sound', bytes: 88244 }, { path: 'tools/<b>run</b>.exe', kind: '', bytes: 2000 }],
  build: { status: 'skipped', message: '', version: 0, failures: [], only: false, audio: false, skipRequested: true, progress: { done: 0, running: [] } },
};

test('a file that comes along and one that is left out are both in the review', async ({ page }) => {
  await openApp(page);
  await page.route(/\/api\/ai\/tasks\/mock1(\?.*)?$/, (route) => route.fulfill({ json: task }));
  await page.evaluate(() => import('/app/ai.js').then((m) => m.openAiTask('mock1')));
  const rows = page.locator('#ai-task [data-staged]');
  await expect(rows).toHaveCount(2);
  await expect(rows.nth(0)).toBeVisible();
  await expect(rows.nth(0)).toContainText('samples/kick.wav · 88 kB');
  await expect(rows.nth(0)).toContainText('it comes along');
  await expect(rows.nth(1)).toContainText('tools/<b>run</b>.exe');
  await expect(rows.nth(1)).toContainText('left out');
});
