import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// A merge that an earlier run of the program stopped in the middle of is said at the open, until the person says it was seen. The server side (AMPLE Redux with a start
// record and no end) is HistoryCutOffRouteTests; here the history answers as that server does.
freshServer();

test('a merge that was cut off is said at the open and not again after "I have seen this"', async ({ page }) => {
  let open = true;
  const seen: unknown[] = [];
  await page.route('**/api/history/graph', async (route) => {
    const answer = await route.fetch();
    const graph = await answer.json();
    graph.cutOff = open ? [{ seq: 41, kind: 'merge', from: 'idea', to: 'garage', at: '2026-10-02T09:00:00+00:00' }] : [];
    await route.fulfill({ response: answer, json: graph });
  });
  await page.route('**/api/health/recover', async (route) => {
    seen.push(route.request().postDataJSON());
    open = false;
    await route.fulfill({ json: { resolved: 41 } });
  });

  await openApp(page);
  await expect(page.locator('#dlg')).toHaveJSProperty('open', true);
  await expect(page.locator('#dlg')).toContainText('A merge was cut off');
  await expect(page.locator('#dlg')).toContainText(/The merge of idea into garage on .*2026.* was cut off\. No checkpoint was made\. The folder may hold a part of it\./);
  await expect(page.locator('#dlg-btns button')).toHaveText(['Later', 'Show History', 'I have seen this']);
  await page.locator('#dlg-btns button', { hasText: 'I have seen this' }).click();
  await expect.poll(() => seen).toEqual([{ seq: 41, action: 'accept' }]);
  await expect(page.locator('#dlg')).toHaveJSProperty('open', false);

  await page.evaluate(() => import('/app/store.js').then((s) => s.loadHistory()));
  await expect(page.locator('#dlg')).toHaveJSProperty('open', false);
});

// A page keeps one project for its life (another project opens in a server and a tab of its own), so what was said is kept per page. Several changes that were cut off
// are said one after the other, and histories that are asked for at the same time say each of them once.
test('two changes that were cut off are each said once, also when the history is asked three times at once', async ({ page }) => {
  const open = new Set([41, 57]);
  const seen: number[] = [];
  await page.route('**/api/history/graph', async (route) => {
    const answer = await route.fetch();
    const graph = await answer.json();
    graph.cutOff = [41, 57].filter((seq) => open.has(seq)).map((seq) => (
      { seq, kind: seq === 41 ? 'merge' : 'promote', from: seq === 41 ? 'idea' : 'garage', to: seq === 41 ? 'garage' : 'studio', at: '2026-10-02T09:00:00+00:00' }));
    await route.fulfill({ response: answer, json: graph });
  });
  await page.route('**/api/health/recover', async (route) => {
    const seq = route.request().postDataJSON().seq as number;
    seen.push(seq);
    open.delete(seq);
    await route.fulfill({ json: { resolved: seq } });
  });

  await openApp(page);
  await page.evaluate(() => import('/app/store.js').then((s) => Promise.all([s.loadHistory(), s.loadHistory(), s.loadHistory()])));
  await expect(page.locator('#dlg')).toContainText('The merge of idea into garage');
  await page.locator('#dlg-btns button', { hasText: 'Later' }).click();
  await expect(page.locator('#dlg')).toContainText('The promote of garage into studio');
  await page.locator('#dlg-btns button', { hasText: 'I have seen this' }).click();
  await expect.poll(() => seen).toEqual([57]);   // the answer went to the record it was shown for; "Later" sent nothing
  await expect(page.locator('#dlg')).toHaveJSProperty('open', false);
  await page.evaluate(() => import('/app/store.js').then((s) => s.loadHistory()));
  await expect(page.locator('#dlg')).toHaveJSProperty('open', false);   // 41 was put off: it is said again at the next open of the page, not in this one
});
