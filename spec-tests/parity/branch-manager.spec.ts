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
  await expect(page.locator('#menu')).not.toContainText('Drop…');
  await page.locator('.bmbox[data-line="garage"]').click({ button: 'right' });
  await expect(page.locator('#menu')).toContainText('Drop…');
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

test('the chosen row of the list and the row under the mouse keep their dot in sight', async ({ page }) => {
  await withDroppedParent(page);
  await openApp(page, { reset: false });
  await bottomTab(page, 'hist');
  await page.click('#h-layout');
  // the drawing lets the mouse through; here it takes the mouse, so that the element found at a dot is the one that is painted on top
  await page.addStyleTag({ content: '.git-history-graph, .git-history-graph * { pointer-events: auto !important }' });
  const onTop = (index: number) => page.evaluate((i) => {
    const row = document.querySelectorAll('.git-history-row')[i], dot = document.querySelectorAll('.git-history-graph circle')[i];
    row.scrollIntoView({ block: 'nearest' });
    const box = dot.getBoundingClientRect();
    return document.elementFromPoint(box.x + box.width / 2, box.y + box.height / 2) === dot;
  }, index);
  const rows = page.locator('.git-history-row');
  await rows.first().click();
  await expect(rows.first()).toHaveClass(/selected/);
  expect(await onTop(0)).toBe(true);
  await rows.nth(1).hover();
  expect(await onTop(1)).toBe(true);
});

test('a merged branch says where it went, beside its own name', async ({ page }) => {
  await page.route('**/api/history/graph', async (route) => {
    const graph = await (await route.fetch()).json();
    const garage = graph.lines.find((line: { name: string }) => line.name === 'garage');
    const node = { message: 'an idea', kind: 'checkpoint', at: '2026-12-22T10:00:00+00:00', files: 1, reduxRef: null };
    graph.nodes.push({ ...node, nodeId: 'node:idea', parentId: graph.nodes[0].nodeId });
    graph.nodes.push({ ...node, nodeId: 'node:merge', parentId: garage.head, message: 'Merged a-long-bass-idea into garage', kind: 'merge', otherId: 'node:idea' });
    graph.lines.push({ name: 'a-long-bass-idea', head: 'node:idea', archived: false });
    garage.head = 'node:merge';
    await route.fulfill({ json: graph });
  });
  await openApp(page, { reset: false });
  await page.click('#vs-branches');
  await expect(page.locator('.bmbox .tag.merged')).toHaveText(['merged into garage']);
  const box = page.locator('.bmbox[data-line="a-long-bass-idea"]');
  const [name, tag, whole] = await Promise.all([box.locator('b').boundingBox(), box.locator('.tag.merged').boundingBox(), box.boundingBox()]);
  expect(name!.width).toBeGreaterThan(60);
  expect(name!.x + name!.width).toBeLessThanOrEqual(tag!.x + 0.5);
  expect(tag!.x + tag!.width).toBeLessThanOrEqual(whole!.x + whole!.width);
  if (process.env.AMPLE_BM_SHOT) await box.screenshot({ path: process.env.AMPLE_BM_SHOT });
});
