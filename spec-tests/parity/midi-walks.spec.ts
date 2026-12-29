import { test, expect, type Locator, type Page } from '@playwright/test';
import { addTemplateBlock, freshServerPerTest, openApp } from '../../web/tests/support';

freshServerPerTest();

// M25, the three walks of the UX audit in the browser: each counts the clicks and fails above the number of the design. The MIDI device is a stand-in; nothing here says how a real one behaves.
async function plug(page: Page) {
  await page.addInitScript(() => {
    const input: any = { id: 'k', name: 'Stage Piano', state: 'connected', onmidimessage: null }, access: any = { inputs: new Map([['k', input]]), outputs: new Map(), onstatechange: null };
    (window as any).__midi = (bytes: number[]) => input.onmidimessage?.({ data: new Uint8Array(bytes) });
    (navigator as any).requestMIDIAccess = async () => access;
  });
}
const midi = (page: Page, bytes: number[]) => page.evaluate((b) => (window as any).__midi(b), bytes);
/** Counts what a person clicks. */
function counter() {
  let count = 0;
  return { get count() { return count; }, async click(what: Locator, options = {}) { count++; await what.click(options); } };
}
const nodes = (page: Page) => page.evaluate(() => import('/app/store.js').then((s) => s.flat().nodes.map((n: any) => ({ id: n.id, params: n.params }))));

test('walk 1: a first keyboard to a clip in the song, in at most 5 clicks', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  const walk = counter(), dock = page.locator('#keys-dock');
  await walk.click(page.locator('#btn-keys'));
  await walk.click(dock.getByRole('button', { name: 'MIDI in', exact: true }));
  await expect(dock.locator('.keys-midi')).toHaveAttribute('aria-pressed', 'true');
  await walk.click(dock.locator('.keys-record'));
  await midi(page, [0x90, 60, 100]);
  await page.waitForTimeout(150);
  await midi(page, [0x80, 60, 0]);
  await walk.click(dock.locator('.keys-record'));
  await walk.click(dock.getByRole('button', { name: 'Keep as new clip' }));
  await expect.poll(async () => (await nodes(page)).find((n) => n.id === 'played-notes')?.params.notes ?? '', { timeout: 10000 }).toMatch(/:60:/);
  // the design says 4; the browser asks once more: MIDI in is a permission of the page, so it cannot turn itself on
  expect(walk.count).toBeLessThanOrEqual(5);
});

test('walk 1b: what was played without recording is captured', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  const walk = counter(), dock = page.locator('#keys-dock');
  await walk.click(page.locator('#btn-keys'));
  await expect(dock.getByRole('button', { name: 'Capture' }).first()).toBeDisabled();
  await walk.click(dock.getByRole('button', { name: 'MIDI in', exact: true }));
  await expect(dock.locator('.keys-midi')).toHaveAttribute('aria-pressed', 'true');
  await midi(page, [0x90, 62, 100]);
  await page.waitForTimeout(150);
  await midi(page, [0x80, 62, 0]);
  await walk.click(dock.locator('.keys-capture'));
  await expect(dock.locator('.mls-review-info')).toContainText('1 note');
  await dock.getByRole('button', { name: 'Discard take' }).click();
  await dock.getByRole('button', { name: 'Undo' }).click();
  await expect(dock.locator('.mls-review')).toBeVisible();   // a slip loses nothing
  await walk.click(dock.getByRole('button', { name: 'Keep as new clip' }));
  await expect.poll(async () => (await nodes(page)).some((n) => n.id === 'played-notes'), { timeout: 10000 }).toBe(true);
  expect(walk.count).toBeLessThanOrEqual(4);
});

test('a count-in of a bar, and a take that is put on another grid in the review', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await page.evaluate(() => import('/app/midi-hub.js').then((m) => m.setMidi(true)));
  await page.evaluate(() => import('/app/keys-dock.js').then((m) => m.openKeysTab('keyboard')));
  const dock = page.locator('#keys-dock'), record = dock.locator('.keys-record');
  await dock.getByLabel('Count-in').selectOption('1');
  await record.click();
  await expect(record).toHaveText(/Count-in [1-4]/);
  await midi(page, [0x90, 50, 100]);   // far before beat one: not in the take
  await midi(page, [0x80, 50, 0]);
  await expect(record).toHaveAttribute('data-state', 'recording', { timeout: 10000 });
  await midi(page, [0x90, 60, 100]);
  await page.waitForTimeout(200);
  await midi(page, [0x80, 60, 0]);
  await record.click();
  const review = dock.locator('.mls-review');
  await expect(review.locator('.mls-review-info')).toContainText('1 note');
  await expect(review.getByLabel('Strength (%)')).toHaveValue('100');
  await expect(review.getByLabel('Quantize')).toHaveValue('0');   // as played until a grid is chosen
  await expect(review.getByLabel('Strength (%)')).toBeHidden();
  await review.getByLabel('Quantize').selectOption({ label: '1/4' });
  await review.getByLabel('Swing (%)').fill('90');
  await review.getByLabel('Swing (%)').press('Enter');
  await expect(review.getByLabel('Swing (%)')).toHaveAttribute('aria-invalid', 'true');   // 0 to 60
  await review.getByLabel('Swing (%)').press('Escape');
  await expect(review.getByLabel('Swing (%)')).toHaveValue('0');
  await review.getByRole('button', { name: 'Keep as new clip' }).click();
  const notes = async () => (await nodes(page)).find((n) => n.id === 'played-notes')?.params.notes ?? '';
  await expect.poll(notes, { timeout: 10000 }).toMatch(/^"?1:\d:1:60:100/);   // on a whole beat, a quarter long
});

test('walk 2: a knob on a filter, in at most 3 clicks', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'filter', 'tone');
  const walk = counter();
  await walk.click(page.locator('.node[data-id="tone"]').getByRole('button', { name: 'Advanced', exact: true }));
  const knob = page.locator('#studio svg[role="slider"][aria-label="Cutoff"]').first();
  await walk.click(knob, { button: 'right' });
  await walk.click(page.getByText('MIDI Learn', { exact: true }));   // it switches MIDI in on itself
  await expect(page.locator('.mc-learn')).toContainText('Turn a knob or press a button for cutoff.');
  for (const value of [60, 61, 62, 63]) await midi(page, [0xb0, 21, value]);
  await expect(page.locator('.mc-learn')).toContainText('CC 21 turns cutoff.');
  const cutoff = async () => (await nodes(page)).find((n) => n.id === 'tone')?.params.cutoff;
  for (let value = 64; value <= 127; value += 3) await midi(page, [0xb0, 21, value]);
  await expect.poll(cutoff, { timeout: 5000 }).toBe('20000 Hz');
  expect(walk.count).toBeLessThanOrEqual(3);
});

test('walk 3: a pad on another drum, in at most 3 clicks once the panel is there', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await page.evaluate(() => import('/app/midi-hub.js').then((m) => m.setMidi(true)));
  await page.evaluate(() => import('/app/keys-dock.js').then((m) => m.openKeysTab('devices')));
  const walk = counter(), dock = page.locator('#keys-dock');
  await walk.click(dock.getByRole('button', { name: 'Pad Mapping' }));
  await walk.click(dock.locator('.mc-pad[data-pad="2"]'));
  await walk.click(dock.getByRole('button', { name: /^(crash|Crash)$/ }));
  await expect(dock.locator('.mc-pad[data-pad="2"]')).toContainText(/crash/i);
  const heard = await page.evaluate(async () => {
    const { player } = await import('/app/keys-play.js'), log: number[] = [];
    player.tap((type: string, pitch: number) => { if (type === 'on') log.push(pitch); });
    (window as any).__midi([0x99, 37, 100]);
    return log;
  });
  expect(heard).toEqual([49]);   // the crash of General MIDI, also in a take
  expect(walk.count).toBeLessThanOrEqual(3);
});

test('the panels fit a phone, with whole letters', async ({ page }) => {
  await plug(page);
  await page.setViewportSize({ width: 390, height: 844 });
  await openApp(page, { reset: false });
  await page.evaluate(() => import('/app/midi-hub.js').then((m) => m.setMidi(true)));
  for (const tab of ['devices', 'pads', 'mappings']) {
    await page.evaluate((name) => import('/app/keys-dock.js').then((m) => m.openKeysTab(name)), tab);
    const box = (await page.locator('#keys-dock').boundingBox())!;
    expect(box.x).toBeGreaterThanOrEqual(0);
    expect(box.x + box.width).toBeLessThanOrEqual(390);
    const cut = await page.locator('#keys-tab-panel').evaluate((panel) => {
      const shown = [...panel.querySelectorAll<HTMLElement>('button, .mc-label, h3')].filter((e) => e.offsetParent);
      return shown.filter((e) => e.scrollHeight > e.clientHeight + 1).map((e) => e.textContent);
    });
    expect(cut).toEqual([]);
  }
  await expect(page.locator('#keys-dock').getByRole('tab', { name: 'Monitor' })).toBeHidden();   // it needs more than 900 px
  // with the review of a take in it the buttons of the head stay on the screen
  const record = page.locator('#keys-dock .keys-record');
  await record.click();
  await midi(page, [0x90, 60, 100]);
  await page.waitForTimeout(150);
  await midi(page, [0x80, 60, 0]);
  await record.click();
  await expect(page.locator('#keys-dock .mls-review')).toBeVisible();
  expect((await record.boundingBox())!.y).toBeGreaterThanOrEqual(0);
});

test('the monitor shows what came in and stands still while it is paused', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await page.evaluate(() => import('/app/keys-dock.js').then((m) => m.openKeysTab('monitor')));
  const dock = page.locator('#keys-dock');
  await dock.getByRole('button', { name: 'Listen' }).click();
  await expect(dock.getByText('Play a key or turn a knob.')).toBeVisible();
  await midi(page, [0x90, 60, 100]);
  await expect(dock.getByRole('row', { name: /Note on/ })).toContainText('C4  velocity 100');
  await dock.getByRole('button', { name: 'Pause' }).click();
  await midi(page, [0xe0, 0, 72]);
  await expect(dock.getByText(/1 new/)).toBeVisible();
  await expect(dock.getByRole('row', { name: /Bend/ })).toHaveCount(0);
  await dock.getByRole('button', { name: 'Resume' }).click();
  await expect(dock.getByRole('row', { name: /Bend/ })).toHaveCount(1);
});

test('a take outlives the dock and the page, and keeping it again replaces its clip', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await page.evaluate(() => import('/app/midi-hub.js').then((m) => m.setMidi(true)));
  await page.locator('#btn-keys').click();
  const dock = page.locator('#keys-dock');
  await dock.locator('.keys-record').click();
  await midi(page, [0x90, 60, 100]);
  await page.waitForTimeout(150);
  await page.locator('#btn-keys').click();   // closed while it records
  await midi(page, [0x80, 60, 0]);
  await page.locator('#btn-keys').click();
  await expect(dock.locator('.keys-record')).toHaveAttribute('data-state', 'recording');
  await dock.locator('.keys-record').click();
  await expect(dock.locator('.mls-review')).toBeVisible();
  await page.reload();
  await page.locator('#btn-keys').click();
  await dock.getByRole('button', { name: 'Takes (1)' }).click();
  await page.locator('#menu').getByText(/Not in a song yet/).click();
  await dock.getByRole('button', { name: 'Keep as new clip' }).click();
  await expect.poll(async () => (await nodes(page)).some((n) => n.id === 'played-notes'), { timeout: 10000 }).toBe(true);
  await expect(dock.getByText(/^Kept in played-notes\./)).toBeVisible();   // the clip is there before Keep has ended
  await dock.getByRole('button', { name: 'Takes (1)' }).click();
  await page.locator('#menu').getByText(/Kept in played-notes/).click();
  await expect(dock.getByText('Keep replaces what this take wrote before.')).toBeVisible();
  await dock.locator('.mls-review').getByLabel('Quantize').selectOption({ label: '1/4' });
  await dock.getByRole('button', { name: 'Keep', exact: true }).click();
  // how long the key was down depends on the machine
  const notes = async () => (await nodes(page)).find((n) => n.id === 'played-notes')?.params.notes ?? '';
  await expect.poll(notes, { timeout: 10000 }).toMatch(/^"?1:0:\d+:60:100/);
  expect((await nodes(page)).filter((n) => n.id.startsWith('played-notes'))).toHaveLength(1);
});

test('a second tab does not get MIDI in until it asks for it', async ({ page, context }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await page.evaluate(() => import('/app/midi-hub.js').then((m) => m.setMidi(true)));
  const other = await context.newPage(), dock = other.locator('#keys-dock');
  await plug(other);
  await openApp(other, { reset: false });
  await other.evaluate(() => import('/app/keys-dock.js').then((m) => m.openKeysTab('devices')));
  await expect(dock.getByText('MIDI in is used by another tab.')).toBeVisible();
  await dock.getByRole('button', { name: 'Use it here' }).click();
  await expect.poll(() => other.evaluate(() => import('/app/midi-hub.js').then((m) => m.midiActive()))).toBe(true);
  await expect.poll(() => page.evaluate(() => import('/app/midi-hub.js').then((m) => m.midiActive()))).toBe(false);
});

test('an action of the Studio is kept and named, and Momentary stops Play on release', async ({ page }) => {
  await plug(page);
  await page.addInitScript(() => localStorage.setItem('ample.midi.global', JSON.stringify({ '1:20': { command: 'pluginKeys' }, '1:23': { command: 'metronome', press: 'momentary' } })));
  await openApp(page, { reset: false });
  await page.evaluate(() => import('/app/midi-hub.js').then((m) => m.setMidi(true)));
  await page.evaluate(() => import('/app/keys-dock.js').then((m) => m.openKeysTab('mappings')));
  const dock = page.locator('#keys-dock');
  await expect(dock.getByRole('row', { name: /CC 20/ })).toContainText('Plugins on the keys (Studio only)');
  await dock.getByRole('tab', { name: 'Keyboard' }).click();
  const box = dock.getByLabel('Metronome');
  await expect(box).toBeChecked();
  await midi(page, [0xb0, 23, 127]);
  await expect(box).not.toBeChecked();
  await midi(page, [0xb0, 23, 0]);
  await expect(box).toBeChecked();
  expect(await page.evaluate(() => JSON.parse(localStorage.getItem('ample.midi.global')!)['1:20'])).toEqual({ command: 'pluginKeys' });
});
