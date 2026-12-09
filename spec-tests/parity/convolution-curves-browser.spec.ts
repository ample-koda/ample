import { test, expect, Page } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// Curves step 4d (#2023, review 3): a convolution whose mix and level are curves, in the real Studio page, against the native build of the same song.
// Build and play preview (from bar 1 and from bar 3) and the live chain (whole loop, a loop range in the middle of the song, the curves edited while it
// plays, the effect switched off and on again). The live sound is recorded at the playback output with an AudioWorklet and lined up with the build by the
// loop position of the chain.
// Tolerances, the level (RMS) per 50 ms against the build, every window of the build above -40 dBFS: the build preview (which runs at its own rate, so
// its samples cannot be compared) and the live chain within 0.5 dB (150 ms after a loop wrap and 20 ms around a step of the source left out).

const RATE = 44100, BAR = 2;   // tempo 120: a bar is 2 s
const PREVIEW_DB = 0.5, LIVE_DB = 0.5;
// the range from bar 3 plays the server's preview-quality take of room (22.05 kHz); its response is made unit energy at 44.1 kHz and resampled
// band-limited, so it holds the same limit (plan/findings.md 2026-12-07 "server preview take of a convolution")
const SERVER_PREVIEW_DB = 0.5;

function wav(samples: Int16Array) {
  const bytes = Buffer.alloc(44 + samples.length * 2);
  bytes.write('RIFF', 0); bytes.writeUInt32LE(bytes.length - 8, 4); bytes.write('WAVE', 8); bytes.write('fmt ', 12);
  bytes.writeUInt32LE(16, 16); bytes.writeUInt16LE(1, 20); bytes.writeUInt16LE(1, 22); bytes.writeUInt32LE(RATE, 24);
  bytes.writeUInt32LE(RATE * 2, 28); bytes.writeUInt16LE(2, 32); bytes.writeUInt16LE(16, 34); bytes.write('data', 36); bytes.writeUInt32LE(samples.length * 2, 40);
  samples.forEach((value, i) => bytes.writeInt16LE(value, 44 + i * 2));
  return bytes;
}
// 8 s of a 330 Hz tone whose loudness steps every half second, so the level over time has a shape of its own
const source = () => Int16Array.from({ length: RATE * 8 }, (_, i) => Math.round(Math.sin(2 * Math.PI * 330 * i / RATE) * 9000 * [1, .5, .8, .3][Math.floor(i / (RATE / 2)) % 4]));
// 50 ms of decaying noise (the impulse of the DSP vectors)
const impulse = () => {
  const length = Math.round(RATE / 20), out = new Int16Array(length);
  let seed = 4242;
  for (let i = 0; i < length; i++) { seed = (seed * 1664525 + 1013904223) >>> 0; out[i] = Math.round(((seed / 2 ** 32) * 2 - 1) * 20000 * Math.exp(-6 * i / length)); }
  return out;
};

freshServer({ prepare: (_cli, folder) => { fs.writeFileSync(path.join(folder, 'source.wav'), wav(source())); fs.writeFileSync(path.join(folder, 'ir.wav'), wav(impulse())); } });

const MIX = 'auto(1:20, 3:100, 5:50)', LEVEL = 'auto(1:-12, 3:6, 5:-6)';
const song = (mix = MIX, level = LEVEL, enabled = 'on') => `composition "Convolution curves" { ample 1  tempo 120  master-seed 17 }
import-audio source at 1 for 4 {
  file source.wav
}
convolution room {
  enabled ${enabled}
  file ir.wav
  mix ${mix}
  level ${level}
  from source.audio -> audio
}
master master {
  from room.audio -> audio
}
`;

/** The native take of a block (left channel, 16-bit values), built by the server for the song now in the editor. */
async function nativeTake(page: Page, block: string): Promise<number[]> {
  return page.evaluate(async (name) => {
    const s = await import('/app/store.js'), api = await import('/app/api.js');
    await s.build();
    const take = s.S.build.takes[name];
    const bytes = new Uint8Array(await (await fetch('/api/takes/' + encodeURIComponent(take) + '/download?format=wav', { headers: { 'X-Ample-Token': api.getToken() } })).arrayBuffer());
    const view = new DataView(bytes.buffer), channels = view.getUint16(22, true);
    let at = 12; while (at < bytes.length - 8 && String.fromCharCode(...bytes.slice(at, at + 4)) !== 'data') at += 8 + view.getUint32(at + 4, true);
    const left: number[] = []; for (let i = at + 8; i + 1 < bytes.length; i += 2 * channels) left.push(view.getInt16(i, true));
    return left;
  }, block);
}

const db = (v: number) => 20 * Math.log10(Math.max(v, 1e-9));
const rmsOf = (a: ArrayLike<number>, from: number, to: number) => { let s = 0; for (let i = from; i < to; i++) s += a[i] * a[i]; return Math.sqrt(s / Math.max(1, to - from)); };

/** Level per 50 ms of a candidate against the build, both in 16-bit values, each at its own rate; `skip(seconds)` leaves windows out. */
function levels(candidate: ArrayLike<number>, native: ArrayLike<number>, skip: (seconds: number) => boolean = () => false, candidateRate = RATE, nativeRate = RATE) {
  let worst = 0, windows = 0, where = -1, sum = 0;
  const seconds = Math.min(candidate.length / candidateRate, native.length / nativeRate);
  for (let t = 0; t + 0.05 <= seconds + 1e-9; t += 0.05) {
    if (skip(t) || skip(t + 0.025) || skip(t + 0.0499)) continue;
    const n = db(rmsOf(native, Math.round(t * nativeRate), Math.round((t + 0.05) * nativeRate)) / 32768);
    if (n < -40) continue;
    const c = db(rmsOf(candidate, Math.round(t * candidateRate), Math.round((t + 0.05) * candidateRate)) / 32768);
    const d = Math.abs(c - n);
    windows++; sum += c - n; if (d > worst) { worst = d; where = t; }
  }
  return { worst, windows, where, mean: sum / Math.max(1, windows) };   // mean: the average of (candidate - build) in dB
}
// the source steps its loudness every half second: a window over a step says more about a few ms of timing than about the level, so it is left out
const nearStep = (songSeconds: number) => { const p = ((songSeconds % 0.5) + 0.5) % 0.5; return p < 0.02 || p > 0.48; };
const dump = (name: string, data: unknown) => { if (process.env.REV3_DUMP) fs.writeFileSync(path.join(process.env.REV3_DUMP, name + '.json'), JSON.stringify(data)); };

async function preview(page: Page, range: { firstBar: number; bars: number } | null) {
  await page.evaluate((r) => import('/app/store.js').then((s) => { s.S.range = r; }), range);
  await page.evaluate(() => {
    const w = window as any;
    w.__tapped = null;
    w.__previewTap = (id, _out, audio) => {
      if (id === 'room' && audio?.channels) w.__tapped = { rate: audio.sampleRate, samples: Array.from(audio.channels[0], (v: number) => Math.round(v * 32768)) };
    };
  });
  await page.click('#btn-play-options');
  await page.getByRole('menuitem', { name: /Play preview/ }).click();
  await expect.poll(async () => page.evaluate(() => (window as any).AMPLE_PLAYER.state().playing), { timeout: 30000 }).toBe(true);
  await page.click('#btn-stop');
  const tapped = await page.evaluate(() => (window as any).__tapped);
  expect(tapped, 'the preview made the convolution itself').not.toBeNull();
  return tapped as { rate: number; samples: number[] };
}

test('build and play preview: convolution mix and level curves from bar 1 and from bar 3 give the samples of the build', async ({ page }) => {
  test.setTimeout(180000);
  await openApp(page, { reset: false });
  await page.evaluate((text) => import('/app/store.js').then((s) => s.applyText(text)), song());
  const builds: unknown[] = [];
  page.on('request', (request) => { if (request.url().includes('/api/build') && request.method() === 'POST') builds.push(request.postDataJSON()); });
  const whole = await preview(page, null);
  expect(builds, 'the preview of the whole song built nothing on the server').toHaveLength(0);
  // a range from bar 3: the source sounds before bar 3 and rings into it through the convolution, so the block plays its built take (#2027 range tail rule)
  const middle = await preview(page, { firstBar: 3, bars: 2 });
  expect(builds.map((b: any) => b.only), 'only the convolution is built, for the range').toEqual(['room']);
  await page.evaluate(() => import('/app/store.js').then((s) => { s.S.range = null; }));
  const native = await nativeTake(page, 'room');
  const fromBar3 = native.slice(2 * BAR * RATE);
  dump('preview', { whole, middle, native });
  // the preview runs at its own rate (22.05 kHz), so its samples are not those of the build: the level over time is compared
  const a = levels(whole.samples, native, nearStep, whole.rate), b = levels(middle.samples, fromBar3, (t) => t < 0.1 || nearStep(t), middle.rate);
  console.log('PREVIEW bar 1:', JSON.stringify({ ...a, rate: whole.rate, frames: [whole.samples.length, native.length] }), 'bar 3:', JSON.stringify({ ...b, frames: middle.samples.length }));
  expect(a.windows).toBeGreaterThan(100);
  expect(b.windows).toBeGreaterThan(50);
  expect(a.worst, `bar 1: largest level difference per 50 ms in dB (at ${a.where.toFixed(2)} s)`).toBeLessThanOrEqual(PREVIEW_DB);
  expect(b.worst, `bar 3: largest level difference per 50 ms in dB (at ${b.where.toFixed(2)} s)`).toBeLessThanOrEqual(SERVER_PREVIEW_DB);
});

/** Records the playback output for `seconds`; returns the samples (16-bit values) and the loop position of the chain at the first one. */
async function record(page: Page, seconds: number) {
  return page.evaluate(async (duration) => {
    const { liveAudioContext } = await import('/app/live-play.js'), { playbackOutput } = await import('/app/playback-volume.js'), chain = await import('/app/live-chain.js');
    const context = liveAudioContext(), w = window as any;
    if (!w.__recorderReady) {
      const code = `class Rec extends AudioWorkletProcessor { constructor() { super(); this.on = false; this.port.onmessage = (e) => { this.on = e.data; }; this.buf = []; this.first = -1; }
        process(inputs) { const i = inputs[0]; if (this.on && i.length) { if (this.first < 0) this.first = currentFrame; this.buf.push(i[0].slice());
          if (this.buf.length >= 32) { this.port.postMessage({ first: this.first, chunks: this.buf }); this.buf = []; this.first = -1; } } return true; } }
        registerProcessor('rev3-recorder', Rec);`;
      await context.audioWorklet.addModule(URL.createObjectURL(new Blob([code], { type: 'application/javascript' })));
      w.__recorderReady = true;
    }
    const node = new AudioWorkletNode(context, 'rev3-recorder', { numberOfInputs: 1, numberOfOutputs: 0, channelCount: 2, channelCountMode: 'explicit' });
    playbackOutput(context).connect(node);
    const parts: { first: number; chunks: Float32Array[] }[] = [];
    node.port.onmessage = (e) => parts.push(e.data);
    const state = chain.chainState(), now = context.currentTime;
    node.port.postMessage(true);
    await new Promise((r) => setTimeout(r, duration * 1000));
    node.port.postMessage(false);
    await new Promise((r) => setTimeout(r, 200));
    playbackOutput(context).disconnect(node);
    const first = parts[0].first, samples: number[] = [];
    for (const part of parts) {
      while (first + samples.length < part.first) samples.push(0);   // a gap (should not happen) stays visible as silence
      for (const chunk of part.chunks) for (const v of chunk) samples.push(Math.round(v * 32768));
    }
    // the loop position of the first recorded sample: the chain's position is linear in the audio time (live-chain.js positionIn)
    return { samples, position: state.position + first / context.sampleRate - now, region: state.region, loop: state.loop || null, rate: context.sampleRate };
  }, seconds);
}

/** The build's sound at the loop positions of a recording (whole take or a range of it), lined up to the sample by a small cross-correlation search. */
function lineUp(rec: { samples: number[]; position: number; region: { start: number; length: number } | null; rate: number }, native: number[], loopSeconds: number) {
  const start = rec.region ? rec.region.start : 0, length = rec.region ? rec.region.length : loopSeconds;
  const at = (i: number, shift: number) => {
    const p = rec.position + (i + shift) / rec.rate, q = start + ((((p - start) % length) + length) % length);
    return native[Math.round(q * RATE)] ?? 0;
  };
  // first on the loudness envelope (the steps of the source make it unique), then on the samples within half a period of the tone
  const span = Math.round(rec.rate * 2), env = (get: (i: number) => number, i: number) => { let e = 0; for (let k = i; k < i + 96; k += 4) e += Math.abs(get(k)); return e; };
  const own = Array.from({ length: span / 48 }, (_, j) => env((k) => rec.samples[k] ?? 0, 2000 + j * 48));
  let coarse = 0, coarseScore = -Infinity;
  for (let shift = -4800; shift <= 4800; shift += 16) {
    let score = 0;
    for (let j = 0; j < own.length; j++) score -= Math.abs(own[j] - env((k) => at(k, shift), 2000 + j * 48));
    if (score > coarseScore) { coarseScore = score; coarse = shift; }
  }
  let best = coarse, bestScore = -Infinity;
  for (let shift = coarse - 80; shift <= coarse + 80; shift++) {
    let score = 0;
    for (let i = 2000; i < 2000 + rec.rate / 2; i += 3) score += rec.samples[i] * at(i, shift);
    if (score > bestScore) { bestScore = score; best = shift; }
  }
  const expected = rec.samples.map((_, i) => at(i, best));
  // the samples just after a wrap of the loop (where the build has the tail of the end, the chain the start again)
  const wraps = rec.samples.map((_, i) => { const p = rec.position + (i + best) / rec.rate; return (((p - start) % length) + length) % length; });
  const nearWrap = (i: number) => { const w = wraps[Math.min(i, wraps.length - 1)]; return w < 0.15 || nearStep(start + w); };
  return { expected, shift: best, nearWrap };
}

test('@audio live chain: convolution mix and level curves follow the build over the loop, a loop range, an edit while playing and a switch off and on', async ({ page }) => {
  test.setTimeout(300000);
  await openApp(page, { reset: false });
  await page.evaluate((text) => import('/app/store.js').then((s) => s.applyText(text)), song());
  const native = await nativeTake(page, 'room'), dry = await nativeTake(page, 'source');
  const edited = song('auto(1:100, 5:0)', 'auto(1:6, 5:-18)');
  await page.evaluate((text) => import('/app/store.js').then((s) => s.applyText(text)), edited);
  const nativeEdited = await nativeTake(page, 'room');
  await page.evaluate((text) => import('/app/store.js').then((s) => s.applyText(text)), song());
  await page.evaluate(() => import('/app/store.js').then((s) => s.build()));
  const started = await page.evaluate(() => import('/app/live-chain.js').then((m) => { m.setLoopBars(0); return m.startChain('room'); }));
  expect(started).toBe(true);
  await expect.poll(() => page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainLevels('room')?.left ?? 0)), { timeout: 10000 }).toBeGreaterThan(0.005);
  const results: Record<string, unknown> = {};
  const check = (name: string, rec: Awaited<ReturnType<typeof record>>, reference: number[]) => {
    const { expected, shift, nearWrap } = lineUp(rec, reference, 8);
    const r = levels(rec.samples, expected, (t) => nearWrap(Math.round(t * rec.rate)), rec.rate, rec.rate);
    dump('live-' + name.replace(/\W+/g, '-'), { rec, expected, shift, native: reference });
    results[name] = { ...r, shift, position: rec.position, region: rec.region, seconds: rec.samples.length / rec.rate };
    console.log('LIVE', name, JSON.stringify(results[name]));
    return r;
  };

  // 1. the whole loop, from wherever the chain is (it started at bar 1)
  const whole = check('whole loop', await record(page, 9), native);
  // 2. a loop range of one bar in the middle of the song (bar 3: the mix curve at 100 %, the level at +6 dB)
  await page.evaluate(async () => {
    const m = await import('/app/live-chain.js');
    while (Math.floor(m.chainState().position / 2) !== 2) await new Promise((r) => setTimeout(r, 20));
    m.setLoopBars(1);
  });
  const region = await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainState().region));
  expect(region?.start).toBeCloseTo(4, 3);
  const looped = check('loop range bar 3', await record(page, 4.5), native);
  await page.evaluate(() => import('/app/live-chain.js').then((m) => m.setLoopBars(0)));
  // 3. the curves edited while it plays (written to the song, as the editor does): the chain keeps playing and follows the new curves
  await page.evaluate(() => import('/app/store.js').then((s) => s.edit([
    { type: 'setParameter', block: 'room', name: 'mix', value: 'auto(1:100, 5:0)' }, { type: 'setParameter', block: 'room', name: 'level', value: 'auto(1:6, 5:-18)' },
  ])));
  await page.waitForTimeout(500);
  expect(await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainActive())), 'the chain kept playing through the edit').toBe(true);
  const afterEdit = check('after the edit', await record(page, 9), nativeEdited);
  // 4. switched off (the dry sound) and on again (the curves in step with the loop again)
  await page.evaluate(() => import('/app/store.js').then((s) => s.edit([{ type: 'setParameter', block: 'room', name: 'enabled', value: 'off' }])));
  await page.waitForTimeout(500);
  const off = check('switched off', await record(page, 3), dry);
  await page.evaluate(() => import('/app/store.js').then((s) => s.edit([{ type: 'setParameter', block: 'room', name: 'enabled', value: 'on' }])));
  await page.waitForTimeout(500);
  const on = check('switched on again', await record(page, 9), nativeEdited);
  expect(await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainActive()))).toBe(true);
  await page.evaluate(() => import('/app/live-chain.js').then((m) => m.stopChain()));

  for (const [name, r] of Object.entries({ whole, looped, afterEdit, off, on })) {
    expect(r.windows, `${name}: windows compared`).toBeGreaterThan(40);
    expect(r.worst, `${name}: largest level difference per 50 ms against the build, in dB (at ${r.where.toFixed(2)} s of the recording)`).toBeLessThanOrEqual(LIVE_DB);
  }
});

// The sound of the chain as one buffer (a lane of the Performance workspace, and the input of a buffer block after the convolution): rendered offline
// without the loop clock of a playing chain.
test('@audio chain clip buffer: a convolution with mix and level curves follows the build', async ({ page }) => {
  test.setTimeout(180000);
  await openApp(page, { reset: false });
  await page.evaluate((text) => import('/app/store.js').then((s) => s.applyText(text)), song());
  const native = await nativeTake(page, 'room');
  const clip = await page.evaluate(async () => {
    const buffer = await (await import('/app/live-chain.js')).chainClipBuffer('room');
    return { rate: buffer.sampleRate, samples: Array.from(buffer.getChannelData(0), (v: number) => Math.round(v * 32768)) };
  });
  dump('clip', { clip, native });
  const r = levels(clip.samples, native, (t) => t < 0.15 || nearStep(t), clip.rate);
  console.log('CLIP', JSON.stringify({ ...r, rate: clip.rate, frames: [clip.samples.length, native.length] }));
  expect(r.windows).toBeGreaterThan(100);
  expect(r.worst, `largest level difference per 50 ms against the build, in dB (at ${r.where.toFixed(2)} s)`).toBeLessThanOrEqual(LIVE_DB);
});

// The same block with fixed values (no curve): what the preview and the live chain give without curves, so a difference of the curves stands apart.
test('@audio fixed mix and level baseline: build preview and live chain against the build', async ({ page }) => {
  test.setTimeout(240000);
  const results: Record<string, unknown> = {};
  for (const [mix, level] of [['100', '0'], ['40', '-3']]) {
    await openApp(page, { reset: false });
    await page.evaluate((text) => import('/app/store.js').then((s) => s.applyText(text)), song(mix, level));
    const local = await preview(page, null);
    const native = await nativeTake(page, 'room');
    const p = levels(local.samples, native, nearStep, local.rate);
    const started = await page.evaluate(() => import('/app/live-chain.js').then((m) => { m.setLoopBars(0); return m.startChain('room'); }));
    expect(started).toBe(true);
    await expect.poll(() => page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainLevels('room')?.left ?? 0)), { timeout: 10000 }).toBeGreaterThan(0.005);
    const rec = await record(page, 9);
    await page.evaluate(() => import('/app/live-chain.js').then((m) => m.stopChain()));
    const { expected, nearWrap } = lineUp(rec, native, 8);
    const l = levels(rec.samples, expected, (t) => nearWrap(Math.round(t * rec.rate)), rec.rate, rec.rate);
    results[`mix ${mix} level ${level}`] = { preview: p, live: l };
    console.log('BASE', `mix ${mix} level ${level}`, JSON.stringify({ preview: p, live: l }));
  }
  for (const [name, r] of Object.entries(results) as [string, { preview: { worst: number }; live: { worst: number } }][]) {
    expect(r.preview.worst, `${name}: build preview, largest level difference per 50 ms in dB`).toBeLessThanOrEqual(PREVIEW_DB);
    expect(r.live.worst, `${name}: live chain, largest level difference per 50 ms in dB`).toBeLessThanOrEqual(LIVE_DB);
  }
});
