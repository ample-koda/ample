import { test, expect, type Locator, type Page } from '@playwright/test';
import fs from 'node:fs';
import { api, freshServer, openApp } from '../../web/tests/support';

// Section 12 of the assignment, "Eerste gebruik": somebody who opens AMPLE for the first time, chooses Nectar and walks from the start to an exported WAV. Every step is a real click or a real
// key on what is on the screen; nothing is called behind it. The source is never opened and no cable is laid by hand. The Studio has the same walk in NectarFirstUseUiTests.cs.
freshServer({ firstRun: true });

/** The most clicks and keys the whole walk may cost: what it costs now, counted by hand (27), and a little room. */
const BUDGET = 30;

const songPath = (page: Page) => page.evaluate(async () => (await import('/app/store.js')).S.path);
/** How loud a WAV gets: the highest byte of a sample says enough to tell sound from silence. */
function sounds(bytes: Buffer) {
  expect(bytes.toString('latin1', 0, 4) + bytes.toString('latin1', 8, 12)).toBe('RIFFWAVE');
  for (let at = 12; at + 8 <= bytes.length;) {
    const size = bytes.readUInt32LE(at + 4);
    if (bytes.toString('latin1', at, at + 4) === 'data') return bytes.subarray(at + 8, at + 8 + size).some((b) => b !== 0);
    at += 8 + size + (size % 2);
  }
  throw new Error('no data in the WAV');
}

test('the ten steps of the first use, from the start to an exported song, without the source and without a cable', async ({ page }, info) => {
  test.setTimeout(420_000);
  let acts = 0;
  const spent: string[] = [];
  const click = async (what: Locator, options: Parameters<Locator['click']>[0] = {}) => { await what.click(options); acts++; };
  const key = async (name: string) => { await page.keyboard.press(name); acts++; };
  const views = new Set<string>();
  /** One step of the walk: what it cost is kept, and which view stood in front after it. */
  const step = (name: string, body: () => Promise<void>) => test.step(name, async () => {
    const before = acts;
    await body();
    views.add(await page.evaluate(async () => (await import('/app/views.js')).V.mode));
    spent.push(`${name}: ${acts - before}`);
  });
  let path = '';
  const songText = async () => (await api(`/api/doc?path=${encodeURIComponent(path)}`)).text as string;
  const rack = page.locator('#nectar-rack'), playlist = page.locator('#nectar-playlist'), mixer = page.locator('#nectar-mixer');
  const cell = (voice: string, at: number) => rack.locator(`[data-row="beat/${voice}"] .seqc`).nth(at);
  const strip = mixer.locator('.mixchan[data-source="bass"]');

  await page.setViewportSize({ width: 1600, height: 900 });
  await openApp(page, { reset: false });
  await step('1 start a project', async () => {
    await click(page.locator('#fr-card-nectar'));
    await click(page.locator('#fr-start'));
    await expect(page.locator('#fr')).toHaveCount(0);
    for (const part of [rack, playlist, mixer]) await expect(part).toBeVisible();
    // the Beat is made beside the song every project begins with, and opens
    await expect.poll(async () => { path = await songPath(page); return songText(); }, { timeout: 30_000 }).toContain('# Beat: four drum channels');
    expect(await songText()).toContain('kick:................');
    await expect(cell('kick', 0)).toBeVisible();
  });
  await step('2 choose a drum channel', async () => {
    await click(cell('kick', 0));   // a channel is chosen where it is played: the first step of its row
    await expect.poll(songText).toContain('kick:x...............');
    await expect(page.locator('#tb-pattern')).not.toHaveAttribute('aria-disabled', 'true');   // the pattern of that channel can be played now
  });
  await step('3 program a pattern', async () => {
    for (const at of [4, 8, 12]) await click(cell('kick', at));
    for (const at of [4, 12]) await click(cell('snare', at));
    await expect.poll(songText).toMatch(/kick:x\.{3}x\.{3}x\.{3}x\.{3} .*snare:\.{4}x\.{7}x\.{3}/);
  });
  const playing = () => page.evaluate(async () => {
    const [loop, player] = await Promise.all([import('/app/loopplayer.js'), import('/app/player.js')]);
    return { loop: Boolean(loop.state().playing), song: Boolean(player.playerState().playing) };
  });
  await step('4 play the pattern', async () => {
    await click(page.locator('#tb-pattern'));
    await click(page.locator('#btn-preview'));
    await expect.poll(async () => (await playing()).loop, { timeout: 90_000 }).toBe(true);
    await click(page.locator('#btn-stop'));
    await expect.poll(async () => (await playing()).loop).toBe(false);
  });
  const line = playlist.locator('.pl-line', { has: page.locator('.pl-name', { hasText: /^beat$/ }) });
  await step('5 place the pattern on the playlist', async () => {
    const one = (await line.locator('.pl-clip').first().boundingBox())!;
    // one click on bar 5, right behind the first clip of four bars
    await click(line.locator('.pl-track'), { position: { x: one.width + 6, y: 6 } });
    await expect.poll(songText).toMatch(/^drums beat at 1 for 4, 5 for 4 \{/m);
    await expect(line.locator('.pl-clip')).toHaveCount(2);
    await expect(line.locator('.pl-clip.silent')).toHaveCount(0);
  });
  await step('6 duplicate a clip', async () => {
    await click(line.locator('.pl-clip').nth(1), { position: { x: 10, y: 8 } });
    await key('Control+b');
    await expect.poll(songText).toMatch(/^drums beat at 1 for 4, 5 for 4, 9 for 4 \{/m);
  });
  await step('7 hear an instrument in the mixer', async () => {
    await click(page.locator('#tb-song'));
    await expect(strip).toBeVisible();   // the bass has its strip without a cable by hand
    await click(page.locator('#btn-preview'));
    await expect.poll(async () => (await playing()).song, { timeout: 180_000 }).toBe(true);
    // the meter of the strip of the bass moves: that sound goes through that strip
    await expect.poll(() => strip.locator('.mixchm b').first().evaluate((b: HTMLElement) => Number.parseFloat(b.style.height) || 0), { timeout: 15_000, intervals: [50] }).toBeGreaterThan(5);
    await click(page.locator('#btn-stop'));
    await expect.poll(async () => (await playing()).song).toBe(false);
  });
  await step('8 add an effect', async () => {
    await click(strip.locator('.mixfxadd'));
    await click(page.locator('#menu').getByText('Delay', { exact: true }));
    await expect(strip.locator('.mixfxchip')).toHaveCount(1);
    expect(await songText()).toMatch(/^delay \S+/m);
  });
  await step('9 make a curve and draw in it', async () => {
    await click(strip.locator('input.mixfader'), { button: 'right' });
    await click(page.locator('#menu').getByText('Create automation clip'));
    await expect.poll(songText).toMatch(/gain2 "?auto\(/);
    const flat = /gain2 .*/.exec(await songText())![0];
    // the curve of a mixer has no row on the Playlist, so its editor opens by itself
    const graph = page.locator('#dlg .auto-editor svg').first();
    await expect(graph).toBeVisible();
    const box = (await graph.boundingBox())!;
    await click(graph, { position: { x: box.width * 0.6, y: box.height * 0.7 } });   // a second point, lower: the bass goes down
    await click(page.locator('#dlg-btns').getByRole('button', { name: 'Apply' }));
    await expect.poll(async () => /gain2 .*/.exec(await songText())?.[0]).not.toBe(flat);
    expect(await songText()).toMatch(/gain2 "?auto\(.*,.*\)/);
  });
  await step('10 export the music', async () => {
    await click(page.locator('.recent-files-toggle').first());
    await click(page.locator('#file-export'));
    const wait = page.waitForEvent('download', { timeout: 180_000 });
    await click(page.locator('#file-export-wav'));
    const file = await wait;
    expect(file.suggestedFilename()).toMatch(/\.wav$/);
    expect(sounds(fs.readFileSync((await file.path())!)), 'the file is not silent').toBe(true);
    await click(page.locator('#song-export-cancel'));
    await expect(page.locator('#song-export')).toHaveCount(0);
  });

  await info.attach('clicks', { body: `${spent.join('\n')}\nall: ${acts}\n`, contentType: 'text/plain' });
  console.log(`first use, web: ${acts} clicks and keys (${spent.join('; ')})`);
  expect([...views], 'the lanes stay in front: no source, no board').toEqual(['nectar']);
  expect(acts, spent.join('; ')).toBeLessThanOrEqual(BUDGET);
  // every sound of the song reaches the master, and the check has nothing to say about it
  const doc = await api(`/api/doc?path=${encodeURIComponent(path)}`);
  expect(doc.diagnostics.filter((d: { severity: string; code: string }) => /error/i.test(String(d.severity)) || ['L007', 'L015'].includes(d.code))).toEqual([]);
  // and it is there after a reload
  const text = await songText();
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await expect(page.locator('#nectar-work')).toBeVisible();
  expect(await songPath(page)).toBe(path);
  expect(await songText()).toBe(text);
});
