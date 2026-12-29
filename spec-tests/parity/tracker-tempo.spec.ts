import fs from 'node:fs';
import path from 'node:path';
import { expect, Page, test } from '@playwright/test';
import { bottomTab, ownServer } from '../../web/tests/support';
import { newFolder, putSong, readWav, startSong, trackerServer, wholeRecording } from './tracker-support';
import { tempoSongs } from '../../web/lib/test/tracker-tempo-songs.mjs';

// A tracker in a song with a tempo change, a ramp and bars of 7/8 (plan/tracker/LIVE-TEMPO.md, 5b): what the page plays is the take that the build makes of the same song,
// to the bit where the page makes the sound in one go, and in the live chain sample for sample as it leaves for the speakers.
trackerServer();

/** The take that the server built of t, as a WAV file. */
async function takeOf(page: Page) {
  return Buffer.from(await page.evaluate(async () => {
    const s = await import('/app/store.js' as string), api = await import('/app/api.js' as string);
    if (!s.S.build.takes.t) await s.build();
    const got = await fetch(`/api/takes/${encodeURIComponent(s.S.build.takes.t)}/download?format=wav`, { headers: { 'X-Ample-Token': api.getToken() } });
    if (!got.ok) throw new Error(`${got.status} for t: ${await got.text()}`);
    const bytes = new Uint8Array(await got.arrayBuffer());   // as text: a list of millions of numbers takes a page many seconds
    let all = '';
    for (let at = 0; at < bytes.length; at += 32_768) all += String.fromCharCode(...bytes.subarray(at, at + 32_768));
    return btoa(all);
  }), 'base64');
}

/** The notes in the take that the server built of t: no route gives them, so they are read where the project keeps them. */
async function notesInTake(page: Page) {
  const id: string = await page.evaluate(async () => {
    const s = await import('/app/store.js' as string), api = await import('/app/api.js' as string);
    if (!s.S.build.takes.t) await s.build();
    return (await api.api.get(`/api/takes/${encodeURIComponent(s.S.build.takes.t)}`)).take.data.find((d: any) => d.role === 'notes').dataId;
  });
  const hash = id.slice(id.lastIndexOf(':') + 1), store = path.join(ownServer()!.folder, '.ample');
  const file = (fs.readdirSync(store, { recursive: true }) as string[]).find((f) => f.replace(/[\\/]/g, '').includes(hash) && fs.statSync(path.join(store, f)).isFile());
  expect(file, `${id} in the store of the project`).toBeTruthy();
  return JSON.parse(fs.readFileSync(path.join(store, file!), 'utf8'));
}

async function open(page: Page, song: string, first: boolean) {
  if (first) { await startSong(page, song); return; }
  await putSong(song);
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(song);
}

/** The live chain's own plan and its render of the tracker, for a block that works on its sound: how it plays it, and the left and right side of the window. */
const rendered = async (page: Page) => {
  const { sides, ...rest } = await page.evaluate(async () => {
    const store = await import('/app/store.js' as string), { planChain } = await import('/lib/live-chain-model.mjs' as string);
    const local = await import('/app/live-local.js' as string), { songChanges } = await import('/app/song-time.js' as string);
    const { SongClock } = await import('/lib/song-clock.mjs' as string);
    const text = (c: Float32Array) => {
      const bytes = new Uint8Array(c.buffer, c.byteOffset, c.byteLength);
      let all = '';
      for (let at = 0; at < bytes.length; at += 32_768) all += String.fromCharCode(...bytes.subarray(at, at + 32_768));
      return btoa(all);
    };
    const flat = store.flat(), plan = planChain({ nodes: flat.nodes, links: flat.links, target: 'soft', takeOf: () => 'built', songVersion: 4, mapped: songChanges() });
    const item = plan.items.find((i: any) => i.base === 't' || i.id === 't');
    if (item.kind !== 'local') return { kind: item.kind, from: 0, sides: ['', ''] };
    const paramsOf = (id: string) => flat.nodes.find((n: any) => n.id === id.split(':')[0]).params;
    const made = await local.renderLocal(item, { paramsOf, inputs: new Map(), context: null, signal: new AbortController().signal });
    const origin = Math.min(...flat.nodes.find((n: any) => n.id === 't').parts.map((p: any) => p.at));
    return { kind: item.kind, from: SongClock.of(store.S.doc.project, 44_100).barStart(origin), sides: made.channels.map(text) };
  }) as { kind: string; from: number; sides: string[] };
  return { ...rest, sides: sides.map((side) => new Float32Array(Uint8Array.from(Buffer.from(side, 'base64')).buffer)) };
};

const loudest = (sound: Float32Array) => sound.reduce((most, v) => Math.max(most, Math.abs(v)), 0);

test('the page plays the take of the build, from bar 1 and from the middle, with placements that begin again, curves and notes', async ({ page }) => {
  test.setTimeout(240_000);
  const songs = tempoSongs(newFolder('two', 'seven'), false);
  for (const [i, { name, song }] of songs.entries()) {
    await open(page, song, i === 0);
    const { kind, from, sides } = await rendered(page), take = readWav(await takeOf(page));
    expect(kind, name).toBe('local');
    expect([take.rate, take.channels], name).toEqual([44_100, 2]);
    // the window has the bars of the song, the take those of the block
    expect(sides[0].length, name).toBeGreaterThanOrEqual(from + take.frames - 1);
    let wrong = -1;
    for (let f = 0; f < take.frames && wrong < 0 && from + f < sides[0].length; f++) if (sides[0][from + f] !== take.at(f, 0) || sides[1][from + f] !== take.at(f, 1)) wrong = f;
    expect(wrong, `${name}: the first frame that differs`).toBe(-1);
    expect(loudest(sides[0].subarray(from, from + 40_000)), name).toBeGreaterThan(0.01);
    expect(loudest(sides[0].subarray(0, from)), `${name}: silent before its first bar`).toBe(0);
  }
});

test('the notes output of the page is that of the build', async ({ page }) => {
  test.setTimeout(120_000);
  const wanted = tempoSongs(newFolder('two', 'seven'), false).filter((s) => ['tempo song', 'placements restart', 'notes of a clip', 'one tempo'].includes(s.name));
  for (const [i, { name, song }] of wanted.entries()) {
    // a take holds the notes when something plays them
    await open(page, song.replace('volume soft {', 'synth lead {\n  from t.notes -> notes\n}\n\nvolume soft {'), i === 0);
    const built = await notesInTake(page);
    const made = await page.evaluate(async () => {
      const store = await import('/app/store.js' as string), source = await import('/app/tracker-source.js' as string);
      const { prepareTracker, preparedNotes } = await import('/lib/tracker-host/prepared.mjs' as string);
      const { TrackerLimitsK } = await import('/lib/tracker/model/limits.mjs' as string), node = store.flat().nodes.find((n: any) => n.id === 't');
      const clip = store.flat().nodes.find((n: any) => n.id === 'c'), { notesOf } = await import('/app/live-local.js' as string);
      const s = await source.trackerState(node, node.params, { rate: 44_100, bars: 1, notes: clip ? await notesOf({ clip: 'c', transforms: [] }, () => ({})) : null });
      return preparedNotes(prepareTracker(s.block, s.loaded, s.clock, s.bars, s.notes, TrackerLimitsK.Server), ['notes'], []).notes;
    });
    expect(built.notes.length, name).toBeGreaterThan(8);
    expect(made, name).toEqual(built);
  }
});

/** Records what leaves for the speakers, by the clock of the sound: the left side from frame at of the context on. */
const recorded = (page: Page, seconds: number) => page.evaluate(async (duration) => {
  const { liveAudioContext } = await import('/app/live-play.js' as string), { playbackOutput } = await import('/app/playback-volume.js' as string);
  const context = liveAudioContext(), w = window as any;
  if (!w.tkRecorder) {
    const code = `registerProcessor('tk-recorder', class extends AudioWorkletProcessor {
      process(inputs) { const [side] = inputs[0]; this.port.postMessage({ at: currentFrame, side: side ? side.slice() : new Float32Array(128) }); return true; } });`;
    await context.audioWorklet.addModule(URL.createObjectURL(new Blob([code], { type: 'application/javascript' })));
    w.tkRecorder = true;
  }
  const node = new AudioWorkletNode(context, 'tk-recorder', { numberOfInputs: 1, numberOfOutputs: 0 }), parts: any[] = [];
  node.port.onmessage = (e) => parts.push(e.data);
  playbackOutput(context).connect(node);
  const wanted = Math.round(duration * context.sampleRate), sound: number[] = [];
  while ((parts.at(-1)?.at ?? 0) - (parts[0]?.at ?? 0) < wanted) await new Promise((r) => setTimeout(r, 50));
  playbackOutput(context).disconnect(node);
  for (const { side } of parts) sound.push(...side);
  return { sound, rate: context.sampleRate, missing: (parts.at(-1).at - parts[0].at) / 128 + 1 - parts.length };
}, seconds);

/** Where a recording of a loop lies in it: the place in the loop of its first frame, at which it is the loop everywhere (its notes sound alike, so all of it counts); else -1. */
function placeIn(sound: number[], loop: number[]) {
  const near = (a: number, b: number) => Math.abs(a - b) < 2e-5, first = sound.findIndex((v) => Math.abs(v) > 0.05);
  for (let at = 0; at < loop.length; at++) {
    const shift = at - first;
    let good = true;
    for (let i = first; i < sound.length && good; i += 7) good = near(sound[i], loop[(((i + shift) % loop.length) + loop.length) % loop.length]);
    if (good) return ((shift % loop.length) + loop.length) % loop.length;
  }
  return -1;
}

for (const name of ['tempo song', 'placements restart', 'one tempo']) {
  test(`@audio the live chain plays the build round its loop, and a loop of bars in the middle: ${name}`, async ({ page }) => {
    test.setTimeout(180_000);
    await page.addInitScript(() => {
      const Real = window.AudioContext;
      window.AudioContext = class extends Real { constructor(options: any = {}) { super({ ...options, sampleRate: 44_100 }); } } as any;
    });
    await startSong(page, tempoSongs(newFolder('two', 'seven'), false).find((s) => s.name === name)!.song);
    const take = readWav(await takeOf(page)), whole = Array.from({ length: take.frames }, (_, f) => take.at(f, 0));
    const chain = (work: string) => page.evaluate((code) => (0, eval)(`(async () => { const chain = await import('/app/live-chain.js'); return ${code}; })()`), work) as Promise<any>;
    expect(await chain("chain.startChain('soft')")).toBeTruthy();
    const state = await chain('chain.chainState()');
    expect(state.items.find((i: any) => i.tpl === 'tracker').kind).toBe('local');
    expect(Math.abs(state.loop * 44_100 - take.frames)).toBeLessThan(1);
    const check = async (loop: number[], seconds: number, what: string) => {
      const heard = await wholeRecording(() => recorded(page, seconds));
      expect([heard.rate, heard.missing], what).toEqual([44_100, 0]);
      const place = placeIn(heard.sound, loop);
      expect(place, `${what}: the recording is found in the loop`).toBeGreaterThanOrEqual(0);
      let most = 0;
      heard.sound.forEach((v, i) => { most = Math.max(most, Math.abs(v - loop[(i + place) % loop.length])); });
      expect(most, what).toBeLessThan(2e-5);
    };
    await expect.poll(async () => (await chain("chain.chainLevels('soft')"))?.left ?? 0, { timeout: 20_000 }).toBeGreaterThan(0.005);
    await check(whole, state.loop + 1, 'the whole song, once round');
    // two bars, in the middle of the song: over the ramp and the first bar of 7/8
    const barNow = async () => Math.floor(await chain("import('/app/song-time.js').then((m) => m.songPlaces().barsAt(chain.chainState().position))"));
    await expect.poll(barNow, { timeout: 30_000, intervals: [100] }).toBe(3);
    await chain('chain.setLoopBars(2)');
    const { region } = await chain('chain.chainState()');
    await page.waitForTimeout(600);   // what was made for the longer loop has been played
    const from = Math.round(region.start * 44_100), length = Math.round(region.length * 44_100);
    await check(whole.slice(from, from + length), region.length * 2, 'two bars from bar 3');
    await chain('chain.stopChain()');
  });
}

test('the Playlist draws the patterns of a tracker on bars of unequal length', async ({ page }) => {
  test.setTimeout(90_000);
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));   // the tab is there only while its setting is on
  await startSong(page, tempoSongs(newFolder('two', 'seven'), false).find((s) => s.name === 'tempo song')!.song);
  await bottomTab(page, 'playlist');
  await page.getByRole('button', { name: 'Open every line to show its chain' }).click();
  // a pattern of seven eighths: bars 1 to 3 have eight of them, the bars from bar 4 on have seven
  const patterns = page.locator('.pl-pattern');
  await expect(patterns).toHaveCount(7);
  const bars = await patterns.evaluateAll((all) => all.map((e) => Number(/from bar ([\d.]+)/.exec(e.getAttribute('aria-label') ?? '')?.[1])));
  expect([bars[0], bars[1], bars[2], bars[4], bars[5], bars[6]]).toEqual([1, 1.88, 2.75, 4.57, 5.57, 6.57]);
});
