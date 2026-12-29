import { test, expect } from '@playwright/test';
import * as fs from 'node:fs';
import * as path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// The server gives a sound only with the token of the tab (security finding 254). The page must play a built take and a file of the project, and no address may hold the token.
const LONG_SECONDS = Number(process.env.SOUND_SECONDS || 20);
function wav(seconds: number): Buffer {
  const frames = 44100 * seconds, b = Buffer.alloc(44 + frames * 4);
  b.write('RIFF', 0); b.writeUInt32LE(36 + frames * 4, 4); b.write('WAVEfmt ', 8); b.writeUInt32LE(16, 16); b.writeUInt16LE(1, 20); b.writeUInt16LE(2, 22);
  b.writeUInt32LE(44100, 24); b.writeUInt32LE(176400, 28); b.writeUInt16LE(4, 32); b.writeUInt16LE(16, 34); b.write('data', 36); b.writeUInt32LE(frames * 4, 40);
  for (let i = 0; i < Math.min(frames, 441000); i++) { const v = Math.round(9000 * Math.sin(i / 12)); b.writeInt16LE(v, 44 + i * 4); b.writeInt16LE(v, 46 + i * 4); }
  return b;
}
freshServer({
  song: 'composition "sound" { ample 1  tempo 240  master-seed 3 }\nimport-audio src at 1 for 2 {\n  file samples/a.wav\n}\n',
  prepare: (_cli, folder) => {
    fs.mkdirSync(path.join(folder, 'samples'), { recursive: true });
    fs.writeFileSync(path.join(folder, 'samples', 'a.wav'), wav(2));
    fs.writeFileSync(path.join(folder, 'samples', 'long.wav'), wav(LONG_SECONDS));
  },
});

test('a built take, a file of the project and a looped take play, and nothing is refused', async ({ page }) => {
  const refused: string[] = [], addresses: string[] = [];
  page.on('response', (r) => { if (r.status() === 401) refused.push(r.url()); });
  page.on('request', (r) => addresses.push(r.url()));
  await openApp(page, { reset: false });
  const result = await page.evaluate(async () => {
    const store = await import('/app/store.js'), player = await import('/app/player.js'), loop = await import('/app/loopplayer.js');
    await store.build('src');
    const take = store.S.build.takes.src;
    const moves = async (now: () => number) => {
      const from = now();
      for (let i = 0; i < 60; i++) { await new Promise((r) => setTimeout(r, 50)); if (now() > from + 0.05) return true; }
      return false;
    };
    await player.play(take); const played = await moves(() => player.playerState().time ?? player.playerState().position ?? 0);
    const at = performance.now(); await player.playProjectFile('samples/long.wav'); const milliseconds = Math.round(performance.now() - at);
    player.stop();
    await loop.startLoopPlayer(take); const looped = await moves(() => loop.state().position);
    loop.stopLoopPlayer();
    return { played, looped, milliseconds, token: (await import('/app/api.js')).getToken(), state: Object.keys(player.playerState()) };
  });
  console.log(`a file of ${LONG_SECONDS} s starts after ${result.milliseconds} ms`);
  expect({ played: result.played, looped: result.looped }, JSON.stringify(result.state)).toEqual({ played: true, looped: true });
  expect(refused).toEqual([]);
  expect(result.token.length).toBeGreaterThan(10);
  expect(addresses.filter((address) => address.split('#')[0].includes(result.token))).toEqual([]);
});

test('on a touch screen the sound is there before the first tap', async ({ browser }) => {
  const context = await browser.newContext({ hasTouch: true, isMobile: true, viewport: { width: 390, height: 844 } }), page = await context.newPage();
  await openApp(page, { reset: false });
  await page.evaluate(async () => {
    const { soundOnApproach } = await import('/app/sound-source.js');
    const audio = document.createElement('audio');
    audio.id = 'one-tap'; audio.controls = true; audio.preload = 'none'; audio.style.cssText = 'position:fixed;left:10px;top:200px;width:300px;height:54px;z-index:99999';
    document.body.append(soundOnApproach(audio, '/api/project/audio?path=samples/a.wav'));
  });
  await expect(page.locator('#one-tap')).toHaveAttribute('src', /^blob:/);
  await page.touchscreen.tap(35, 227);   // the play button of the controls
  await expect.poll(() => page.locator('#one-tap').evaluate((audio: HTMLAudioElement) => audio.currentTime)).toBeGreaterThan(0.05);
  await context.close();
});

test('the Length column of the project files reads the head of a sound, not all of it', async ({ page }) => {
  await openApp(page, { reset: false });
  let bytes = 0;
  page.on('response', async (r) => { if (r.url().includes('/api/project/audio')) bytes += Number(r.headers()['content-length'] || 0); });
  const seconds = await page.evaluate(async () => (await import('/app/sound-source.js')).soundSeconds('/api/project/audio?path=samples/long.wav'));
  expect(seconds).toBe(LONG_SECONDS);
  expect(bytes).toBeLessThanOrEqual(65536);
});
