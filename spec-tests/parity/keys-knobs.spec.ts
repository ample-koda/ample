import { test, expect, type Page } from '@playwright/test';
import { api, freshServerPerTest, openApp, state } from '../../web/tests/support';

// A knob that is turned while the keyboard plays with the song: Record holds it back and Keep makes a curve of it; Capture finds it again after it was written. The fader and the pan of the mixer.
freshServerPerTest();
test.setTimeout(180_000);   // each test builds the song and plays it
const song = `composition "knobs" { ample 4  tempo 120  master-seed 3 }

drums beat at 1 for 32 {
  pattern kick:x...x...x...x...
}

mixer mix {
  gains "-3"
  from beat.audio -> audio1
}

master out {
  from mix.audio -> audio
}
`;
const songText = async () => (await api('/api/doc?path=song.amplet')).text as string;
const lane = (page: Page) => page.locator('#nectar-mixer .mixstrip[data-block="mix"] .mixchan').first();
const midi = (page: Page, bytes: number[]) => page.evaluate((b) => (window as any).__midi(b), bytes);
const place = (page: Page) => page.evaluate(async () => { const s = (await import('/app/player.js')).playerState(); return s.playing ? s.time : -1; });
async function strike(page: Page) { await midi(page, [0x90, 60, 100]); await page.waitForTimeout(150); await midi(page, [0x80, 60, 0]); }
async function pan(page: Page, steps: number) {
  await lane(page).locator('.mixpan [role=slider]').focus();
  for (let i = 0; i < steps; i++) { await page.keyboard.press('PageUp'); await page.waitForTimeout(120); }
}

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => {
    localStorage.setItem('ample.workflow', JSON.stringify('nectar'));
    const input: any = { id: 'k', name: 'Stage Piano', state: 'connected', onmidimessage: null }, access: any = { inputs: new Map([['k', input]]), outputs: new Map(), onstatechange: null };
    (window as any).__midi = (bytes: number[]) => input.onmidimessage?.({ data: new Uint8Array(bytes) });
    (navigator as any).requestMIDIAccess = async () => access;
  });
  await openApp(page, { reset: false });
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song } });
  await expect.poll(async () => (await state(page)).text).toBe(song);
  await page.evaluate(async () => { await (await import('/app/midi-hub.js')).setMidi(true); (await import('/app/keys-dock.js')).openKeysDock(); });
  // built first: a build that ends while the song plays puts another sound under it, and that ends a take
  await page.evaluate(() => (document.querySelector('#btn-build') as HTMLButtonElement).click());
  await expect(page.locator('#btxt')).not.toHaveText('idle');
  await expect(page.locator('#btxt')).toHaveText('idle', { timeout: 120_000 });
  await page.evaluate(async () => { (await import('/app/midi-commands.js')).transport.play(); });
  await expect.poll(() => place(page), { timeout: 60000 }).toBeGreaterThan(2.2);   // in bar 2
});

test('Capture keeps the turns that were written already, with the value of before in front', async ({ page }) => {
  const dock = page.locator('#keys-dock');
  await strike(page);
  await pan(page, 2);
  await expect.poll(songText).toMatch(/pan "[1-9]/);
  await strike(page);
  await dock.locator('.keys-capture').click();
  await expect(dock.locator('.mls-review-info')).toContainText('2 notes, 1 knob');
  await expect(dock.locator('.mls-review')).toContainText('Curve: pan1 of mix');
  await dock.locator('.mls-review-keep').click();
  await expect.poll(songText).toMatch(/pan1 "?auto\(1:0 hold, [2-9]/);
  await page.evaluate(async () => { await (await import('/app/store.js')).undo(); });
  await expect.poll(songText).not.toContain('auto(');
  expect(await songText()).not.toContain('midi-clip');   // one step of Undo for both
});

test('Record holds a turn back until Keep, also without a note, and a turn before it is written', async ({ page }) => {
  const dock = page.locator('#keys-dock'), before = await songText();
  await dock.locator('.keys-record').click();
  await expect(dock.locator('.keys-record')).toHaveAttribute('data-state', 'recording');
  await pan(page, 2);
  expect(await songText()).toBe(before);
  await dock.locator('.keys-record').click();
  await expect(dock.locator('.mls-review-info')).toContainText('1 knob over');
  await expect(lane(page).locator('.mixpan [role=slider]')).toHaveAttribute('aria-valuenow', '0');   // the song still has the old value
  await expect(dock.locator('.mls-review-keep')).toHaveText('Keep as curve');
  await dock.locator('.mls-review-keep').click();
  await expect.poll(songText).toMatch(/pan1 "?auto\(1:0 hold, [2-9]/);
});

test('with Record knob moves off a knob is written and no take has it', async ({ page }) => {
  const dock = page.locator('#keys-dock');
  await dock.getByRole('button', { name: 'Maximize the keyboard' }).click();
  await dock.getByLabel('Record knob moves').uncheck();
  await strike(page);
  await pan(page, 1);
  await expect.poll(songText).toMatch(/pan "[1-9]/);
  await dock.locator('.keys-capture').click();
  await expect(dock.locator('.mls-review-info')).toContainText('1 note over');
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await page.evaluate(async () => { (await import('/app/keys-dock.js')).openKeysTab('keyboard'); });
  await expect(dock.getByLabel('Record knob moves')).not.toBeChecked();
});

test('Keep again: bars without anything are refused, bars with only a knob keep the clip of the take', async ({ page }) => {
  const made = await page.evaluate(async () => {
    const [{ saveTakeAsClip, finishedTake }, { flat }] = await Promise.all([import('/app/keys-take.js' as string), import('/app/store.js' as string)]);
    const note = { start: 4, length: 1, pitch: 60, velocity: 100, lap: 0, press: [] };
    const take = finishedTake({ parts: [{ drums: false, notes: [note], lanes: [] }], bars: 3, firstBar: 1, beatsPerBar: 4, from: 4, to: 16, inSong: true, loopFrom: 0, loopTo: 0, laps: 1,
      knobs: [{ block: 'mix', name: 'pan1', points: [{ beat: 9, value: 12, lap: 0 }] }] });
    const all = { fromBar: 0, toBar: 3 }, param = () => flat().nodes.find((n: any) => n.id === 'mix').params.pan1;
    const clips = () => flat().nodes.filter((n: any) => n.tpl === 'midi-clip').length;
    const first = await saveTakeAsClip(take, all), curve = param();
    const had = { had: first.clips, curves: first.curves };
    const empty = await saveTakeAsClip(take, { fromBar: 2, toBar: 3 }, had), stays = param();
    const knob = await saveTakeAsClip(take, { fromBar: 1, toBar: 2 }, had);
    await saveTakeAsClip(take, all, { had: knob.clips, curves: knob.curves });
    return { curve, stays, empty, same: JSON.stringify(knob.clips) === JSON.stringify(first.clips), clips: clips() };
  });
  expect(made.curve).toContain('auto(');
  expect(made.stays).toBe(made.curve);
  expect(made.empty).toEqual({ names: [], remarks: ['Nothing was played in those bars.'] });
  expect(made.same).toBe(true);
  expect(made.clips).toBe(1);
});

test('what was heard of a knob is taken back under the name it was heard with', async ({ page }) => {
  const back = await page.evaluate(async () => {
    const [chain, tape] = await Promise.all([import('/app/live-chain.js' as string), import('/app/knob-tape.js' as string)]);
    const heard: string[] = [], end = chain.onChainPreview((block: string, name: string, value: string | null) => { if (value === null) heard.push(`${block}.${name}`); });
    tape.openTape();
    tape.knobMoved({ block: 'mix', name: 'level1' }, -6);
    tape.closeTape(); end();
    return heard;
  });
  expect(back).toEqual(['mix.level1', 'mix.levels']);
});
