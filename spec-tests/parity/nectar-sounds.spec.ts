import * as fs from 'node:fs';
import * as path from 'node:path';
import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp, state } from '../../web/tests/support';

// Nectar issues 32, 53 and 63: a sound is heard before it is used, and one that is dropped on the Playlist is a clip on that bar with its cable, in one step.
function wav(seconds: number, rate = 44100): Buffer {
  const n = Math.round(seconds * rate), b = Buffer.alloc(44 + n * 2);
  b.write('RIFF', 0); b.writeInt32LE(36 + n * 2, 4); b.write('WAVEfmt ', 8); b.writeInt32LE(16, 16); b.writeInt16LE(1, 20); b.writeInt16LE(1, 22);
  b.writeInt32LE(rate, 24); b.writeInt32LE(rate * 2, 28); b.writeInt16LE(2, 32); b.writeInt16LE(16, 34); b.write('data', 36); b.writeInt32LE(n * 2, 40);
  for (let i = 0; i < n; i++) b.writeInt16LE(Math.round(9000 * Math.sin(i / 14)), 44 + i * 2);
  return b;
}
const song = 'composition "band" { ample 4  tempo 120  master-seed 3 }\n\ndrums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n'
  + 'mixer console {\n  inputs 4\n  from beat.audio -> audio1\n}\n\nmaster out {\n  from console.audio -> audio\n}\n';
freshServer({ song, prepare: (_cli, folder) => {
  const samples = path.join(folder, 'samples');
  fs.mkdirSync(samples, { recursive: true });
  fs.writeFileSync(path.join(samples, 'ping.wav'), wav(3));
  fs.writeFileSync(path.join(samples, 'pong.wav'), wav(1));
} });
const songText = async () => (await api('/api/doc?path=song.amplet')).text as string;
const nectar = (page: Page) => page.evaluate(async () => (await import('/app/workflow.js')).chooseWorkflow('nectar'));

test.beforeEach(async ({ page }) => {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song } });
  await openApp(page, { reset: false });
  await expect.poll(async () => (await state(page)).text).toBe(song);
  await nectar(page);
  await page.evaluate(async () => {
    const { mountSounds } = await import('/app/sound-browser.js');
    const host = document.createElement('div');
    host.id = 'test-sounds';
    host.style.cssText = 'position:fixed;top:60px;right:10px;width:280px;height:360px;z-index:900;background:#222';
    document.body.append(host);
    mountSounds(host);
  });
});
const playing = (page: Page) => page.evaluate(async () => (await import('/app/sound-player.js')).state());

test('a click plays a sound, a click on another one plays that one, and with the box off a click only chooses', async ({ page }) => {
  const box = page.locator('#test-sounds');
  await box.locator('[data-path="samples"]').click();
  await box.locator('[data-path="samples/ping.wav"]').click();
  await expect.poll(async () => (await playing(page)).playing).toBe(true);
  await box.locator('[data-path="samples/pong.wav"]').click();
  await expect.poll(async () => (await playing(page)).path).toBe('samples/pong.wav');
  await expect(page.locator('dialog[open]')).toHaveCount(0);   // no window for it
  await box.getByLabel('Play on click').uncheck();
  await page.evaluate(async () => (await import('/app/sound-player.js')).stop());
  await box.locator('[data-path="samples/ping.wav"]').click();
  await expect(box.locator('[data-path="samples/ping.wav"]')).toHaveAttribute('aria-selected', 'true');
  expect((await playing(page)).playing).toBe(false);
});

test('a sound that is put in the song has its bars and its cable, in one step of Undo', async ({ page }) => {
  await page.evaluate(async () => (await import('/app/new-sound.js')).placeSoundFile('samples/ping.wav', { name: 'ping', at: 3 }));
  await expect.poll(songText).toContain('import-audio ping at 3 for 2 {');   // three seconds at 120: two bars
  expect(await songText()).toContain('from ping.audio -> audio2');
  await expect(page.locator('#toast')).toContainText('console');
  await page.evaluate(async () => (await import('/app/store.js')).undo());
  await expect.poll(songText).toBe(song);
});

test('a dropped sound file keeps its cable for somebody who never chose', async ({ page }) => {
  await page.evaluate(async () => (await import('/app/workflow.js')).chooseWorkflow('ample'));
  await page.evaluate(async () => (await import('/app/canvas.js')).useFileInSong('samples/pong.wav', { x: 500, y: 40 }));
  await expect.poll(songText).toMatch(/from \S+\.audio -> audio2/);
});

test('Recordings is there as soon as the folder is, and a folder that is not made yet is not asked for', async ({ page }) => {
  const asked: number[] = [];
  page.on('response', (r) => { if (r.url().includes('path=recordings')) asked.push(r.status()); });
  const mounted = page.evaluateHandle(async () => {
    const { mountSounds } = await import('/app/sound-browser.js');
    const host = document.createElement('div');
    host.id = 'more-sounds';
    document.body.append(host);
    return mountSounds(host);
  });
  await expect(page.locator('#more-sounds')).toContainText('samples');
  await expect(page.locator('#more-sounds')).not.toContainText('Recordings');
  expect(asked).toEqual([]);
  await api('/api/project/folder', { method: 'POST', body: { path: 'recordings' } });
  await (await mounted).evaluate((sounds: { update(): void }) => sounds.update());
  await expect(page.locator('#more-sounds')).toContainText('Recordings');
  expect(asked.every((status) => status === 200)).toBe(true);
});
