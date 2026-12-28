import { test, expect, type Page } from '@playwright/test';
import { addTemplateBlock, freshServerPerTest, openApp } from '../../web/tests/support';

freshServerPerTest();

// M25: a stand-in for a Launchkey Mini MK4 (two inputs, two outputs of Web MIDI). The bytes come from the Programmer's Reference Guide v2.0 (the pages are in web/lib/launchkey.mjs).
const KEYS = 'Launchkey Mini MK4 37', DAW = 'MIDIIN2 (Launchkey Mini MK4 37)';
async function plug(page: Page, { refuseSysex = false } = {}) {
  await page.addInitScript(({ keys, daw, refuse }) => {
    const hex = (bytes: number[]) => [...bytes].map((b) => b.toString(16).padStart(2, '0')).join('');
    const port = (id: string, name: string) => ({
      id,
      name,
      state: 'connected',
      onmidimessage: null as any,
      send(bytes: number[]) { (window as any).__sent.push([name, hex(bytes)]); },
    });
    const inputs = new Map([['k', port('k', keys)], ['d', port('d', daw)]]);
    const outputs = new Map([['ko', port('ko', keys)], ['do', port('do', daw.replace('MIDIIN2', 'MIDIOUT2'))]]);
    const access: any = { inputs, outputs, onstatechange: null };
    Object.assign(window as any, {
      __sent: [], __asked: [],
      __midi: (id: string, bytes: number[]) => (inputs.get(id) as any).onmidimessage?.({ data: new Uint8Array(bytes) }),
      __unplug: () => { inputs.clear(); outputs.clear(); access.onstatechange?.(); },
    });
    (navigator as any).requestMIDIAccess = async (options: any) => {
      (window as any).__asked.push(Boolean(options?.sysex));
      if (options?.sysex && refuse) throw new DOMException('Permission denied', 'NotAllowedError');
      return access;
    };
  }, { keys: KEYS, daw: DAW, refuse: refuseSysex });
}
const midi = (page: Page, port: 'k' | 'd', bytes: number[]) => page.evaluate(([p, b]) => (window as any).__midi(p, b), [port, bytes] as const);
const sent = (page: Page) => page.evaluate(() => (window as any).__sent as [string, string][]);
const on = (page: Page) => page.evaluate(() => import('/app/midi-hub.js').then((m) => m.setMidi(true)));

/** Opens the largest keyboard dock on a tab. */
async function openTab(page: Page, name: string) {
  await page.evaluate(() => import('/app/keys-dock.js').then((m) => m.openKeysDock()));
  const dock = page.locator('#keys-dock');
  await dock.getByRole('button', { name: 'Maximize the keyboard' }).click();
  await dock.getByRole('tab', { name }).click();
  return dock;
}

test('the Launchkey is taken over without system exclusive messages and given back', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await on(page);
  const first = await sent(page);
  expect(first.slice(0, 3).map(([, bytes]) => bytes)).toEqual(['9f0c00', '9f0c7f', 'b65401']);
  expect(new Set(first.map(([name]) => name))).toEqual(new Set(['MIDIOUT2 (Launchkey Mini MK4 37)']));
  expect(first.filter(([, bytes]) => bytes.startsWith('f0'))).toEqual([]);
  expect(await page.evaluate(() => (window as any).__asked)).toEqual([false]);
  expect(await page.evaluate(() => import('/app/midi-hub.js').then((m) => m.midiNames()))).toEqual([KEYS]);   // the port for the buttons is no keyboard
  await page.evaluate(() => import('/app/midi-hub.js').then((m) => m.setMidi(false)));
  expect((await sent(page)).slice(-2).map(([, bytes]) => bytes)).toEqual(['b65400', '9f0c00']);
});

test('an encoder turns the chosen block and writes it once', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'filter', 'tone');
  await page.evaluate(() => import('/app/store.js').then((s) => s.select('tone')));
  await on(page);
  const cutoff = () => page.evaluate(() => import('/app/store.js').then((s) => s.flat().nodes.find((n: any) => n.id === 'tone').params.cutoff));
  for (const value of [100, 110, 127]) await midi(page, 'd', [0xbf, 21, value]);
  await expect.poll(cutoff, { timeout: 5000 }).toBe('20000 Hz');   // the top of the range
  await page.evaluate(() => import('/app/store.js').then((s) => s.undo()));
  await expect.poll(cutoff).not.toBe('20000 Hz');   // three messages were one step
});

test('the pads play drums and are recorded apart from the keys', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await on(page);
  const heard = await page.evaluate(async () => {
    const { player } = await import('/app/keys-play.js'), log: unknown[] = [];
    player.tap((type: string, pitch: number, value: number, channel: number) => log.push([type, pitch, channel]));
    const send = (window as any).__midi;
    send('k', [0x90, 60, 100]); send('k', [0xb0, 64, 127]); send('k', [0x99, 36, 100]); send('k', [0x99, 36, 0]); send('k', [0x90, 60, 0]);   // the pedal holds the key, not the pad
    send('d', [0x99, 38, 100]); send('d', [0x99, 38, 0]);   // the pads of the other port, once AMPLE drives the Drum mode
    send('d', [0x90, 112, 100]); send('d', [0x80, 112, 0]);   // a pad of the mode for clips: without a set in Performance it is the drum of its place (page 12)
    send('k', [0xb0, 64, 0]);
    return log;
  });
  expect(heard).toEqual([['on', 60, 1], ['on', 36, 10], ['off', 36, 10], ['on', 38, 10], ['off', 38, 10], ['on', 36, 10], ['off', 36, 10], ['off', 60, 1]]);
});

test('an unplugged keyboard leaves no note behind', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await on(page);
  const heard = await page.evaluate(async () => {
    const { player } = await import('/app/keys-play.js'), log: unknown[] = [];
    player.tap((type: string, pitch: number) => log.push([type, pitch]));
    (window as any).__midi('k', [0x90, 60, 100]);
    (window as any).__unplug();
    return log;
  });
  expect(heard[0]).toEqual(['on', 60]);
  expect(heard).toContainEqual(['off', 60]);
});

test('text on the display is a choice of its own, and a no leaves the rest on', async ({ page }) => {
  await plug(page, { refuseSysex: true });
  await openApp(page, { reset: false });
  await on(page);
  await page.evaluate(() => import('/app/launchkey.js').then((m) => m.launchkey.setText(true)));
  expect(await page.evaluate(() => (window as any).__asked)).toEqual([false, true, false]);
  expect(await page.evaluate(() => import('/app/launchkey.js').then((m) => m.launchkey.text))).toBe(false);
  expect(await page.evaluate(() => import('/app/midi-hub.js').then((m) => m.midiActive()))).toBe(true);
  expect((await sent(page)).filter(([, bytes]) => bytes.startsWith('f0'))).toEqual([]);
});

test('text on the display is sent once the browser allows it', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await on(page);
  await page.evaluate(() => import('/app/display.js').then((m) => m.display.setMode('text')));
  await page.evaluate(() => import('/app/launchkey.js').then((m) => m.launchkey.setText(true)));
  expect((await sent(page)).some(([, bytes]) => bytes.startsWith('f00020290213062000'))).toBe(true);   // page 19: the first line of the resting display
});

test('the tab Devices shows the Launchkey once, with its state and its choices', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  const dock = await openTab(page, 'Devices');
  await expect(dock.getByText('MIDI in is off.')).toBeVisible();
  await dock.getByRole('button', { name: 'Turn on' }).click();
  await expect(dock.locator('.mc-device')).toHaveCount(1);   // two ports, one device
  await expect(dock.locator('.mc-device')).toContainText('Launchkey Mini MK4 37');
  await expect(dock.locator('.mc-status')).toHaveAttribute('aria-label', 'Launchkey Mini MK4 37, Connected');
  await expect(dock.getByRole('radio', { name: 'Plays notes' })).toBeChecked();
  await expect(dock.getByLabel('Display', { exact: true })).toHaveValue('graphics');
  await dock.getByRole('button', { name: 'Advanced' }).click();
  await expect(dock.getByLabel('Pad pressure')).toHaveValue('volume');
  await expect(dock.getByLabel('Profile')).toHaveValue('auto');
  await dock.getByLabel('Lights, buttons and display').uncheck();
  expect((await sent(page)).slice(-2).map(([, bytes]) => bytes)).toEqual(['b65400', '9f0c00']);
  await dock.getByRole('radio', { name: 'Off', exact: true }).click();
  await expect(dock.locator('.mc-status')).toHaveAttribute('aria-label', 'Launchkey Mini MK4 37, Off');
  const heard = await page.evaluate(async () => {
    const { player } = await import('/app/keys-play.js'), log: unknown[] = [];
    player.tap((type: string) => log.push(type));
    (window as any).__midi('k', [0x90, 60, 100]);
    return log;
  });
  expect(heard).toEqual([]);
  await dock.getByRole('tab', { name: 'Keyboard' }).click();
  await expect(dock.getByText(/^Output latency \(estimated\)/)).toBeVisible();
  await expect(dock.getByLabel('Effects while playing')).toHaveValue('fast');
});

test('a button learns an action, and undo takes the mapping away', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await on(page);
  const dock = await openTab(page, 'Mappings');
  await dock.getByRole('button', { name: 'Map an action' }).click();
  await page.locator('#menu').getByText('Next block', { exact: true }).click();
  await midi(page, 'k', [0xbf, 102, 127]);
  await midi(page, 'k', [0xbf, 102, 0]);
  await expect(dock.getByRole('row', { name: /CC 102 ch 16/ })).toContainText('Next block');
  const chosen = () => page.evaluate(() => import('/app/store.js').then((s) => s.S.sel));
  const before = await chosen();
  await midi(page, 'k', [0xbf, 102, 127]);
  expect(await chosen()).not.toBe(before);
  await page.locator('.mc-learn').getByRole('button', { name: 'Undo' }).click();
  await expect(dock.getByRole('row', { name: /CC 102 ch 16/ })).toHaveCount(0);
});

test('the display draws once the browser allows it, and the simulator needs no device', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await page.evaluate(() => import('/app/display-simulator.js').then((m) => m.showSimulator(true)));
  const simulator = page.getByRole('region', { name: 'Display Simulator' });
  await expect(simulator).toContainText('Simulated display: Launchkey MK4');
  const lit = () => simulator.locator('canvas').evaluate((c: HTMLCanvasElement) => c.getContext('2d')!.getImageData(0, 0, c.width, c.height).data.filter((v, i) => i % 4 === 0 && v > 200).length);
  await expect.poll(lit).toBeGreaterThan(100);
  await simulator.getByLabel('Profile').selectOption('generic-160x80');
  await expect.poll(() => simulator.locator('canvas').evaluate((c: HTMLCanvasElement) => [c.width, c.height])).toEqual([160, 80]);
  await on(page);
  await page.evaluate(() => import('/app/launchkey.js').then((m) => m.launchkey.setText(true)));
  await midi(page, 'd', [0xb6, 29, 2]);   // page 21: the answer to the question for the pad mode
  const bitmaps = async () => (await sent(page)).filter(([, bytes]) => bytes.startsWith('f000202902130920'));   // page 20
  await expect.poll(async () => (await bitmaps()).length).toBeGreaterThan(0);
  expect((await bitmaps())[0][1]).toHaveLength(1225 * 2);
  // no answer at all, as on the first real device: it draws all the same, so the pictures go on and no text takes their place
  await page.evaluate(() => import('/app/display.js').then((m) => m.center.director.place('Transport', 'Position', 'Bar 1.1')));
  await expect.poll(async () => (await bitmaps()).length).toBeGreaterThan(4);
  const status = () => page.evaluate(() => import('/app/launchkey.js').then((m) => m.launchkey.status));
  expect(await status()).toBe('Connected');
  expect((await sent(page)).filter(([, bytes]) => bytes === 'f00020290213042000f7' || bytes.startsWith('f00020290213062000'))).toEqual([]);   // page 18: no picture taken away, no text
  // it answers from now on
  await page.evaluate(() => {
    const push = (window as any).__sent.push;
    (window as any).__sent.push = function (one: [string, string]) {
      if (one[1].startsWith('f000202902130920')) setTimeout(() => (window as any).__midi('d', [0xf0, 0, 0x20, 0x29, 2, 0x13, 9, 0x7f, 0xf7]), 5);
      return push.call(this, one);
    };
  });
  const before = (await bitmaps()).length;
  await expect.poll(async () => (await bitmaps()).length).toBeGreaterThan(before + 1);   // the same picture goes again every second
});

test('the simulator shows every splash, and the choice is kept', async ({ page }) => {
  await openApp(page);
  await page.evaluate(() => import('/app/display-simulator.js').then((m) => m.showSimulator(true)));
  const simulator = page.getByRole('region', { name: 'Display Simulator' }), choice = simulator.getByLabel('Splash', { exact: true }), show = simulator.getByLabel('Show splash');
  const look = () => page.evaluate(() => import('/app/display.js').then((m) => m.center.director.model.look));
  await expect(choice).toHaveValue('random');
  await expect(show.locator('option')).toHaveCount(20);   // the ten splashes, the nine easter eggs and the line that asks
  for (const id of ['cassette', 'run']) {
    await show.selectOption(id);
    expect(await look()).toBe(id);
    await expect(show).toHaveValue('');
  }
  await choice.selectOption('hop');
  await simulator.getByLabel('Easter eggs').uncheck();
  await simulator.getByRole('button', { name: 'Show again' }).click();
  expect(await look()).toBe('hop');
  const kept = await page.evaluate(() => JSON.parse(localStorage.getItem('ample.display')!));
  expect([kept.splash, kept.easterEggs, kept.starts > 0]).toEqual(['hop', false, true]);
});

test('after a take the Play button of the device plays the take and not the song', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await on(page);
  await page.evaluate(() => import('/app/keys-dock.js').then((m) => m.openKeysDock()));
  const dock = page.locator('#keys-dock'), record = dock.locator('.keys-record');
  const tap = async (button: number) => { await midi(page, 'd', [0xbf, button, 127]); await midi(page, 'd', [0xbf, button, 0]); };   // page 7: Play 115, Record 117
  await tap(117);
  await expect(record).toHaveClass(/on/);
  await midi(page, 'k', [0x90, 60, 100]);
  await page.waitForTimeout(150);
  await midi(page, 'k', [0x80, 60, 0]);
  await tap(117);
  const play = dock.locator('.mls-review').getByRole('button', { name: /Play take|Stop/ });
  await expect(play).toHaveText('▶ Play take');
  await tap(115);
  await expect(play).toHaveText('■ Stop');
  expect((await sent(page)).filter(([, bytes]) => bytes.startsWith('b373')).at(-1)?.[1]).toBe('b3737f');   // page 14: Play is lit
  await tap(115);
  await expect(play).toHaveText('▶ Play take');
  expect(await page.evaluate(() => import('/app/player.js').then((m) => m.playerState().playing))).toBe(false);
  await dock.getByRole('button', { name: 'Discard take' }).click();
  await page.evaluate(() => { (window as any).__song = 0; document.getElementById('btn-preview')!.addEventListener('click', () => { (window as any).__song++; }); });
  await tap(115);
  await expect.poll(() => page.evaluate(() => (window as any).__song)).toBe(1);
});

test('a take keeps the pressure, the wheel and the pads, in two clips and one step of Undo', async ({ page }) => {
  await plug(page);
  await openApp(page, { reset: false });
  await on(page);
  await page.evaluate(() => import('/app/keys-dock.js').then((m) => m.openKeysDock()));
  const dock = page.locator('#keys-dock'), record = dock.locator('.keys-record');
  await record.click();
  await midi(page, 'k', [0x90, 60, 100]);
  await midi(page, 'k', [0xd0, 64]);
  await midi(page, 'k', [0x99, 36, 100]);
  await midi(page, 'k', [0xe0, 127, 127]);
  await page.waitForTimeout(200);
  await midi(page, 'k', [0x80, 60, 0]);
  await record.click();
  await dock.getByRole('button', { name: 'Keep as new clip' }).click();
  const params = (id: string) => page.evaluate((name) => import('/app/store.js').then((s) => s.flat().nodes.find((n: any) => n.id === name)?.params ?? null), id);
  await expect.poll(async () => (await params('played-notes'))?.notes ?? '', { timeout: 10000 }).toMatch(/:60:100;pressure/);
  expect((await params('played-notes')).bend).toContain(':100');
  expect((await params('drums-notes')).notes).toMatch(/:36:100/);
  await page.evaluate(() => import('/app/store.js').then((s) => s.undo()));
  await expect.poll(() => params('played-notes')).toBeNull();
  expect(await params('drums-notes')).toBeNull();
});

test('with the integration off the device is put back once and not taken over', async ({ page }) => {
  await plug(page);
  await page.addInitScript(() => localStorage.setItem('ample.launchkey', JSON.stringify({ on: false })));
  await openApp(page, { reset: false });
  await on(page);
  expect((await sent(page)).map(([, bytes]) => bytes)).toEqual(['b65400', '9f0c00']);
});
