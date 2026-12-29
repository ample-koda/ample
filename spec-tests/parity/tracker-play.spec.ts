import { expect, Page, test } from '@playwright/test';
import {
  at, BAR, becomesRow, fileText, grid, isHeard, keys, listen, loudness, plays, putSong, readWav, record, startWith, tool, trackerServer, wholeRecording,
} from './tracker-support';
import { bandLevels } from '../../web/lib/test/sound-bands.mjs';

// The sound of a tracker in the browser against the build: the preview to the bit, the live chain in level, and an edit or a mute while it plays.
trackerServer();

/** The take that the server built of an output, as a WAV file. */
async function takeOf(page: Page, output = 'mix') {
  const bytes = await page.evaluate(async (role) => {
    const s = await import('/app/store.js' as string), api = await import('/app/api.js' as string);
    if (!s.S.build.takes.t) await s.build();
    const query = role === 'mix' ? '' : `&role=${role}`;
    const got = await fetch(`/api/takes/${encodeURIComponent(s.S.build.takes.t)}/download?format=wav${query}`, { headers: { 'X-Ample-Token': api.getToken() } });
    if (!got.ok) throw new Error(`${got.status} for ${role}`);
    return Array.from(new Uint8Array(await got.arrayBuffer()));
  }, output);
  return readWav(Buffer.from(bytes));
}

/** What the preview of the browser makes of the block t: every output as left and right. */
async function previewOf(page: Page, { rate = 44_100, lead = 0, from = 0, frames, bars, outputs = ['mix'] }:
  { rate?: number; lead?: number; from?: number; frames: number; bars: number; outputs?: string[] }): Promise<Record<string, [number[], number[]]>> {
  return page.evaluate(async (wanted) => {
    const store = await import('/app/store.js' as string), source = await import('/app/tracker-source.js' as string);
    const { renderTrackerBlock } = await import('/lib/clientside-tracker.mjs' as string);
    const block = store.flat().nodes.find((n: any) => n.id === 't'), state = await source.trackerState(block, block.params, { rate: wanted.rate, bars: wanted.bars });
    const made = await renderTrackerBlock(state, { lead: wanted.lead, from: wanted.from, frames: wanted.frames, outputs: wanted.outputs });
    return Object.fromEntries(Object.entries(made.outputs).map(([name, sides]) => [name, (sides as Float32Array[]).map((s) => Array.from(s))]));
  }, { rate, lead, from, frames, bars, outputs }) as any;
}

/** The first place where a preview differs from a take; -1 when it is the same to the bit. */
function firstDifference(made: [number[], number[]], take: ReturnType<typeof readWav>, from = 0) {
  for (let f = 0; f < made[0].length; f++) for (const side of [0, 1]) if (made[side][f] !== take.at(from + f, take.channels === 1 ? 0 : side)) return f;
  return -1;
}

test('X-01 KJ-05 the preview is the build to the bit', async ({ page }) => {
  await startWith(page, 'two', { open: false });
  const take = await takeOf(page), { mix } = await previewOf(page, { frames: 2 * BAR, bars: 2 });
  expect([take.rate, take.channels]).toEqual([44_100, 2]);
  expect(take.frames).toBeGreaterThanOrEqual(2 * BAR);
  expect(Math.max(...mix[0].slice(0, BAR).map(Math.abs))).toBeGreaterThan(0.01);
  expect(firstDifference(mix, take)).toBe(-1);
});

test('X-02 so are lanes, a curve on the gain, a placement that begins again, and a range', async ({ page }) => {
  test.setTimeout(240_000);   // every sample goes over to the test: 84 s on a quiet machine, 2 minutes on a busy one
  // a take holds the lanes that something plays, so each lane goes to a block here
  const more = 'volume first {\n  from t.lane1 -> audio\n}\n\nvolume second {\n  from t.lane2 -> audio\n}';
  await startWith(page, 'two', { open: false, place: 'at 1 for 4 ', body: 'lanes lane1=1 lane2=2+3\ngain auto(1:0, 2:-12, 4:3)\nend loop', more });
  const outputs = ['mix', 'lane1', 'lane2'], made = await previewOf(page, { frames: 4 * BAR, bars: 4, outputs });
  for (const output of outputs) expect(firstDifference(made[output], await takeOf(page, output)), output).toBe(-1);
  // a range is the same bars of the whole
  const range = await previewOf(page, { from: BAR + 1234, frames: BAR, bars: 4, outputs });
  for (const output of outputs) {
    for (const side of [0, 1]) for (let f = 0; f < BAR; f++) if (range[output][side][f] !== made[output][side][BAR + 1234 + f]) throw new Error(`${output} differs at frame ${f}`);
  }
});

test('X-02 a placement that begins again and one that goes on', async ({ page }) => {
  test.setTimeout(150_000);
  for (const placements of ['restart', 'continue']) {
    const file = await startWith(page, 'two', { open: false });
    await putSong(['composition "host" { ample 4  tempo 125  master-seed 1 }', '', `tracker t at 1 for 1, 3 for 1 {`, `  file "${file}"`, `  placements ${placements}`, '}', '',
      'master out {', '  from t.audio -> audio', '}', ''].join('\n'));
    await page.reload();
    await page.waitForSelector('body[data-ready="1"]');
    const { mix } = await previewOf(page, { frames: 3 * BAR, bars: 3 }), take = await takeOf(page);
    expect(firstDifference(mix, take), placements).toBe(-1);
    // between the two placements there is silence
    expect(Math.max(...mix[0].slice(BAR + 100, 2 * BAR - 100).map(Math.abs))).toBe(0);
  }
});

const BANDS = [[60, 250], [250, 1000], [1000, 4000], [4000, 12_000]];

/** Records so many seconds of what the page plays, by the clock of the sound. missing: the blocks that did not reach the recorder; then the recording says nothing. */
async function recordPage(page: Page, seconds: number) {
  return page.evaluate(async (duration) => {
    const { liveAudioContext } = await import('/app/live-play.js' as string), { playbackOutput } = await import('/app/playback-volume.js' as string);
    const context = liveAudioContext(), w = window as any;
    if (!w.tkRecorder) {
      const code = `registerProcessor('tk-recorder', class extends AudioWorkletProcessor {
        process(inputs) { const [side] = inputs[0]; if (side) this.port.postMessage({ at: currentFrame, side: side.slice() }); return true; } });`;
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
    return { sound: sound.slice(0, wanted), rate: context.sampleRate, missing: (parts.at(-1).at - parts[0].at) / 128 + 1 - parts.length };
  }, seconds);
}

/** Plays the block soft, that hears the tracker, in the live chain of a page at 48,000 Hz, and records one time round its loop. */
async function liveLoop(page: Page, body = '') {
  await page.addInitScript(() => {
    const Real = window.AudioContext;
    window.AudioContext = class extends Real { constructor(options: any = {}) { super({ ...options, sampleRate: 48_000 }); } } as any;
  });
  await startWith(page, 'two', { open: false, body, more: 'volume soft {\n  from t.audio -> audio\n  gain 0 dB\n}' });
  expect(await page.evaluate(async () => (await import('/app/live-chain.js' as string)).startChain('soft'))).toBe(true);
  await expect.poll(() => page.evaluate(async () => (await import('/app/live-chain.js' as string)).chainLevels('soft')?.left ?? 0), { timeout: 20_000 }).toBeGreaterThan(0.005);
  const loop: number = await page.evaluate(async () => (await import('/app/live-chain.js' as string)).chainState().loop);
  const heard = await wholeRecording(() => recordPage(page, loop));
  expect([heard.rate, heard.missing]).toEqual([48_000, 0]);
  await page.evaluate(async () => (await import('/app/live-chain.js' as string)).stopChain());
  return { live: bandLevels(heard.sound, 48_000, BANDS), loop };
}

test('X-03 @audio the live chain at 48,000 Hz has the level of the build in every band', async ({ page }) => {
  test.setTimeout(90_000);
  // With eight points a sample sounds the same at every rate. An IT song asks for two, and these take the highs down where a sample is not read at its own rate, in every
  // player: tracker-run.test.mjs holds how much, and the test below holds that the live chain adds nothing to it.
  const { live, loop } = await liveLoop(page, 'interpolation sinc8'), take = await takeOf(page);
  // the loop is longer than the two bars of the song: after them it is silent
  const built = bandLevels(Float64Array.from({ length: Math.round(loop * 44_100) }, (_, f) => (f < Math.min(take.frames, 2 * BAR) ? take.at(f, 0) : 0)), 44_100, BANDS);
  BANDS.forEach((band, i) => expect.soft(Math.abs(live[i] - built[i]), band.join('-')).toBeLessThan(0.2));
});

test('X-03 @audio the live chain at 48,000 Hz has the level of the player itself at that rate', async ({ page }) => {
  test.setTimeout(90_000);
  const { live, loop } = await liveLoop(page), { mix } = await previewOf(page, { rate: 48_000, frames: Math.round(loop * 48_000), bars: Math.round(loop * 44_100 / BAR) });
  const own = bandLevels(mix[0], 48_000, BANDS);
  BANDS.forEach((band, i) => expect.soft(Math.abs(live[i] - own[i]), band.join('-')).toBeLessThan(0.05));
});

/** The loudest level of a block of the live chain in so many milliseconds: a pluck is over between two looks of a poll. */
const loudest = (page: Page, block: string, time = 1200) => page.evaluate(async ([name, wait]) => {
  const { chainLevels } = await import('/app/live-chain.js' as string), until = performance.now() + Number(wait);
  let most = 0;
  while (performance.now() < until) {
    most = Math.max(most, chainLevels(name)?.left ?? 0);
    await new Promise((r) => setTimeout(r, 8));
  }
  return most;
}, [block, time]);

test('X-04 @audio lanes go through effects of their own, each at its own output', async ({ page }) => {
  // eight bars, the loop of the chain: with the two bars of the fixture it would be silent most of the time
  const change = (text: string) => text.replace('{ 0 1 }', '{ 0 1 0 1 0 1 0 1 }');
  await startWith(page, 'two', { change, open: false, body: 'lanes lane1=1 lane2=2', more: [
    'volume first {', '  from t.lane1 -> audio', '  gain 0 dB', '}', '', 'volume second {', '  from t.lane2 -> audio', '  gain 0 dB', '}', '',
    'mixer both {', '  from first.audio -> audio1', '  from second.audio -> audio2', '}',
  ].join('\n') });
  await listen(page);
  expect(await page.evaluate(async () => (await import('/app/live-chain.js' as string)).startChain('both'))).toBe(true);
  for (const id of ['first', 'second', 'both']) {
    await expect.poll(() => loudest(page, id), { timeout: 20_000 }).toBeGreaterThan(0.002);
  }
  // one player for the block, with an output for every lane that is heard
  expect(await page.evaluate(() => (window as any).tkHeard.filter((h: any) => h.node.numberOfOutputs >= 2).length)).toBe(1);
  // the volume of one lane leaves the other alone
  await page.evaluate(async () => (await import('/app/live-chain.js' as string)).chainPreview('first', 'gain', '-60'));
  await expect.poll(() => loudest(page, 'first'), { timeout: 10_000 }).toBeLessThan(0.002);
  expect(await loudest(page, 'second')).toBeGreaterThan(0.002);
});

test('X-05 @audio an edit and a mute while it plays leave no gap, and the song stays where it is', async ({ page }) => {
  // a song of a minute: the fixture is over after 3.84 seconds, and on a slow machine the silence after its end would count as gaps
  const file = await startWith(page, 'two', { change: (text) => text.replace('{ 0 1 }', `{ ${'0 1 '.repeat(16)}}`) });
  await listen(page);
  await record(page);
  if (await tool(page, 'Follow').getAttribute('aria-pressed') === 'true') await tool(page, 'Follow').click();
  await tool(page, 'Play song').click();
  await isHeard(page);
  // the held note of channel 2 sounds all the time, so silence would be a gap
  await page.evaluate(async () => {
    const { view } = (await import('/app/tracker.js' as string)).trackerInfo(), w = window as any, [{ analyser }] = w.tkHeard.slice(-1);
    const wave = new Float32Array(analyser.fftSize);
    w.tkGaps = 0; w.tkPlaces = [];
    const look = () => {
      const now = view.transport.player.heard();
      if (now) w.tkPlaces.push([performance.now(), now.frame / now.rate]);
      analyser.getFloatTimeDomainData(wave);
      let quiet = 0;
      for (const v of wave) { quiet = Math.abs(v) < 1e-5 ? quiet + 1 : 0; if (quiet > 480) { w.tkGaps += 1; break; } }
      w.tkLook = requestAnimationFrame(look);
    };
    look();
  });
  // the player begins with 46 ms ahead and takes more after a piece that came too late, so a busy machine can have a gap in the first moments:
  // the counting begins after a second without one, and from there on every gap is of the edit or the mute
  await expect.poll(() => page.evaluate(async () => {
    const w = window as any, before = w.tkGaps;
    await new Promise((r) => setTimeout(r, 1000));
    return w.tkGaps - before;
  }), { timeout: 15_000 }).toBe(0);
  await page.evaluate(() => { (window as any).tkGaps = 0; });
  await at(page, 15, 4);
  await keys(page, 'z');
  await becomesRow(file, 15, '4 C-4 01');
  await page.waitForTimeout(500);
  await grid(page).focus();
  await keys(page, 'Alt+m');
  await page.waitForTimeout(500);
  const { gaps, places } = await page.evaluate(() => { const w = window as any; cancelAnimationFrame(w.tkLook); return { gaps: w.tkGaps, places: w.tkPlaces as [number, number][] }; });
  await plays(page);   // else the silence after the end was looked at
  expect(gaps).toBe(0);
  // the place runs on with the clock of the sound: never back (but for the loop), never a jump
  for (let i = 1; i < places.length; i++) {
    const by = places[i][1] - places[i - 1][1], time = (places[i][0] - places[i - 1][0]) / 1000;
    if (by < -1) continue;   // the song began again
    expect(by).toBeGreaterThanOrEqual(-0.03);
    expect(by).toBeLessThan(time + 0.1);
  }
  await tool(page, 'Stop').click();
  await plays(page, false);
  expect(await fileText(file)).toContain('4 C-4 01');
});

test('X-07 a module with a plugin plays its built sound, and says why', async ({ page }) => {
  test.setTimeout(120_000);   // the preview waits for the build, and the limit of the test has to be longer than that wait
  // the plugin is on no machine: without this word the build refuses the block (AMP5812), and there is no built sound to play
  await startWith(page, 'plug', { open: false, body: 'missing silent' });
  await page.click('#btn-play-options');
  await page.getByRole('menuitem', { name: /Play preview/ }).click();
  await expect.poll(async () => page.evaluate(() => (window as any).AMPLE_PLAYER.state().playing), { timeout: 60_000 }).toBe(true);
  await expect(page.locator('#toast')).toContainText('it has plugins, which a browser cannot play');
  await page.click('#btn-stop');
});

test('X-10 @audio the row that lights up is the row that is heard, also after a seek and in a loop', async ({ page }) => {
  await startWith(page);
  await listen(page);
  if (await tool(page, 'Follow').getAttribute('aria-pressed') !== 'true') await tool(page, 'Follow').click();
  const wrong = (start: string) => page.evaluate(async (button) => {
    const { view } = (await import('/app/tracker.js' as string)).trackerInfo(), { rowIndexAt } = await import('/lib/tracker-host/follow.mjs' as string);
    const far: string[] = [], root = view.element as HTMLElement;
    (root.querySelector(`button[aria-label="${button}"]`) as HTMLElement).click();
    let looked = 0;
    const until = performance.now() + 2500;
    while (performance.now() < until) {
      await new Promise((r) => requestAnimationFrame(r));
      const heard = view.transport.player?.heard(), shown = view.controller.grid;
      if (!heard) continue;
      const index = rowIndexAt(heard.rows, heard.frame), near = [index - 1, index, index + 1].map((i) => heard.rows[i]).filter(Boolean);
      looked += 1;
      const lit = near.some((r: any) => r.row === shown.row && (heard.pattern >= 0 || r.pattern === shown.pattern));
      if (!lit) far.push(`${shown.pattern}:${shown.row} at row ${heard.rows[index]?.row}`);
    }
    return { far: far.slice(3), looked };   // the first frames after a start may still stand on the row of before
  }, start);
  const isRight = async (start: string) => {
    const { far, looked } = await wrong(start);
    expect(looked, start).toBeGreaterThan(20);   // it plays, and the page knows
    expect(far, start).toEqual([]);
  };
  await isRight('Play song');
  await at(page, 8);
  // a hand that moves the cursor while it plays takes Follow off; whether the song still played then is a matter of speed
  await expect(async () => {
    if (await tool(page, 'Follow').getAttribute('aria-pressed') !== 'true') await tool(page, 'Follow').click();
    expect(await tool(page, 'Follow').getAttribute('aria-pressed')).toBe('true');
  }).toPass();
  await isRight('Play from here');
  await isRight('Play pattern');   // a pattern alone goes round
  await tool(page, 'Stop').click();
  await expect.poll(() => loudness(page), { timeout: 10_000 }).toBeLessThan(0.0005);
});
