import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, node, openApp } from '../../web/tests/support';

// What is asked for and what is in the audio element are two things (web/app/player.js). Every test compares the bytes that the element holds with the bytes of the take that the player
// names: a take id alone said B while A was heard.
const wav = () => {   // half a second of a square wave: a file of the project that is not one of the takes
  const samples = 22050, data = Buffer.alloc(44 + samples * 2);
  data.write('RIFF', 0); data.writeUInt32LE(36 + samples * 2, 4); data.write('WAVEfmt ', 8); data.writeUInt32LE(16, 16); data.writeUInt16LE(1, 20); data.writeUInt16LE(1, 22);
  data.writeUInt32LE(44100, 24); data.writeUInt32LE(88200, 28); data.writeUInt16LE(2, 32); data.writeUInt16LE(16, 34); data.write('data', 36); data.writeUInt32LE(samples * 2, 40);
  for (let i = 0; i < samples; i++) data.writeInt16LE(i % 100 < 50 ? 6000 : -6000, 44 + i * 2);
  return data;
};
freshServer({ files: { 'samples/tone.wav': wav() } });

const FILE = 'samples/tone.wav';
type Takes = { a: string; b: string; aData: string; bData: string };

/** Builds the song and plays A. The page remembers the element that plays, the bytes behind every object URL, and can hold back or lose the next sound that is put in the element. */
async function playingA(page: Page): Promise<Takes> {
  await page.addInitScript(() => {
    const w = window as any, blobs = new Map<string, Blob>(), make = URL.createObjectURL.bind(URL), play = HTMLMediaElement.prototype.play;
    URL.createObjectURL = (blob: Blob) => { const url = make(blob); blobs.set(url, blob); return url; };
    HTMLMediaElement.prototype.play = function () { w.__element ??= this; return play.call(this); };
    const src = Object.getOwnPropertyDescriptor(HTMLMediaElement.prototype, 'src')!;
    Object.defineProperty(HTMLMediaElement.prototype, 'src', { ...src, set(url: string) {
      const late = this === w.__element ? w.__late : undefined;
      w.__late = undefined;
      if (this === w.__element) clearTimeout(w.__coming);   // a sound that was held back does not come any more once another one goes in
      if (late === undefined) src.set!.call(this, url);
      else { this.removeAttribute('src'); this.load(); if (late > 0) w.__coming = setTimeout(() => src.set!.call(this, url), late); }   // 0: it never comes
    } });
    const remove = Element.prototype.removeAttribute;
    HTMLMediaElement.prototype.removeAttribute = function (name: string) { if (this === w.__element && name === 'src') clearTimeout(w.__coming); remove.call(this, name); };
    w.__heard = async () => {
      const url = w.__element?.getAttribute('src');
      if (!url || w.__element.readyState < 1) return null;
      const hash = new Uint8Array(await crypto.subtle.digest('SHA-256', await blobs.get(url)!.arrayBuffer()));
      return [...hash].map((x) => x.toString(16).padStart(2, '0')).join('');
    };
    w.__hashOf = async (address: string) => {
      const { readSound } = await import('/app/sound-source.js' as string);
      const hash = new Uint8Array(await crypto.subtle.digest('SHA-256', await (await readSound(address)).arrayBuffer()));
      return [...hash].map((x) => x.toString(16).padStart(2, '0')).join('');
    };
  });
  await openApp(page);
  await page.click('#btn-build');
  await expect(page.locator('#btxt')).toHaveText('idle');
  await expect(node(page, 'drums').locator('.player')).toBeVisible();
  const takes = await page.evaluate(() => (window as any).AMPLE_STATE.build.takes as Record<string, string>);
  const dataOf = async (take: string) => (await api(`/api/takes/${encodeURIComponent(take)}`)).audioDataId as string;
  const all = { a: takes.drums, b: takes.bass, aData: await dataOf(takes.drums), bData: await dataOf(takes.bass) };
  await play(page, all.a);
  await expectHeard(page, all.a, all.aData);
  return all;
}

const play = (page: Page, take: string) => page.evaluate(async (id) => {
  try { await (await import('/app/player.js' as string)).play(id); return ''; } catch (e) { return String((e as Error).message); }
}, take);
const start = (page: Page, take: string) => page.evaluate(async (id) => { void (await import('/app/player.js' as string)).play(id).catch(() => {}); }, take);
const stop = (page: Page) => page.evaluate(async () => (await import('/app/player.js' as string)).stop());
const state = (page: Page) => page.evaluate(() => (window as any).AMPLE_PLAYER.state());
const heard = (page: Page) => page.evaluate(() => (window as any).__heard() as Promise<string | null>);
const hashOf = (page: Page, address: string) => page.evaluate((a) => (window as any).__hashOf(a) as Promise<string>, address);
const lateSound = (page: Page, ms: number) => page.evaluate((late) => { (window as any).__late = late; }, ms);

/** The player names `take`, plays it, and the element holds its sound. */
async function expectHeard(page: Page, take: string, data: string) {
  const now = await state(page);
  expect({ take: now.take, playing: now.playing, loading: now.loading }).toEqual({ take, playing: true, loading: null });
  expect(await heard(page)).toBe(await hashOf(page, `/api/data/${data}`));
}
/** Nothing plays, and the take that is named (if any) is the one in the element. */
async function expectQuiet(page: Page, take: string | null, data?: string) {
  const now = await state(page);
  expect({ take: now.take, source: now.source, playing: now.playing, loading: now.loading }).toEqual({ take, source: null, playing: false, loading: null });
  expect(await heard(page)).toBe(data ? await hashOf(page, `/api/data/${data}`) : null);
}

/** Answers for the sound (or the record) of a take: each request takes the next of the list; after it they go through. */
async function answers(page: Page, address: string, list: { wait?: number; fail?: boolean }[]) {
  await page.route(`**${address}`, async (route) => {
    const { wait = 0, fail = false } = list.shift() ?? {};
    if (wait) await new Promise((r) => setTimeout(r, wait));
    await (fail ? route.fulfill({ status: 500, contentType: 'application/json', body: '{"title":"made to fail"}' }) : route.continue()).catch(() => {});
  });
}

test('a download that fails: the same take again is read again, and is what is heard', async ({ page }) => {
  const { a, b, aData, bData } = await playingA(page);
  await answers(page, `/api/data/${bData}`, [{ fail: true }]);
  expect(await play(page, b)).toContain('could not be read');
  await expectQuiet(page, a, aData);
  expect(await play(page, b)).toBe('');
  await expectHeard(page, b, bData);
  await stop(page);
});

test('a download that fails: the take before it plays on from the element', async ({ page }) => {
  const { a, b, aData, bData } = await playingA(page);
  await answers(page, `/api/data/${bData}`, [{ fail: true }]);
  expect(await play(page, b)).toContain('could not be read');
  expect(await play(page, a)).toBe('');
  await expectHeard(page, a, aData);
  await stop(page);
});

test('the number of a take that cannot be asked: the take that plays goes on, and the other one can be tried again', async ({ page }) => {
  const { a, b, aData, bData } = await playingA(page);
  await answers(page, `/api/takes/${encodeURIComponent(b)}`, [{ fail: true }]);
  expect(await play(page, b)).not.toBe('');
  await expectHeard(page, a, aData);
  expect(await play(page, b)).toBe('');
  await expectHeard(page, b, bData);
  await stop(page);
});

test('metadata that comes late: until then no take is named, after it the right one plays', async ({ page }) => {
  const { b, bData } = await playingA(page);
  await lateSound(page, 1500);
  await start(page, b);
  await expect.poll(() => page.evaluate(() => (window as any).__element.readyState)).toBe(0);   // the sound of A is out
  const now = await state(page);
  expect({ take: now.take, loading: now.loading, time: now.time, duration: now.duration }).toEqual({ take: null, loading: b, time: 0, duration: 0 });
  await expect.poll(async () => (await state(page)).playing).toBe(true);
  await expectHeard(page, b, bData);
  await stop(page);
});

test('metadata that never comes: after the limit nothing is named, and both takes can be played', async ({ page }) => {
  const { a, b, aData, bData } = await playingA(page);
  await lateSound(page, 0);
  expect(await play(page, b)).toContain('took too long');
  await expectQuiet(page, null);
  expect(await play(page, b)).toBe('');
  await expectHeard(page, b, bData);
  expect(await play(page, a)).toBe('');
  await expectHeard(page, a, aData);
  await stop(page);
});

for (const where of ['the download', 'the metadata'] as const) {
  const slow = (page: Page, data: string) => (where === 'the download' ? answers(page, `/api/data/${data}`, [{ wait: 1000 }]) : lateSound(page, 1000));

  test(`another take ends a load that waits for ${where}`, async ({ page }) => {
    const { a, b, aData, bData } = await playingA(page);
    await slow(page, bData);
    await start(page, b);
    await page.waitForTimeout(400);
    expect(await play(page, a)).toBe('');
    await page.waitForTimeout(1200);
    await expectHeard(page, a, aData);
    await stop(page);
  });

  test(`Stop ends a load that waits for ${where}`, async ({ page }) => {
    const { b, bData } = await playingA(page);
    await slow(page, bData);
    await start(page, b);
    await page.waitForTimeout(400);
    await stop(page);
    await expectQuiet(page, null);
    await page.waitForTimeout(1200);
    await expectQuiet(page, null);
    expect(await play(page, b)).toBe('');
    await expectHeard(page, b, bData);
    await stop(page);
  });
}

test('a file of the project ends the load of a take, and is what is heard and named', async ({ page }) => {
  const { b, bData } = await playingA(page);
  await answers(page, `/api/data/${bData}`, [{ wait: 1000 }]);
  await start(page, b);
  await page.waitForTimeout(400);
  await page.evaluate(async (path) => (await import('/app/player.js' as string)).playProjectFile(path), FILE);
  const now = await state(page);
  expect({ take: now.take, source: now.source }).toEqual({ take: null, source: FILE });
  expect(await heard(page)).toBe(await hashOf(page, `/api/project/audio?path=${encodeURIComponent(FILE)}`));
  await page.waitForTimeout(1200);
  expect((await state(page)).source).toBe(FILE);
  await stop(page);
});

test('a file of the project that is still read is not named as the sound, ends with Stop, and a failed one leaves nothing behind', async ({ page }) => {
  const { b, bData } = await playingA(page);
  await answers(page, '/api/project/audio?*', [{ wait: 1000 }, { fail: true }]);
  const file = () => page.evaluate(async (path) => {
    try { await (await import('/app/player.js' as string)).playProjectFile(path); return ''; } catch (e) { return String((e as Error).message); }
  }, FILE);
  const first = file();
  await expect.poll(async () => (await state(page)).loading).toBe(FILE);
  expect((await state(page)).source).toBeNull();
  await stop(page);
  expect(await first).toBe('');
  await page.waitForTimeout(1200);
  await expectQuiet(page, null);
  expect(await file()).toContain('could not be played');
  await expectQuiet(page, null);
  expect(await play(page, b)).toBe('');
  await expectHeard(page, b, bData);
  await stop(page);
});

test('a take ends the read of a file of the project, and nothing is left on its way', async ({ page }) => {
  const { b, bData } = await playingA(page);
  await answers(page, '/api/project/audio?*', [{ wait: 1000 }]);
  await page.evaluate(async (path) => { void (await import('/app/player.js' as string)).playProjectFile(path); }, FILE);
  await expect.poll(async () => (await state(page)).loading).toBe(FILE);
  expect(await play(page, b)).toBe('');
  await page.waitForTimeout(1200);
  await expectHeard(page, b, bData);
  await stop(page);
});

test('A, B, A and B quickly, B once slow and once failing: what is named is what is in the element', async ({ page }) => {
  const { a, b, aData, bData } = await playingA(page);
  await answers(page, `/api/data/${bData}`, [{ wait: 900 }, { fail: true }]);
  for (const take of [b, a, b]) { await start(page, take); await page.waitForTimeout(120); }
  await expect.poll(async () => (await state(page)).loading).toBeNull();
  await page.waitForTimeout(1000);
  await expectQuiet(page, a, aData);
  expect(await play(page, b)).toBe('');
  await expectHeard(page, b, bData);
  await stop(page);
});

test('a tile of the Project panel that is left while its sound is read stays silent', async ({ page }) => {
  await playingA(page);
  await page.getByRole('button', { name: 'Project', exact: true }).click();
  await page.locator('.project-panel-tree [role=treeitem]', { hasText: 'samples' }).first().click();
  const tile = page.locator('.project-tile').filter({ hasText: 'tone.wav' }).first();
  await tile.hover();
  await answers(page, '/api/project/audio?*', [{ wait: 1000 }]);
  await tile.getByRole('button', { name: 'Play preview' }).click();
  await expect.poll(async () => (await state(page)).loading).toBe(FILE);
  await page.mouse.move(5, 5);
  await page.waitForTimeout(1300);
  await expectQuiet(page, null);
});
