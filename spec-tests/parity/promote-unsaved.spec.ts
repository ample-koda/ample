import { test, expect } from '@playwright/test';
import { api, dialog, freshServer, openApp, state } from '../../web/tests/support';

// Making garage the main branch while studio is open must not lose what is not saved on studio (issue #151).
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page); });

const studioHead = async () => {
  const lines = (await api('/api/history/graph')).lines as { name: string; head: string }[];
  return lines.find((l) => l.name === 'studio')!.head;
};

test('promoting while studio is open with unsaved edits asks first, and Cancel changes nothing', async ({ page }) => {
  await api('/api/history/go', { method: 'POST', body: { line: 'studio' } });
  await page.reload();
  await expect.poll(async () => (await api('/api/history/graph')).current).toBe('studio');
  // the reloaded page loads its song after it reports ready: the edit below needs that document
  await page.waitForSelector('body[data-ready="1"]');
  await expect.poll(() => page.evaluate(() => import('/app/store.js').then((s) => typeof s.S.doc?.text))).toBe('string');
  await page.evaluate(() => import('/app/store.js').then((s) => s.applyText(s.S.doc.text + '\n# unsaved studio edit\n')));
  const before = await studioHead();

  const promoting = page.evaluate(() => import('/app/history.js').then((m) => m.promote()));
  await dialog(page, 'Make main');
  // the second dialog is the unsaved-work question of the branch switch;
  // the first one says "not saved yet", so this text tells them apart
  await expect(page.locator('#dlg')).toContainText('changes that are not saved');
  await dialog(page, 'Cancel');
  await promoting;

  expect(await studioHead()).toBe(before);
  expect((await state(page)).text).toContain('# unsaved studio edit');
});

test('another branch than garage becomes the main branch, and the question names the checkpoints that only studio has', async ({ page }) => {
  const save = async (message: string) => {
    await page.evaluate((m) => import('/app/store.js').then((s) => s.applyText(`${s.S.doc.text}\n# ${m}\n`)), message);
    await page.evaluate(() => import('/app/savecontrol.js').then((s) => s.saveEverything()));
    await api('/api/history/checkpoint', { method: 'POST', body: { message } });
  };
  const go = async (line: string) => {
    await api('/api/history/go', { method: 'POST', body: { line } });
    await page.reload();
    await page.waitForSelector('body[data-ready="1"]');
    await expect.poll(() => page.evaluate(() => import('/app/store.js').then((s) => typeof s.S.doc?.text))).toBe('string');
  };
  await api('/api/history/fork', { method: 'POST', body: { name: 'idea', from: 'studio' } });
  await go('studio');
  await save('only on studio');
  await go('idea');
  await save('an idea');
  await page.evaluate(() => import('/app/store.js').then((s) => s.loadHistory()));

  const promoting = page.evaluate(() => import('/app/history.js').then((m) => m.promote()));   // the open branch
  await expect(page.locator('#dlg')).toContainText('Make idea the main branch');
  await expect(page.locator('#dlg')).toContainText('• only on studio');
  await dialog(page, 'Make main');
  await promoting;
  const text = async (ref: string) => JSON.stringify(await api(`/api/history/peek?ref=${ref}`));
  expect(await text('studio')).toContain('# an idea');
  expect(await text('studio')).not.toContain('# only on studio');
  expect(await text('garage')).not.toContain('# an idea');
});
