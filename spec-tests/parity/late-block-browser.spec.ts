import { test, expect, type Page } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { api, freshServerPerTest, openApp, putWorkingCopy } from '../../web/tests/support';

// The build makes a block from its own first bar and the mixer puts it where it begins. The browser made it from bar 1 of the song: an instrument at bar 5 sounded four bars too early in
// "Play preview" and live, and a guitar, a piano or a bass with recordings was silent. Every row is heard three times here: preview, live chain and build.
freshServerPerTest({ prepare: (_cli, folder) => {
  fs.mkdirSync(path.join(folder, 'samples', 'strings'), { recursive: true });
  fs.writeFileSync(path.join(folder, 'samples', 'strings', 'c4.wav'), tone());
} });

/** Three seconds of c4 that die away. */
function tone() {
  const rate = 44100, frames = rate * 3, wav = Buffer.alloc(44 + frames * 2);
  wav.write('RIFF', 0); wav.writeUInt32LE(wav.length - 8, 4); wav.write('WAVE', 8); wav.write('fmt ', 12); wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20);
  wav.writeUInt16LE(1, 22); wav.writeUInt32LE(rate, 24); wav.writeUInt32LE(rate * 2, 28); wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34);
  wav.write('data', 36); wav.writeUInt32LE(frames * 2, 40);
  for (let i = 0; i < frames; i++) wav.writeInt16LE(Math.round(Math.sin(i * 2 * Math.PI * 261.63 / rate) * 12000 * Math.exp(-i / rate)), 44 + i * 2);
  return wav;
}

const NOTES = 'notes 1:0:3:60:100 2:0:3:62:100 3:0:3:64:100 4:0:3:65:100\n';
const GUITAR = 'guitar', SAMPLES = '  set samples/strings\n  humanize 0\n';
const strum = `${SAMPLES}  strum D...............\n  voicing power\n`;
/** An instrument between a clip and a mixer, in a song of eight bars. between: a block after the instrument, named "last". */
const song = (type: string, lines: string, clip: string, own: string, { notes = NOTES, between = '' } = {}) => `composition "Late" { ample 4  tempo 120  master-seed 7 }

midi-clip riff ${clip} {
  ${notes}}

${type} lead ${own} {
${lines}  from riff.notes -> notes
}
${between}
mixer mix {
  from ${between ? 'last' : 'lead'}.audio -> audio1
}

silence rest at 1 for 8 {
}

master out {
  from mix.audio -> audio
}
`;
const LATE = 'at 5 for 4', TWICE = 'at 5 for 1, 7 for 2';
const restart = { notes: `${NOTES}  placements restart\n` }, loop = { notes: `${NOTES.replace(/ 3:.*\n/, '\n')}  bars 2\n  loop 2\n` };

/** The peak in dB of every bar, without its first quarter of a second (what rings out of the bar before), and the pitch by its zero crossings: enough to tell which note is heard, and in which bar. */
const heard = (left: Float32Array | number[], rate: number) => Array.from({ length: 8 }, (_, bar) => {
  const from = Math.round((bar * 2 + 0.25) * rate), to = Math.min(left.length, Math.round((bar * 2 + 0.85) * rate));
  let peak = 0, crossings = 0;
  for (let i = from + 1; i < to; i++) { peak = Math.max(peak, Math.abs(left[i])); if (left[i - 1] < 0 && left[i] >= 0) crossings++; }
  return peak < 0.002 ? null : { pitch: Math.round(crossings / 0.6), level: 20 * Math.log10(peak) };
});
type Bars = ReturnType<typeof heard>;

async function openSong(page: Page, text: string) {
  await openApp(page, { reset: false });
  await page.evaluate((next) => import('/app/store.js').then((s) => s.applyText(next)), text);
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.text)).toBe(text);
  expect(await page.evaluate(() => (window as any).AMPLE_STATE.doc.diagnostics.filter((d: any) => d.severity === 'error'))).toEqual([]);
}

/** What "Play preview" gives the mixer to play, made by the browser itself. */
async function preview(page: Page, { range = null, builds = 0, tap = 'mix' }: { range?: { firstBar: number; bars: number } | null; builds?: number; tap?: string } = {}) {
  let asked = 0;
  page.on('request', (request) => { if (request.url().includes('/api/build') && request.method() === 'POST') asked++; });
  await page.evaluate(({ chosen, at }) => {
    (window as any).AMPLE_STATE.range = chosen;
    (window as any).__previewTap = (id: string, _out: string, audio: any) => {
      if (id === at && audio?.channels) (window as any).__mix = { rate: audio.sampleRate, left: Array.from(audio.channels[0]) };
    };
  }, { chosen: range, at: tap });
  await page.click('#btn-play-options');
  await page.getByRole('menuitem', { name: /Play preview/ }).click();
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_PLAYER.state().playing), { timeout: 30000 }).toBe(true);
  await page.click('#btn-stop');
  expect(asked, 'the blocks the browser does not make itself').toBe(builds);
  const { rate, left } = await page.evaluate(() => (window as any).__mix) as { rate: number; left: number[] };
  return heard(left, rate);
}

/** What the live chain plays for the instrument: its buffer loops from the start of the song. */
async function live(page: Page) {
  const { kind, rate, left } = await page.evaluate(async () => {
    const chain = await import('/app/live-chain.js');
    if (!await chain.startChain('mix')) throw new Error('no live chain');
    const buffer = chain.chainBuffer('lead'), item = chain.chainState().items.find((i: any) => i.id === 'lead');
    chain.stopChain();
    return { kind: item.kind, rate: buffer.sampleRate, left: Array.from(buffer.getChannelData(0)) as number[] };
  });
  expect(kind, 'the browser plays it itself').toBe('local');
  return heard(left, rate);
}

/** The take the build gives the mixer. */
async function built(page: Page, block = 'mix') {
  await putWorkingCopy('song.amplet', await page.evaluate(() => (window as any).AMPLE_STATE.doc.text));
  const made = await api('/api/build', { method: 'POST', body: { path: 'song.amplet', intent: 'preview' } });
  const take = made.blocks.find((b: any) => b.block === block).takeId;
  const { rate, left } = await page.evaluate(async (id) => {
    const { fetchTakeAudio } = await import('/app/studio/preview/audio.js');
    const context = new OfflineAudioContext(1, 1, 44100), sound = await context.decodeAudioData(await (await fetchTakeAudio(id)).arrayBuffer());
    return { rate: sound.sampleRate, left: Array.from(sound.getChannelData(0)) as number[] };
  }, take);
  return heard(left, rate);
}

function same(got: Bars, want: Bars, what: string) {
  const bars = (list: Bars) => list.map((bar, i) => (bar ? i + 1 : 0)).filter(Boolean);
  expect(bars(got), `${what}: the bars that sound`).toEqual(bars(want));
  got.forEach((bar, i) => {
    if (!bar) return;
    expect(Math.abs(bar.pitch - want[i]!.pitch), `${what}: the note in bar ${i + 1} (${bar.pitch} and ${want[i]!.pitch} Hz)`).toBeLessThan(6);
    expect(Math.abs(bar.level - want[i]!.level), `${what}: the level in bar ${i + 1} (${bar.level} and ${want[i]!.level} dB)`).toBeLessThan(2);
  });
}

const rows: [string, string, number[]][] = [
  ['a guitar', song(GUITAR, strum, LATE, LATE), [5, 6, 7, 8]],
  ['a guitar with a gap', song(GUITAR, strum, LATE, TWICE), [5, 7, 8]],
  ['a guitar whose chords have a gap', song(GUITAR, strum, TWICE, LATE), [5, 7, 8]],
  ['a guitar whose chords repeat', song(GUITAR, strum, LATE, LATE, loop), [5, 6, 7, 8]],
  ['a guitar whose chords begin again', song(GUITAR, strum, 'at 3 for 1, 6 for 2', 'at 3 for 1, 6 for 2', restart), [3, 6, 7]],
  ['a synth', song('synth', '  wave sine\n', LATE, LATE), [5, 6, 7, 8]],
  ['a synth 2.0 with a gap', song('synth', '  osc 1 {\n    wave sine\n  }\n', LATE, TWICE), [5, 7, 8]],
  ['a sampler', song('sampler', '  file samples/strings/c4.wav\n  root 60\n', LATE, LATE), [5, 6, 7, 8]],
  ['a piano with recordings', song('piano', SAMPLES, LATE, LATE), [5, 6, 7, 8]],
  ['a bass with recordings', song('bass', SAMPLES, LATE, LATE), [5, 6, 7, 8]],
  ['a synth without a clip of its own', song('synth', '  wave sine\n', LATE, ''), [5, 6, 7, 8]],
];
for (const [name, text, bars] of rows) {
  test(`${name} that begins later sounds in bars ${bars.join(', ')} in the preview, live and in the build`, async ({ page }) => {
    await openSong(page, text);
    const played = await preview(page), chain = await live(page), want = await built(page);
    expect(want.map((bar, i) => (bar ? i + 1 : 0)).filter(Boolean)).toEqual(bars);
    same(played, want, 'preview');
    // the live chain hears the instrument, the build is read behind the mixer: its lane is at 0 dB
    same(chain, want, 'live');
  });
}

// a curve of an effect behind a block that begins later counts from the bar of that block. Behind a synth the volume plays its built take, which begins there too
const RISES = '\nvolume last {\n  gain auto(1:-24, 3:0)\n  from lead.audio -> audio\n}\n', SYNTH = song('synth', '  wave sine\n', LATE, LATE, { between: RISES });
const instead = (block: string) => SYNTH.replace(/midi-clip riff[\s\S]*?\n}\n\nsynth lead[\s\S]*?\n}\n/, block);
const TONE = 'import-audio lead at 5 for 4 {\n  file samples/strings/c4.wav\n}\n';
for (const [name, text, builds, bars] of [
  ['a synth', SYNTH, 1, [5, 6, 7, 8]],
  ['a recording', instead(TONE), 0, [5, 6]],
  // the build cuts the bars of the effect out of the sound: the preview takes the built sound of the effect
  ['a recording, in a clip of its own,', instead(TONE).replace('volume last {', 'volume last at 6 for 2 {'), 1, [6]],
] as [string, string, number, number[]][]) {
  test(`the curve of a volume behind ${name} that begins later begins there`, async ({ page }) => {
    await openSong(page, text);
    const played = await preview(page, { builds }), want = await built(page);
    expect(want.map((bar, i) => (bar ? i + 1 : 0)).filter(Boolean)).toEqual(bars);
    same(played, want, 'preview');
  });
}

// a range: the bars of the song, whether the instrument begins before it, in it or behind it
for (const [name, range, want] of [
  ['before', { firstBar: 6, bars: 2 }, [294, 330]], ['in', { firstBar: 4, bars: 2 }, [0, 262]], ['behind', { firstBar: 1, bars: 2 }, [0, 0]],
] as [string, { firstBar: number; bars: number }, number[]][]) {
  test(`a range with a synth that begins ${name} it`, async ({ page }) => {
    await openSong(page, song('synth', '  wave sine\n', LATE, LATE));
    const played = await preview(page, { range });
    want.forEach((pitch, i) => expect(Math.abs((played[i]?.pitch ?? 0) - pitch), `bar ${range.firstBar + i}: ${played[i]?.pitch}`).toBeLessThan(6));
  });
}

/** The loudest the meter of a block shows in every bar while the live chain plays: what the graph of an effect does is heard only there. */
async function meter(page: Page, block: string, end: string, bars = 8): Promise<(number | null)[]> {
  expect(await page.evaluate(async (id) => (await import('/app/live-chain.js')).startChain(id), end)).toBe(true);
  const peaks = await page.evaluate(async (id) => {
    const chain = await import('/app/live-chain.js'), bars: number[][] = Array.from({ length: 8 }, () => []), until = performance.now() + 33000;
    while (performance.now() < until) {
      const at = chain.chainState().position, inside = at % 2;
      // the middle of a bar: the meter runs a little behind the playhead
      if (inside > 0.8 && inside < 1.2) bars[Math.floor(at / 2)]?.push(chain.chainLevels(id)?.left ?? 0);
      await new Promise((next) => setTimeout(next, 20));
    }
    chain.stopChain();
    // the second round and the first: the middle value, so one late look does not count
    return bars.map((all) => all.sort((a, b) => a - b)[Math.floor(all.length / 2)] ?? -1);
  }, block);
  expect(peaks.findIndex((peak) => peak < 0), 'the bars that were played').toBe(bars < 8 ? bars : -1);   // the loop ends with what sounds in it
  return peaks.map((peak) => (peak < 0.002 ? null : 20 * Math.log10(peak)));
}

/** The same place of the same bars in the take of the build. */
async function levels(page: Page, block = 'mix') {
  await putWorkingCopy('song.amplet', await page.evaluate(() => (window as any).AMPLE_STATE.doc.text));
  const made = await api('/api/build', { method: 'POST', body: { path: 'song.amplet', intent: 'preview' } });
  return page.evaluate(async (id) => {
    const { fetchTakeAudio } = await import('/app/studio/preview/audio.js');
    const context = new OfflineAudioContext(1, 1, 44100), sound = await context.decodeAudioData(await (await fetchTakeAudio(id)).arrayBuffer()), left = sound.getChannelData(0);
    return Array.from({ length: 8 }, (_, bar) => {
      let peak = 0;
      for (let i = Math.round((bar * 2 + 0.95) * 44100); i < Math.min(left.length, (bar * 2 + 1.05) * 44100); i++) peak = Math.max(peak, Math.abs(left[i]));
      return peak < 0.002 ? null : 20 * Math.log10(peak);
    });
  }, made.blocks.find((b: any) => b.block === block).takeId as string);
}

function sameLevels(got: (number | null)[], want: (number | null)[]) {
  const said = `live ${JSON.stringify(got.map((v) => v && Math.round(v)))}, build ${JSON.stringify(want.map((v) => v && Math.round(v)))}`;
  expect(got.map((v) => v !== null), said).toEqual(want.map((v) => v !== null));
  got.forEach((v, i) => { if (v !== null) expect(Math.abs(v - want[i]!), said).toBeLessThan(3); });
}

const HELD = song('synth', '  wave sine\n', LATE, LATE, { notes: 'notes 1:0:16:60:100\n', between: '\nvolume last {\nGAIN  from lead.audio -> audio\n}\n' });
// behind a mixer an effect with clips plays only its own bars: a curve and a control count from the first of them there too
const CUT = `${song('synth', '  wave sine\n', 'at 1 for 8', 'at 1 for 8', { notes: 'notes 1:0:32:60:100\n' }).replace('silence rest', `mixer sum {
  from last.audio -> audio1
}

volume last at 5 for 4 {
GAIN  from mix.audio -> audio
}

silence rest`).replace(/master out \{\n  from mix/, 'master out {\n  from sum')}`;
const STEERS = '\ncurve moves {\n  value auto(1:300, 4:800)\n}\n';
for (const [name, text, end] of [
  ['the curve of a volume', HELD.replace('GAIN', '  gain auto(1:-24, 4:0)\n'), 'mix'],
  ['a control that steers a volume', `${HELD.replace('GAIN', '  from moves.level -> gain\n')}${STEERS}`, 'mix'],
  ['the curve of a volume behind a mixer', CUT.replace('GAIN', '  gain auto(1:-24, 4:0)\n'), 'sum'],
  ['a control that steers a volume behind a mixer', `${CUT.replace('GAIN', '  from moves.level -> gain\n')}${STEERS}`, 'sum'],
]) {
  test(`live, ${name} counts from the first bar of what begins later, as in the build @audio`, async ({ page }) => {
    test.setTimeout(120000);
    await openSong(page, text);
    const heardLive = await meter(page, 'last', end), want = await levels(page, end);
    expect(want[7]! - want[4]!, 'it is heard in the build').toBeGreaterThan(8);
    sameLevels(heardLive, want);
  });
}

// a sound beside the input of an effect: a key that begins at another bar. The effect reads it at the bars of the song (InputPlaces); with the older word and without clips the build lays
// both on their first frame
const PUMP = (place: string) => `${song('synth', '  wave sine\n', LATE, LATE, { notes: 'notes 1:0:16:60:100\n',
  between: `\ncompressor last ${place} {\n  threshold -40 dB\n  ratio 20\n  attack 1 ms\n  from lead.audio -> audio\n  from kick.audio -> key\n}\n` })}
midi-clip hits at 1 for 8 {
  notes 1:0:4:36:120 6:0:4:36:120
}

synth kick at 1 for 8 {
  wave sine
  from hits.notes -> notes
}
`;
const OLDER = (text: string) => text.replace('  threshold -40', '  input-place ample-legacy-v0.3.2\n  threshold -40');
for (const [name, text, builds, quiet] of [
  ['with clips', PUMP(LATE), 1, 6], ['without clips', PUMP(''), 1, 6], ['with the older word', OLDER(PUMP('')), 1, 5],
] as [string, string, number, number][]) {
  test(`the key of a compressor ${name} ducks bar ${quiet} in the preview, as in the build`, async ({ page }) => {
    await openSong(page, text);
    const played = await preview(page, { builds }), want = await built(page);
    expect(want.findIndex((bar) => bar && bar.level < want[7]!.level - 10) + 1, 'the build ducks there').toBe(quiet);
    same(played, want, 'preview');
  });
}
test('live, a compressor with the older word whose key begins at another bar asks for its build', async ({ page }) => {
  await openSong(page, OLDER(PUMP('')));
  await page.evaluate(() => import('/app/live-chain.js').then((m) => m.startChain('mix')));
  expect(await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainActive())), 'not made by the bars of the song').toBe(false);
});
// the key from bar 1 beside a sound at bar 5, and a key at bar 5 beside a sound from bar 1: it ducks in the bar where the kick is
for (const [name, text, quiet] of [
  ['an earlier key', PUMP(''), 6],
  ['a later key', PUMP('').replaceAll(LATE, 'at 1 for 8').replace('1:0:16:60:100', '1:0:32:60:100').replaceAll(/(midi-clip hits|synth kick) at 1 for 8/g, '$1 at 5 for 4')
    .replace('1:0:4:36:120 6:0:4:36:120', '3:0:4:36:120'), 7],
  // both begin at the same bar: a key that ends long before the sound does is silent then, and one that lasts longer does not run on into the next round
  ['a key shorter than its sound', PUMP('').replaceAll(LATE, 'at 1 for 8').replace('1:0:16:60:100', '1:0:32:60:100').replaceAll(/(midi-clip hits|synth kick) at 1 for 8/g, '$1 at 1 for 2')
    .replace('1:0:4:36:120 6:0:4:36:120', '2:0:4:36:120'), 2],
  ['a key longer than its sound', PUMP('').replaceAll(LATE, 'at 1 for 8').replace('1:0:16:60:100', '1:0:32:60:100').replace(/(midi-clip hits)/, '$1')
    .replaceAll(/(midi-clip hits|synth kick) at 1 for 8/g, '$1 at 1 for 12').replace('6:0:4:36:120', '3:0:4:36:120 10:0:4:36:120'), 1],
] as [string, string, number][]) {
  test(`live, a compressor hears ${name} at its own bar, as in the build @audio`, async ({ page }) => {
    test.setTimeout(120000);
    await openSong(page, text);
    const heardLive = await meter(page, 'last', 'mix'), want = await levels(page);
    expect(want.findIndex((bar) => bar !== null && bar < want[7]! - 10) + 1, 'the build ducks there').toBe(quiet);
    sameLevels(heardLive, want);
  });
}

// a crossfade begins with the earlier of its two sounds, each at its own bars (InputPlaces): b later (it plays its take), both later and the
// older word (made by the browser from the takes of its two sounds)
const FADE = (lines = '', first = 'at 1 for 4') => `${song('synth', '  wave sine\n', LATE, LATE, { notes: 'notes 1:0:16:72:100\n',
  between: `\ncrossfade last {\n  start 2 bars\n  length 0.2s\n${lines}  from under.audio -> a\n  from lead.audio -> b\n}\n` })}
midi-clip deep ${first} {
  notes 1:0:16:48:100
}

synth under ${first} {
  wave sine
  from deep.notes -> notes
}
`;
for (const [name, text, bars, builds] of [
  ['whose b begins later', FADE(), [1, 5, 6, 7, 8], 1],
  ['whose sounds both begin later', FADE('', LATE), [5, 6, 7, 8], 2],
  ['with the older word', FADE('  input-place ample-legacy-v0.3.2\n'), [1, 2, 3, 4], 2],
] as [string, string, number[], number][]) {
  test(`a crossfade ${name} is heard in bars ${bars.join(', ')} in the preview, as in the build`, async ({ page }) => {
    await openSong(page, text);
    const played = await preview(page, { builds }), want = await built(page);
    expect(want.map((bar, i) => (bar ? i + 1 : 0)).filter(Boolean)).toEqual(bars);
    same(played, want, 'preview');
  });
}
test('live, a crossfade whose b begins later asks for its build', async ({ page }) => {
  await openSong(page, FADE());
  await page.evaluate(() => import('/app/live-chain.js').then((m) => m.startChain('mix')));
  expect(await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainActive())), 'not made from the first frames of its sounds').toBe(false);
});
// a vocoder begins with its carrier and hears its voice at the same bars (InputPlaces): what does not begin with it plays its take
const VOCODER = (voice: string, lines = '') => FADE(lines, voice).replace('crossfade last', 'vocoder last').replace(/ {2}start 2 bars\n {2}length 0.2s\n/, '')
  .replace('-> a\n', '-> modulator\n').replace('-> b\n', '-> carrier\n').replace(/wave sine/g, 'wave saw')
  .replace('1:0:16:48', voice.endsWith('8') ? '1:0:32:48' : '1:0:16:48');   // a voice that lasts as long as its clip
for (const [name, text, bars, builds] of [
  ['whose carrier begins later', VOCODER('at 1 for 8'), [5, 6, 7, 8], 1],
  ['whose sounds both begin later', VOCODER(LATE), [5, 6, 7, 8], 2],
  ['with the older word', VOCODER('at 1 for 8', '  input-place ample-legacy-v0.3.2\n'), [1, 2, 3, 4], 2],
] as [string, string, number[], number][]) {
  test(`a vocoder ${name} is heard in bars ${bars.join(', ')} in the preview, as in the build`, async ({ page }) => {
    await openSong(page, text);
    const played = await preview(page, { builds }), want = await built(page);
    expect(want.map((bar, i) => (bar ? i + 1 : 0)).filter(Boolean)).toEqual(bars);
    same(played, want, 'preview');
  });
}
test('live, a vocoder whose carrier begins later asks for its build', async ({ page }) => {
  await openSong(page, VOCODER('at 1 for 8'));
  await page.evaluate(() => import('/app/live-chain.js').then((m) => m.startChain('mix')));
  expect(await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainActive())), 'not made from the first frames of its sounds').toBe(false);
});
test('an effect with clips behind a mixer plays only those bars in the preview, as in the build', async ({ page }) => {
  await openSong(page, song('synth', '  wave sine\n', LATE, LATE)
    .replace('silence rest', 'volume cut at 6 for 2 {\n  gain -6\n  from mix.audio -> audio\n}\n\nmixer sum {\n  from cut.audio -> audio1\n}\n\nsilence rest')
    .replace(/master out \{\n  from mix/, 'master out {\n  from sum'));
  const played = await preview(page, { builds: 1, tap: 'sum' }), want = await built(page, 'sum');
  expect(want.map((bar, i) => (bar ? i + 1 : 0)).filter(Boolean)).toEqual([6, 7]);
  same(played, want, 'preview');
});

test('an instrument without clips ends with the clip that gives its notes', async ({ page }) => {
  await openSong(page, song('sampler', '  file samples/strings/c4.wav\n  root 60\n', 'at 3 for 2', '', { notes: 'notes 1:0:2:60:100 2:2:2:60:100\n' }));
  const played = await preview(page), chain = await live(page), want = await built(page);
  expect(want.map((bar, i) => (bar ? i + 1 : 0)).filter(Boolean)).toEqual([3, 4]);
  same(played, want, 'preview'); same(chain, want, 'live');
});

// a send without clips puts every sound on its own bar (InputPlaces); in ample 3, and with the word, all of them lie on bar 1
const SEND = (lines = '', port = 'through', { low = false, echo = false, place = '' } = {}) => `${song('synth', '  wave sine\n  gain -6 dB\n', LATE, LATE, {
  between: `\nsend last ${place} {\n${lines}  from lead.audio -> audio1\n${low ? '  from under.audio -> audio2\n' : ''}}\n${echo
    ? '\ndelay echo {\n  time 1/4\n  feedback 40 %\n  mix 50 %\n  from last.send -> audio\n}\n' : ''}` })
  .replace('from last.audio', echo ? 'from echo.audio' : `from last.${port}`)}
midi-clip deep at 1 for 4 {
  notes 1:0:3:36:100 2:0:3:38:100 3:0:3:40:100 4:0:3:41:100
}

synth under at 1 for 4 {
  wave sine
  gain -6 dB
  from deep.notes -> notes
}
`;
const OLD = '  input-place ample-legacy-v0.3.2\n';
for (const [name, text, bars] of [
  ['a send', SEND(), [5, 6, 7, 8]],
  ['the send output', SEND('', 'send'), [5, 6, 7, 8]],
  ['a send with a curve on the level', SEND('  level1 auto(1:-24, 4:0)\n', 'send'), [5, 6, 7, 8]],
  ['a send with a sound at 1 too', SEND('', 'through', { low: true }), [1, 2, 3, 4, 5, 6, 7, 8]],
  ['an echo behind a send', SEND('', 'send', { echo: true }), [5, 6, 7, 8]],
  ['a send with the older word', SEND(OLD), [1, 2, 3, 4]],
  ['a send of an ample 3 song', SEND().replace('ample 4', 'ample 3').replace(/:3:/g, ':2:'), [1, 2, 3, 4]],
] as [string, string, number[]][]) {
  test(`a late sound behind ${name} is heard in bars ${bars.join(', ')} in the preview, as in the build`, async ({ page }) => {
    await openSong(page, text);
    const played = await preview(page), want = await built(page);
    expect(want.map((bar, i) => (bar ? i + 1 : 0)).filter(Boolean)).toEqual(bars);
    same(played, want, 'preview');
  });
}
test('a range with a late sound behind a send has it at its own bar', async ({ page }) => {
  await openSong(page, SEND('', 'send', { low: true }));
  const played = await preview(page, { range: { firstBar: 4, bars: 3 } }), want = await built(page);
  same(played.slice(0, 3), want.slice(3, 6), 'range');
});
for (const [name, text] of [
  ['a late sound and one at bar 1 behind a send', SEND('', 'through', { low: true })],
  ['the level curve of a send with a late sound', SEND('  level1 auto(1:-24, 4:0)\n', 'send')],
  ['a late sound behind a send with the older word', SEND(OLD)],
  ['a late sound behind the send output with the older word', SEND(OLD, 'send')],
]) {
  test(`live, ${name} is heard as in the build @audio`, async ({ page }) => {
    test.setTimeout(120000);
    await openSong(page, text);
    // a send that lays its sounds on bar 1 plays its take in the chain: the build of the app comes first
    const want = await levels(page);
    if (text.includes(OLD)) await page.evaluate(() => import('/app/store.js').then((m) => m.build('mix')));
    sameLevels(await meter(page, 'mix', 'mix', text.includes(OLD) ? 4 : 8), want);
  });
}
