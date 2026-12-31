import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { api, freshServer, openApp, ownServer } from '../../web/tests/support';

// A save in a project where the history cannot make its lock file: the song is saved, and the save line says that there is no checkpoint for as long as that holds.
freshServer({ song: 'composition "beats" { ample 1  tempo 100  master-seed 3 }\ndrums drums at 1 for 4 {\n  pattern beat-A\n}\n' });

const change = (page: import('@playwright/test').Page, note: string) =>
  page.evaluate((line) => import('/app/store.js').then((s) => s.applyText(`${s.S.doc.text}\n# ${line}\n`)), note);
const save = (page: import('@playwright/test').Page) => page.evaluate(() => import('/app/store.js').then((s) => s.save()));

test('a save without a checkpoint is saved, and the save line says so until checkpoints can be made again', async ({ page }) => {
  await openApp(page, { reset: false });
  await api('/api/project/auto-checkpoint', { method: 'POST', body: { enabled: true, minutes: 5 } });
  const lock = path.join(ownServer()!.folder, '.ample', 'locks', 'history.lock');
  fs.rmSync(lock, { force: true });
  fs.mkdirSync(lock, { recursive: true });   // a folder stands where the lock file must come

  // a save that the page does not show comes first (the server's own client here): it cannot take the line away
  await api('/api/doc/save', { method: 'POST', body: { path: 'song.amplet' } });

  await change(page, 'first');
  await expect(page.locator('#sb-saved')).toHaveText('Unsaved changes');
  await save(page);
  await expect(page.locator('#sb-saved')).toHaveText('Saved, no checkpoint');
  await expect(page.locator('#sb-saved')).toHaveAttribute('title', /^No checkpoint: AMPLE cannot make its lock file in .*Check the rights of that folder\./);
  await expect(page.locator('#sb-message')).toHaveAttribute('data-text', /^No checkpoint: AMPLE cannot make its lock file in /);
  expect((await api('/api/doc?path=song.amplet')).dirty).toBe(false);

  await change(page, 'second');
  await save(page);
  await expect(page.locator('#sb-saved')).toHaveText('Saved, no checkpoint');   // still said: it still holds

  fs.rmdirSync(lock);
  await change(page, 'third');
  await save(page);
  await expect(page.locator('#sb-saved')).toHaveText('Saved');
  await expect(page.locator('#sb-saved')).toHaveAttribute('title', '');
});
