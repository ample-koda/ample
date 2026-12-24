import { test, expect, type Page } from '@playwright/test';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import { freshServer, openApp } from '../../web/tests/support';

// The two ways to work in one song: what a person who never chose keeps, what Nectar changes, and that no choice writes in the song (issues 4, 12, 28, 50, 51, 66, 73).
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: true }); });

const songText = (page: Page) => page.evaluate(async () => {
  const { S } = await import('/app/store.js');
  const answer = await fetch(`/api/doc?path=${encodeURIComponent(S.path)}`, { headers: { 'X-Ample-Token': sessionStorage.getItem('ample.token') || '' } });
  return (await answer.json()).text;
});
const choose = (page: Page, id: string) => page.evaluate(async (w) => (await import('/app/workflow.js')).chooseWorkflow(w), id);

test('a person who never chose has the board, the keys of today and no lanes', async ({ page }) => {
  await expect(page.locator('#nectar-work')).toBeHidden();
  await expect(page.locator('#vs-nectar')).toBeHidden();
  const keys = await page.evaluate(async () => { const m = await import('/app/keymap.js'); return ['build', 'record', 'metronome', 'export-wav'].map((id) => m.keysOf(id)); });
  expect(keys).toEqual([['Ctrl+B'], [], [], []]);
});

test('without a choice a take keeps its sound and the letters are no piano', async ({ page }) => {
  expect(await page.evaluate(async () => { const m = await import('/app/workflow.js'); return [m.behaviour('take.connect'), m.behaviour('keys.typing')]; })).toEqual(['auto', 'off']);
});

test('choosing Nectar and AMPLE again changes no character of the song', async ({ page }) => {
  const before = await songText(page);
  await choose(page, 'nectar');
  await expect(page.locator('#nectar-work')).toBeVisible();
  expect(await songText(page)).toBe(before);
  await choose(page, 'ample');
  await expect(page.locator('#nectar-work')).toBeHidden();
  expect(await songText(page)).toBe(before);
});

test('F9 hides only the mixer at the first press and brings it back, and the layout stays after a reload', async ({ page }) => {
  await choose(page, 'nectar');
  const mixer = page.locator('#nectar-mixer-part');
  await expect(mixer).toBeVisible();
  const rack = page.locator('#nectar-rack-part'), playlist = page.locator('#nectar-playlist-part');
  const width = (await rack.boundingBox())!.width;
  await page.keyboard.press('F9');   // the rack has the keys, the mixer goes all the same
  await expect(mixer).toBeHidden();
  await expect(playlist).toBeVisible();
  expect((await rack.boundingBox())!.width).toBe(width);
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await expect(page.locator('#nectar-work')).toBeVisible();
  await expect(mixer).toBeHidden();
  await page.keyboard.press('F9');
  await expect(mixer).toBeVisible();
});

test('at 1600 by 900 the rack, the playlist and the mixer are in one picture, with room for four rows', async ({ page }) => {
  await page.setViewportSize({ width: 1600, height: 900 });
  await choose(page, 'nectar');
  for (const part of ['rack', 'playlist', 'mixer', 'browser']) await expect(page.locator(`#nectar-${part}-part`)).toBeInViewport({ ratio: 0.99 });
  const height = async (part: string) => (await page.locator(`#nectar-${part}`).boundingBox())!.height;
  expect(await height('rack')).toBeGreaterThanOrEqual(4 * 34);
  expect(await height('playlist')).toBeGreaterThanOrEqual(4 * 34);
  expect(await height('mixer')).toBeGreaterThan(100);
});

test('F8 goes to the sounds from the code too', async ({ page }) => {
  await page.locator('#vs-source').click();
  await page.keyboard.press('F8');
  await expect(page.locator('#lib-q')).toBeFocused();
});

test('F8 finds the search from every tab of the left panel and from a closed panel, and never closes it', async ({ page }) => {
  for (const tab of ['files', 'struct', 'tpl', 'lib']) {
    await page.locator(`#ltabs button[data-l="${tab}"]`).click();
    await page.keyboard.press('F8');
    await expect(page.locator('#lib-q'), `from ${tab}`).toBeFocused();
  }
  await page.locator('#ltabs button[data-l="clib"]').click();
  await expect(page.locator('#clib-q')).toBeVisible();   // the tab makes its list when it is opened first
  await page.keyboard.press('F8');
  await expect(page.locator('#clib-q')).toBeFocused();   // the Components tab has a search of its own
  await page.locator('#ltabs button[data-l="lib"]').click();
  await page.locator('#tg-left').click();
  await expect(page.locator('#lib-q')).toBeHidden();
  for (let i = 0; i < 2; i++) {
    await page.keyboard.press('F8');
    await expect(page.locator('#lib-q')).toBeFocused();
  }
});

test('the set of keys is chosen in the sheet, works at once and stays after a reload; an own key stays on top', async ({ page }) => {
  await page.keyboard.press('F1');
  const build = page.locator('#keysheet .keyrow[data-command="build"] kbd').first();
  await expect(build).toHaveText('Ctrl+B');
  await page.locator('#keyset').selectOption('nectar');
  await expect(build).toHaveText('Ctrl+Shift+B');
  const click = page.locator('#keysheet .keyrow[data-command="metronome"]');
  await expect(click.locator('kbd').first()).toHaveText('Ctrl+M');
  await click.locator('.keychange').click();
  await page.keyboard.press('F4');
  await expect(click.locator('kbd').first()).toHaveText('F4');
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await page.keyboard.press('F1');
  await expect(page.locator('#keyset')).toHaveValue('nectar');
  await expect(click.locator('kbd').first()).toHaveText('F4');
  await page.locator('#keyset').selectOption('ample');
  await expect(build).toHaveText('Ctrl+B');
  await expect(click.locator('kbd').first()).toHaveText('F4');
});

test('the sheet of keys shows the Nectar set, and an own key goes before it', async ({ page }) => {
  await choose(page, 'nectar');
  await page.keyboard.press('F1');
  await expect(page.locator('#keysheet .keyrow[data-command="build"] kbd').first()).toHaveText('Ctrl+Shift+B');
  await page.keyboard.press('Escape');
  const own = await page.evaluate(async () => {
    const m = await import('/app/keymap.js');
    m.setKeys('metronome', ['F4']);
    const keys = m.keysOf('metronome');
    m.setKeys('metronome', null);
    return keys;
  });
  expect(own).toEqual(['F4']);
});

test('the palette finds the export by another word and says so when nothing matches', async ({ page }) => {
  await page.keyboard.press('Control+Shift+P');
  await page.locator('#cmdk-q').fill('render');
  await expect(page.locator('#cmdk .cmdk-item', { hasText: 'Export the song as WAV' })).toBeVisible();   // beside Build, which is a render too
  for (const word of ['save', 'record', 'channel rack']) {
    await page.locator('#cmdk-q').fill(word);
    await expect(page.locator('#cmdk .cmdk-item[data-kind="command"]').first(), word).toBeVisible();
  }
  await page.locator('#cmdk-q').fill('xyzq');
  await expect(page.locator('#cmdk')).toContainText('No command or block is called');
  await page.locator('#cmdk-all').click();
  await expect(page.locator('#cmdk .cmdk-item').first()).toBeVisible();
  await page.locator('#cmdk-q').fill('xyzq');
  await page.locator('#cmdk-blocks').click();
  await expect(page.locator('#cmdk')).toHaveCount(0);
  await expect(page.locator('#lib-q')).toHaveValue('xyzq');
});

test('Ctrl+S saves and Ctrl+Alt+Z does nothing to the song (issue 74 stays right)', async ({ page }) => {
  const before = await songText(page);
  await page.keyboard.press('Control+Alt+z');
  expect(await songText(page)).toBe(before);
  const saved = page.waitForResponse((r) => r.url().includes('/api/doc/save'));
  await page.keyboard.press('Control+s');
  expect((await saved).ok()).toBe(true);
});

/** What a WAV says of itself: the channels, the rate and how long its sound is. */
function wavFacts(bytes: Buffer) {
  expect(bytes.toString('latin1', 0, 4) + bytes.toString('latin1', 8, 12)).toBe('RIFFWAVE');
  let at = 12, channels = 0, rate = 0, perSecond = 0;
  while (at + 8 <= bytes.length) {
    const kind = bytes.toString('latin1', at, at + 4), size = bytes.readUInt32LE(at + 4);
    if (kind === 'fmt ') { channels = bytes.readUInt16LE(at + 10); rate = bytes.readUInt32LE(at + 12); perSecond = bytes.readUInt32LE(at + 16); }
    if (kind === 'data') return { channels, rate, seconds: size / perSecond, sounds: bytes.subarray(at + 8, at + 8 + size).some((b) => b !== 0) };
    at += 8 + size + (size % 2);
  }
  throw new Error('no data in the WAV');
}

/** File, Export the song: the file that the browser gets. */
const exported = async (page: Page, format: string) => {
  await page.locator('.recent-files-toggle').first().click();
  await page.locator('#file-export').click();
  const wait = page.waitForEvent('download', { timeout: 120000 });
  await page.locator(`#file-export-${format}`).click();
  await expect(page.locator('#song-export')).toBeVisible();
  const download = await wait;
  await expect(page.locator('#song-export-step')).toContainText('is ready');
  await page.locator('#song-export-cancel').click();
  await expect(page.locator('#song-export')).toHaveCount(0);
  return { name: download.suggestedFilename(), bytes: fs.readFileSync((await download.path())!) };
};

test('File, Export the song, WAV builds the song and gives the file of that build (issue 51)', async ({ page }) => {
  const before = await songText(page);
  const wav = await exported(page, 'wav');   // nothing was built before: the window builds first
  expect(wav.name).toBe('song.wav');
  const facts = wavFacts(wav.bytes);
  expect(facts.channels).toBeGreaterThan(0);
  expect(facts.rate).toBeGreaterThanOrEqual(44100);
  expect(facts.seconds).toBeGreaterThan(1);
  expect(facts.sounds, 'the file is not silent').toBe(true);
  // the same bytes as the master take of that build
  const master = await page.evaluate(async () => {
    const [{ S, flat }, { masterTakeOf }] = await Promise.all([import('/app/store.js'), import('/lib/transport-model.mjs')]);
    const take = masterTakeOf(S.build.takes, flat().nodes.map((n: { id: string }) => n.id), flat().nodes);
    const answer = await fetch(`/api/takes/${encodeURIComponent(take)}/download?format=wav`, { headers: { 'X-Ample-Token': sessionStorage.getItem('ample.token') || '' } });
    return [...new Uint8Array(await crypto.subtle.digest('SHA-256', await answer.arrayBuffer()))].map((b) => b.toString(16).padStart(2, '0')).join('');
  });
  expect(createHash('sha256').update(wav.bytes).digest('hex')).toBe(master);
  expect(await songText(page)).toBe(before);
});

test('File, Export the song, MP3 gives an MP3 (issue 51)', async ({ page }) => {
  const encoder = spawnSync(process.env.AMPLE_FFMPEG || 'ffmpeg', ['-version']);
  test.skip(encoder.error !== undefined || encoder.status !== 0, 'no ffmpeg on this machine');
  const before = await songText(page);
  const mp3 = await exported(page, 'mp3');
  expect(mp3.name).toBe('song.mp3');
  expect(mp3.bytes.length).toBeGreaterThan(1000);
  expect(mp3.bytes.toString('latin1', 0, 3) === 'ID3' || (mp3.bytes[0] === 0xff && (mp3.bytes[1] & 0xe0) === 0xe0)).toBe(true);
  expect(await songText(page)).toBe(before);
});

test('Cancel stops the build of an export and gives no file', async ({ page }) => {
  let release = () => {};
  const held = new Promise<void>((resolve) => { release = resolve; });
  await page.route('**/api/build*', async (route) => { await held; await route.continue(); });
  await page.evaluate(async () => { (await import('/app/keymap.js')).runCommand('export-wav'); });
  await expect(page.locator('#song-export-step')).toContainText('Building the song');
  await page.locator('#song-export-cancel').click();
  release();
  await expect(page.locator('#song-export-step')).toContainText('Nothing was exported');
});
