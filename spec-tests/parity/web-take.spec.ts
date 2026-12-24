import { test, expect, type Page } from '@playwright/test';
import { addTemplateBlock, freshServerPerTest, openApp } from '../../web/tests/support';

freshServerPerTest();

// M25-W1: a take of the keyboard dock with the song, in layers, into a clip that is there. The keys are played through keys-play.js and the song is a stand-in player: no audio is heard.
const key = (page: Page, pitch: number, ms = 120) => page.evaluate(async ([p, long]) => {
  const { player } = await import('/app/keys-play.js' as string);
  player.on(p, 100);
  await new Promise((done) => setTimeout(done, long));
  player.off(p);
}, [pitch, ms]);
const params = (page: Page, id: string) => page.evaluate((name) => import('/app/store.js' as string).then((s) => s.flat().nodes.find((n: any) => n.id === name)?.params ?? null), id);
const ids = (page: Page): Promise<string[]> => page.evaluate(() => import('/app/store.js' as string).then((s) => s.flat().nodes.map((n: any) => n.id)));
const choose = (page: Page, id: string) => page.evaluate((name) => import('/app/store.js' as string).then((s) => { s.select(name); s.notifySelection(); s.notify(); }), id);
async function dockOf(page: Page) {
  await page.evaluate(() => import('/app/keys-dock.js' as string).then((m) => m.openKeysTab('keyboard')));
  const dock = page.locator('#keys-dock');
  await dock.getByLabel('Metronome').uncheck();
  return dock;
}
/** A song that plays from a second on, for as long as the page has not stopped it. */
const song = (page: Page, from: number) => page.evaluate(async (start) => {
  const { setExternalPlayer, notifyPlayer } = await import('/app/player.js' as string), began = performance.now(), state = { on: true };
  setExternalPlayer({ playing: () => state.on, take: () => 'song', time: () => start + (performance.now() - began) / 1000, duration: () => 600, stop: () => { state.on = false; } });
  const timer = setInterval(notifyPlayer, 30);
  (window as any).__stopSong = () => { state.on = false; clearInterval(timer); notifyPlayer(); };
  notifyPlayer();
}, from);

test('a take goes into the chosen clip: Add leaves its notes, Replace takes their place, and Undo is one step', async ({ page }) => {
  await openApp(page);
  await addTemplateBlock(page, 'midi-clip', 'tune');
  await page.evaluate(() => import('/app/store.js' as string).then((s) => s.edit([{ type: 'setParameter', block: 'tune', name: 'notes', value: '"1:0:1:50:100 2:0:1:52:100"' }])));
  const dock = await dockOf(page), record = dock.locator('.keys-record'), review = dock.locator('.mls-review');
  await choose(page, 'tune');
  await review.waitFor({ state: 'hidden' });
  await record.click(); await key(page, 60); await record.click();
  await review.getByLabel('Sound').selectOption('Clip only');
  await review.getByRole('button', { name: 'Keep in tune' }).click();
  await expect.poll(async () => (await params(page, 'tune')).notes).toMatch(/^"?1:0:1:50:100 1:0:[\d.]+:60:100 2:0:1:52:100/);
  await page.evaluate(() => import('/app/store.js' as string).then((s) => s.undo()));
  await expect.poll(async () => (await params(page, 'tune')).notes).not.toContain(':60:');
  await dock.getByLabel('Write', { exact: true }).selectOption('Replace');
  await record.click(); await key(page, 62); await record.click();
  await review.getByRole('button', { name: 'Keep in tune' }).click();
  await expect.poll(async () => (await params(page, 'tune')).notes).toMatch(/^"?1:0:[\d.]+:62:100 2:0:1:52:100/);
});

test('a take with its sound is a clip, an instrument and a way to the master in one step of Undo', async ({ page }) => {
  await openApp(page);
  const before = await ids(page), dock = await dockOf(page), record = dock.locator('.keys-record');
  await record.click(); await key(page, 60, 600); await record.click();
  await expect(dock.getByText(/^New clip \+ Acoustic Grand Piano > /)).toBeVisible();   // said before it is done
  expect(await ids(page)).toEqual(before);
  await dock.getByRole('button', { name: 'Keep as new clip' }).click();
  await expect.poll(async () => (await ids(page)).length, { timeout: 20000 }).toBeGreaterThan(before.length + 1);
  // at the level it was heard
  const gm = await params(page, 'acoustic-grand-piano');
  expect(gm.level).toBe('raw');
  expect(Number.parseFloat(gm.gain)).toBeGreaterThan(-24);
  expect(await ids(page)).toContain('played-notes');
  await page.evaluate(() => import('/app/store.js' as string).then((s) => s.undo()));
  await expect.poll(() => ids(page)).toEqual(before);
});

test('a loop length gives layers, and one of them can be kept', async ({ page }) => {
  await openApp(page);
  const dock = await dockOf(page), record = dock.locator('.keys-record'), review = dock.locator('.mls-review');
  await dock.getByLabel('Loop length').selectOption('1 bar');
  const bar = await page.evaluate(async () => {
    const { S } = await import('/app/store.js' as string), { barMilliseconds } = await import('/lib/meter.mjs' as string);
    return barMilliseconds(S.doc.project.tempo);
  });
  await record.click(); await key(page, 60);
  await page.waitForTimeout(bar);
  await expect(record).toContainText('layer 2');
  await key(page, 64); await record.click();
  await expect(review.locator('.mls-review-info')).toContainText('2 notes');
  await review.getByLabel('Layer').selectOption('Layer 2');
  await expect(review.locator('.mls-review-info')).toContainText('1 note over 1 bar');
  await review.getByLabel('Sound').selectOption('Clip only');
  await review.getByRole('button', { name: 'Keep as new clip' }).click();
  await expect.poll(async () => (await params(page, 'played-notes'))?.notes ?? '').toMatch(/:64:100/);
  expect((await params(page, 'played-notes')).notes).not.toContain(':60:');
});

test('a take with the song has its place, and ends when the song stops', async ({ page }) => {
  await openApp(page);
  const dock = await dockOf(page), record = dock.locator('.keys-record'), review = dock.locator('.mls-review');
  const seconds = await page.evaluate(async () => {
    const { S } = await import('/app/store.js' as string), { barMilliseconds } = await import('/lib/meter.mjs' as string);
    return (barMilliseconds(S.doc.project.tempo) * 4) / 1000;
  });
  await song(page, seconds + 0.2);   // bar 5
  await record.click();
  await expect(record).toHaveAttribute('data-state', 'recording');
  await key(page, 60);
  await page.evaluate(() => (window as any).__stopSong());
  await expect(review).toBeVisible();
  await review.getByLabel('Sound').selectOption('Clip only');
  await review.getByRole('button', { name: 'Keep as new clip' }).click();
  const at = () => page.evaluate(() => import('/app/store.js' as string).then((s) => s.flat().nodes.find((n: any) => n.id === 'played-notes')?.parts?.[0]?.at));
  await expect.poll(at).toBe(5);
});

test('With the song presses Play and waits for the song', async ({ page }) => {
  await openApp(page);
  const dock = await dockOf(page), record = dock.locator('.keys-record');
  await page.evaluate(() => {
    (window as any).__plays = 0;
    document.getElementById('btn-preview')!.addEventListener('click', (event) => { event.stopImmediatePropagation(); (window as any).__plays++; }, true);
  });
  await dock.getByLabel('With the song').check();
  await record.click();
  await expect(record).toHaveText('● Waiting for the song');
  expect(await page.evaluate(() => (window as any).__plays)).toBe(1);
  await song(page, 0);
  await expect(record).toHaveAttribute('data-state', 'recording');
});

test('Keep at once asks nothing', async ({ page }) => {
  await openApp(page);
  const dock = await dockOf(page), record = dock.locator('.keys-record');
  await dock.getByLabel('Keep at once').check();
  await record.click(); await key(page, 60); await record.click();
  await expect.poll(async () => (await params(page, 'played-notes'))?.notes ?? '', { timeout: 20000 }).toMatch(/:60:100/);
  await expect(dock.locator('.mls-review')).toBeHidden();
});

test('punch out is a bar after punch in', async ({ page }) => {
  await openApp(page);
  const dock = await dockOf(page), from = dock.getByLabel('Punch in'), to = dock.getByLabel('Punch out');
  await from.fill('5'); await from.press('Enter');
  await to.fill('5'); await to.press('Enter');
  await expect(to).toHaveValue('0');
  await expect(dock.getByText('Punch out is a bar after punch in.')).toBeVisible();
  await to.fill('9'); await to.press('Enter');
  await expect(to).toHaveValue('9');
});

test('a key without a sound still ends its note in a take', async ({ page }) => {
  await page.route('**/api/gm/audition', (route) => route.fulfill({ status: 500, json: { error: { code: 'AMP5000', message: 'no sound' } } }));
  await openApp(page);
  const dock = await dockOf(page), record = dock.locator('.keys-record');
  await record.click(); await key(page, 60, 100);
  await page.waitForTimeout(1200);
  await record.click();
  const length = await page.evaluate(() => import('/app/keys-takes.js' as string).then((m) => m.takes.list[0].finished.take.parts[0].notes[0].length));
  expect(length).toBeLessThan(1);
});
