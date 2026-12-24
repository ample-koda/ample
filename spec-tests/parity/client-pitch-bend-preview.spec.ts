import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';
import { PREVIEW_RATE } from '../../web/lib/preview-rate.mjs';

// A pitch whose semitones follow a curve (auto(...), lfo, or a curve control connected to it) is made in the client preview as the server makes it. The pitch of the
// preview output is compared per quarter second (zero crossings of a tone) with the take the server builds afterwards.

function sourceWav() {
  const frames = 44100 * 4, data = Buffer.alloc(frames * 2), wav = Buffer.alloc(44 + data.length);
  wav.write('RIFF', 0); wav.writeUInt32LE(wav.length - 8, 4); wav.write('WAVE', 8); wav.write('fmt ', 12);
  wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20); wav.writeUInt16LE(1, 22); wav.writeUInt32LE(44100, 24);
  wav.writeUInt32LE(88200, 28); wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34); wav.write('data', 36); wav.writeUInt32LE(data.length, 40);
  for (let frame = 0; frame < frames; frame++) data.writeInt16LE(Math.round(Math.sin(frame * Math.PI / 32) * 6000), frame * 2);
  data.copy(wav, 44);
  return wav;
}

freshServer({ prepare: (_cli, folder) => fs.writeFileSync(path.join(folder, 'source.wav'), sourceWav()) });

const head = `composition "Pitch bend" { ample 1  tempo 120  master-seed 17 }
import-audio source at 1 for 2 {
  file source.wav
}
`;
const tail = `master master {
  from bend.audio -> audio
}
`;

/** Plays the preview and then builds. `asked` is what the preview asks the server for: nothing, when it makes the block itself. */
async function previewThenBuild(page, song: string, block: string, asked: { intent: string, only: string }[] = []) {
  await openApp(page, { reset: false });
  await page.evaluate((text) => import('/app/store.js').then((s) => s.applyText(text)), song);
  await page.evaluate((name) => { (window as any).__tapped = null; (window as any).__previewTap = (id, _out, audio) => { if (id === name && audio?.channels) (window as any).__tapped = { rate: audio.sampleRate, left: Array.from(audio.channels[0]) }; }; }, block);
  const builds: unknown[] = [], takes: string[] = [];
  page.on('request', (request) => { if (request.url().includes('/api/build') && request.method() === 'POST') builds.push(request.postDataJSON()); });
  page.on('request', (request) => { if (/\/api\/takes\/.+\/download/.test(request.url())) takes.push(request.url()); });
  await page.click('#btn-play-options');
  await page.getByRole('menuitem', { name: /Play preview/ }).click();
  await expect.poll(async () => page.evaluate(() => (window as any).AMPLE_PLAYER.state().playing), { timeout: 30000 }).toBe(true);
  await page.click('#btn-stop');
  expect(builds, 'what the preview asked the server to build').toHaveLength(asked.length);
  asked.forEach((request, i) => expect(builds[i], 'the take that the preview plays').toMatchObject(request));
  const local = await page.evaluate(() => (window as any).__tapped);
  const fetched = [...takes];
  expect(local, 'the preview tap saw the block').not.toBeNull();
  // the build of the server, and its take of the same block (16-bit samples)
  const { server, built } = await page.evaluate(async ({ name, rate }) => {
    const s = await import('/app/store.js'), api = await import('/app/api.js');
    await s.build();
    const take = s.S.build.takes[name];
    const bytes = new Uint8Array(await (await fetch('/api/takes/' + encodeURIComponent(take) + '/download?format=wav', { headers: { 'X-Ample-Token': api.getToken() } })).arrayBuffer());
    const view = new DataView(bytes.buffer), channels = view.getUint16(22, true);
    let at = 12; while (at < bytes.length - 8 && String.fromCharCode(...bytes.slice(at, at + 4)) !== 'data') at += 8 + view.getUint32(at + 4, true);
    const left: number[] = []; for (let i = at + 8; i + 1 < bytes.length; i += 2 * channels) left.push(view.getInt16(i, true));
    const decoded = await new OfflineAudioContext(1, 1, rate).decodeAudioData(bytes.buffer);   // and as a browser plays it at the rate of the output
    return { server: left, built: Array.from(decoded.getChannelData(0)) };
  }, { name: block, rate: local.rate });
  // the take that the preview itself fetched, as the browser decodes it at the rate of the output
  const asPlayed = fetched.length === 0 ? null : await page.evaluate(async ({ url, rate }) => {
    const api = await import('/app/api.js');
    const bytes = await (await fetch(url, { headers: { 'X-Ample-Token': api.getToken() } })).arrayBuffer();
    const own = new DataView(bytes).getUint32(24, true);   // the rate in the head of the WAV
    return { rate: own, left: Array.from((await new OfflineAudioContext(1, 1, rate).decodeAudioData(bytes)).getChannelData(0)) };
  }, { url: fetched[0], rate: local.rate });
  return { local: local.left.map((v: number) => Math.round(v * 32768)), exact: local.left as number[], rate: local.rate, server, built, asPlayed };
}

/** The frequency of a tone per quarter second from its zero crossings (rising ones), in Hz. */
function frequencies(samples: number[], rate: number) {
  const out: number[] = [];
  for (let t0 = 0; t0 + 0.25 <= samples.length / rate; t0 += 0.25) {
    let crossings = 0;
    const from = Math.round(t0 * rate), to = Math.round((t0 + 0.25) * rate);
    for (let i = from + 1; i < to; i++) if (samples[i - 1] < 0 && samples[i] >= 0) crossings++;
    out.push(crossings / 0.25);
  }
  return out;
}

async function compare(page, song: string) {
  const { local, rate, server } = await previewThenBuild(page, song, 'bend');
  const a = frequencies(local, rate), b = frequencies(server, 44100);
  const windows = Math.min(a.length, b.length);
  let worst = 0;
  for (let i = 0; i < windows; i++) worst = Math.max(worst, Math.abs(a[i] / b[i] - 1));
  console.log('PITCH', worst.toFixed(3), windows, a.slice(0, 16).map(Math.round).join(' '), '|', b.slice(0, 16).map(Math.round).join(' '));
  return { worst, windows, first: a[0], last: a[windows - 1] };
}

test('a pitch that follows auto(...) bends as the build', async ({ page }) => {
  const song = head + `pitch bend {
  semitones auto(1:0, 3:12)
  from source.audio -> audio
}
` + tail;
  const { worst, windows, first, last } = await compare(page, song);
  expect(windows).toBeGreaterThan(8);
  expect(last / first, 'the tone went up an octave').toBeGreaterThan(1.7);
  expect(worst, 'largest relative difference of the pitch against the build').toBeLessThanOrEqual(0.03);
});

test('a pitch that follows a curve control bends as the build', async ({ page }) => {
  const song = head + `curve sweep at 1 for 2 {
  value auto(1:500, 3:1000)
}
pitch bend {
  from source.audio -> audio
  from sweep.level -> semitones
}
` + tail;
  const { worst, windows, first, last } = await compare(page, song);
  expect(windows).toBeGreaterThan(8);
  expect(last / first, 'the tone went up an octave').toBeGreaterThan(1.7);
  expect(worst, 'largest relative difference of the pitch against the build').toBeLessThanOrEqual(0.03);
});

// #2789: the bend that comes with the notes of a clip bends the block that plays them (PitchBend.Apply); the preview runs the same step (pitch-bend.mjs),
// so a bass bent by its clip's curve comes out of the preview as the build's take, sample for sample within the 16-bit rounding (a clip whose notes carry
// marks such as ;bend= is played from the build's take: the preview reads the clip's notes from the server's plain text)
test('a bass bent by its midi-clip sounds in the preview as the build bends it', async ({ page }) => {
  const song = `composition "Clip bend" { ample 1  tempo 120  master-seed 17 }
midi-clip m at 1 for 1 {
  melody C3:2 G2:2
  bars 1
  bend auto(1:0, 1.5:-60, 2:100)
  bend_range 3
}
bass bend {
  from m.notes -> notes
}
` + tail;
  const { local, server } = await previewThenBuild(page, song, 'bend');
  let difference = 0, energy = 0;
  for (let i = 2205; i < server.length; i++) { const d = (local[i] ?? 0) - server[i]; difference += d * d; energy += server[i] * server[i]; }
  const db = 10 * Math.log10(Math.max(difference, 1e-20) / energy);
  console.log('CLIP BEND', db.toFixed(1), 'dB', local.length, server.length);
  expect(energy, 'the build played the bass').toBeGreaterThan(0);
  expect(db, 'distance of the preview from the build').toBeLessThanOrEqual(-200);
});

for (const [effect, line] of [['transpose', 'semitones 3'], ['chord', 'type major']]) {
  test(`the bend curve of a clip is heard through a ${effect}, as the build bends it`, async ({ page }) => {
    const song = `composition "Clip bend" { ample 4  takes 16  tempo 120  master-seed 17 }
midi-clip m at 1 for 1 {
  melody "C3:2 G2:2"
  bend auto(1:0, 1.5:-60, 2:100)
  bend_range 3
}
${effect} fx {
  ${line}
  from m.notes -> notes
}
bass bend at 1 for 1 {
  from fx.notes -> notes
}
` + tail;
    const { local, server } = await previewThenBuild(page, song, 'bend');
    let difference = 0, energy = 0;
    for (let i = 2205; i < server.length; i++) { const d = (local[i] ?? 0) - server[i]; difference += d * d; energy += server[i] * server[i]; }
    expect(energy, 'the build played the bass').toBeGreaterThan(0);
    expect(10 * Math.log10(Math.max(difference, 1e-20) / energy), 'distance of the preview from the build').toBeLessThanOrEqual(-200);
  });
}

test('a block that plays its built take is not bent a second time', async ({ page }) => {
  // the marks of the notes are read by the build only, so the bass comes from the server, with its bends in it
  const song = `composition "Clip bend" { ample 4  takes 16  tempo 120  master-seed 17 }
midi-clip m at 1 for 1 {
  notes "1:0:2:48:100;bend=1200 1:2:2:43:100"
}
bass bend at 1 for 1 {
  from m.notes -> notes
}
` + tail;
  const { exact, asPlayed } = await previewThenBuild(page, song, 'bend', [{ intent: 'preview', only: 'bend' }]);
  expect(exact.length, 'the take of the server was played').toBe(asPlayed!.left.length);
  expect(Math.max(...asPlayed!.left.map((v: number, i: number) => Math.abs(v - exact[i])))).toBeLessThanOrEqual(1 / 32768);
});

// #3152: a clip with a volume, expression or pan is heard from the build's take, which has the levels and the bend in it: neither is left out nor done twice
test('a bass whose clip has a volume and a bend sounds in the preview as the build makes it', async ({ page }) => {
  const song = `composition "Clip levels" { ample 1  tempo 120  master-seed 17 }
midi-clip m at 1 for 1 {
  melody C3:2 G2:2
  bars 1
  volume -6
  bend auto(1:0, 1.5:-60, 2:100)
  bend_range 3
}
bass bend {
  from m.notes -> notes
}
` + tail;
  const { exact, rate, server, built, asPlayed } = await previewThenBuild(page, song, 'bend', [{ intent: 'preview', only: 'bend' }]);
  // A take with intent preview is made at PREVIEW_RATE (22050 Hz, sound up to 11 kHz) to be ready sooner, and the browser brings it to the rate of its output. So it is
  // not the samples of the build, on purpose: the preview has to play that take unchanged, and that take has to have the level and the pitch of the build.
  const from = Math.round(rate / 20), seconds = (samples: number[]) => samples.length / rate;
  const distance = (a: number[], b: number[], shift = 0) => {
    let difference = 0, energy = 0;
    for (let i = from; i < b.length - from; i++) { const d = (a[i + shift] ?? 0) - b[i]; difference += d * d; energy += b[i] * b[i]; }
    return 10 * Math.log10(Math.max(difference, 1e-20) / energy);
  };
  const bestShift = (a: number[], b: number[]) => {
    let best = 0;
    for (let shift = -40; shift <= 40; shift++) if (distance(a, b, shift) < distance(a, b, best)) best = shift;
    return best;
  };
  const levels = (samples: number[]) => [...Array(Math.floor(seconds(samples) * 4)).keys()].map((q) => {
    const part = samples.slice(Math.round(q * rate / 4), Math.round((q + 1) * rate / 4));
    return 10 * Math.log10(part.reduce((sum, x) => sum + x * x, 0) / part.length);
  });
  // the fundamental: the bass is a square, whose ripple around 0 differs per rate, so its overtones are taken away before the waves are timed
  const pitches = (samples: number[]) => {
    const low = Float64Array.from(samples), a = 1 - Math.exp(-2 * Math.PI * 60 / rate);
    for (let pole = 0; pole < 4; pole++) for (let i = 1; i < low.length; i++) low[i] = low[i - 1] + a * (low[i] - low[i - 1]);
    return [...Array(Math.floor(seconds(samples) * 4)).keys()].map((q) => {
      const up: number[] = [];
      for (let i = Math.round(q * rate / 4) + 1; i < Math.round((q + 1) * rate / 4); i++) if (low[i - 1] < 0 && low[i] >= 0) up.push(i - low[i] / (low[i] - low[i - 1]));
      return (up.length - 1) * rate / (up[up.length - 1] - up[0]);
    });
  };
  const cents = (a: number, b: number) => 1200 * Math.log2(a / b);
  const shift = bestShift(exact, built), levelOff = levels(exact).map((db, q) => db - levels(built)[q]), heard = pitches(exact), made = pitches(built);
  console.log('CLIP LEVELS take', asPlayed!.rate, 'Hz, output', rate, 'Hz, lengths', exact.length, asPlayed!.left.length, built.length, 'build', server.length,
    '| preview and its take', distance(exact, asPlayed!.left).toFixed(1), 'dB | preview and build', distance(exact, built).toFixed(1),
    'dB, best', distance(exact, built, shift).toFixed(1), 'dB at', shift);
  console.log('CLIP LEVELS level off per quarter second', levelOff.map((x) => x.toFixed(3)).join(' '),
    '| pitch', heard.map((x) => x.toFixed(2)).join(' '), '|', made.map((x) => x.toFixed(2)).join(' '));
  expect(asPlayed!.rate, 'the rate of a preview take').toBe(PREVIEW_RATE);
  expect(distance(exact, asPlayed!.left), 'the preview plays its take as it is').toBeLessThanOrEqual(-80);
  expect(exact.length).toBe(built.length);
  expect(levelOff).toHaveLength(8);
  for (const off of levelOff) expect(Math.abs(off), 'level of the preview against the build, dB').toBeLessThanOrEqual(0.2);
  heard.forEach((hz, q) => expect(Math.abs(cents(hz, made[q])), `pitch in quarter second ${q}: ${hz} and ${made[q]} Hz, in cents`).toBeLessThanOrEqual(5));
});
