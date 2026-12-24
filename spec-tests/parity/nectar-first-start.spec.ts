import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import { startServer } from '../../web/tests/server';
import { freshServer, openApp } from '../../web/tests/support';

// The first start with the Nectar card (issues 26 and 45): the keys, the layout and a song with a beat, and the choice stays after a reload.
freshServer({ firstRun: true });

test('Nectar and Start open a beat in the lanes, and the choice is kept', async ({ page }) => {
  await openApp(page, { reset: false });
  await page.locator('#fr-card-nectar').click();
  await page.locator('#fr-start').click();
  await expect(page.locator('#fr')).toHaveCount(0);
  const songText = () => page.evaluate(async () => {
    const { S } = await import('/app/store.js');
    const answer = await fetch(`/api/doc?path=${encodeURIComponent(S.path)}`, { headers: { 'X-Ample-Token': sessionStorage.getItem('ample.token') || '' } });
    return (await answer.json()).text;
  });
  await expect.poll(songText).toContain('kit ample-circuit');
  await expect(page.locator('#nectar-work')).toBeVisible();
  await expect(page.locator('#tabbar .tab.on')).toContainText(await page.evaluate(async () => (await import('/app/store.js')).S.path));   // the song that is open has the tab in front
  await expect(page.locator('#tabbar .tab')).toHaveCount(1);   // and no other song is open
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await expect(page.locator('#fr')).toHaveCount(0);
  await expect(page.locator('#nectar-work')).toBeVisible();
});

test('a second new project skips the question, though it is on a port of its own, and starts with the Beat', async ({ page }) => {
  await openApp(page, { reset: false });   // the first project had its first start above; the choice is made here, because every test has a browser of its own
  await page.evaluate(async () => (await import('/app/workflow.js')).chooseWorkflow('nectar'));
  const second = await startServer({ firstRun: true });
  try {
    const songs = () => fs.readdirSync(second.folder).filter((name) => name.endsWith('.amplet')).length;
    expect(new URL(second.launch).origin).not.toBe(new URL(page.url()).origin);
    const before = songs();
    await page.goto(second.launch);
    await page.waitForSelector('body[data-ready="1"]');
    await expect(page.locator('#nectar-work')).toBeVisible();
    await expect(page.locator('#fr')).toHaveCount(0);
    await expect.poll(songs).toBe(before + 1);   // the Beat is made beside the demo song
  } finally { await second.stop(); }
});
