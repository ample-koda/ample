import { test, expect, type Page } from '@playwright/test';
import { bottomTab, freshServer, openApp } from '../../web/tests/support';

freshServer();

test('the branch manager shows the tree with search and fold controls', async ({ page }) => {
  await openApp(page, { reset: false });
  await page.click('#vs-branches');
  await expect(page.locator('#bm')).toBeVisible();
  await expect(page.locator('#bm-search')).toBeVisible();
  await expect(page.locator('#bmscroll')).toBeVisible();
  await page.click('#bm-foldall');
  await page.click('#bm-unfoldall');
  await page.click('#vs-blocks');
  await expect(page.locator('#bm')).toBeHidden();
});

test('right-clicking a branch opens actions for its tip', async ({ page }) => {
  await openApp(page, { reset: false });
  await page.click('#vs-branches');
  await page.locator('.bmbox[data-line="studio"]').click({ button: 'right' });
  await expect(page.locator('#menu')).toBeVisible();
  await expect(page.locator('#menu')).toContainText('Go to tip');
  await expect(page.locator('#menu')).toContainText('Look only');
  await expect(page.locator('#menu')).toContainText('New branch from tip');
  await expect(page.locator('#menu')).toContainText('Tag tip');
  await expect(page.locator('#menu')).not.toContainText('Drop...');
  await page.locator('.bmbox[data-line="garage"]').click({ button: 'right' });
  await expect(page.locator('#menu')).toContainText('Drop...');
});

// the graph of this project with a dropped branch, a branch that was forked from it, and a revision that no branch reaches any more
async function withDroppedParent(page: Page) {
  await page.route('**/api/history/graph', async (route) => {
    const graph = await (await route.fetch()).json();
    const start = graph.nodes[0].nodeId;
    const node = (nodeId: string, parentId: string, message: string) => ({ nodeId, parentId, message, kind: 'checkpoint', at: '2026-12-22T10:00:00+00:00', files: 1, reduxRef: null });
    graph.nodes.push(node('node:try', start, 'a try'), node('node:kept', 'node:try', 'from the try'), node('node:left', start, 'left behind'));
    graph.lines.push({ name: 'demo', head: 'node:try', archived: true }, { name: 'kept', head: 'node:kept', archived: false });
    await route.fulfill({ json: graph });
  });
}

test('a branch of a dropped branch stays in the tree, under the nearest branch that is shown', async ({ page }) => {
  await withDroppedParent(page);
  await openApp(page, { reset: false });
  await page.click('#vs-branches');
  await expect(page.locator('.bmbox[data-line="kept"]')).toBeVisible();
  await expect(page.locator('.bmbox[data-line="demo"]')).toHaveCount(0);
  await page.check('#bm-archived');
  await expect(page.locator('.bmbox[data-line="demo"]')).toBeVisible();
});

test('a revision that no branch reaches has a place in the graph and in the list', async ({ page }) => {
  await withDroppedParent(page);
  await openApp(page, { reset: false });
  await bottomTab(page, 'hist');
  await page.locator('#hist [data-node="node:left"] circle').first().click();
  await expect(page.locator('#hdetail')).toContainText('left behind');
  await expect(page.locator('#hdetail')).toContainText('1 source file');
  await page.click('#h-layout');
  await expect(page.locator('#history-git-view [data-node="node:left"]')).toContainText('no branch');
});
