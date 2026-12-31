import { test, expect, type Page } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServerPerTest, openApp } from '../../web/tests/support';

// A bar between two clips of a block is silent (gap-notes, ample 4): in the clip that gives the notes, in a transpose after it and in the synth that plays them.
// Both ways the browser makes the sound itself are heard here in the app: "Play preview" and the live chain. GapSourceTests does the same for the build.
freshServerPerTest({ prepare: (_cli, folder) => {
  fs.mkdirSync(path.join(folder, 'samples', 'strings'), { recursive: true });
  fs.writeFileSync(path.join(folder, 'samples', 'strings', 'c4.wav'), longTone());
} });

/** A tone of eight seconds that dies away: a strum that rings on is heard in the bar behind it, and is far softer there than a new one. */
function longTone() {
  const rate = 44100, frames = rate * 8, wav = Buffer.alloc(44 + frames * 2);
  wav.write('RIFF', 0); wav.writeUInt32LE(wav.length - 8, 4); wav.write('WAVE', 8); wav.write('fmt ', 12); wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20);
  wav.writeUInt16LE(1, 22); wav.writeUInt32LE(rate, 24); wav.writeUInt32LE(rate * 2, 28); wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34);
  wav.write('data', 36); wav.writeUInt32LE(frames * 2, 40);
  for (let i = 0; i < frames; i++) wav.writeInt16LE(Math.round(Math.sin(i * 2 * Math.PI * 261.63 / rate) * 16000 * Math.exp(-i / rate / 1.2)), 44 + i * 2);
  return wav;
}

const WHOLE = 'at 1 for 3', GAP = 'at 1 for 1, 3 for 1';
const song = (version: number, riff: string, up: string, lead: string) => `composition "Gap" { ample ${version}  tempo 120  master-seed 7 }

midi-clip riff ${riff} {
  notes ${[1, 2, 3].flatMap((bar) => [0, 1, 2, 3].map((beat) => `${bar}:${beat}:0.75:60:100`)).join(' ')}
}

transpose up ${up} {
  semitones 12
  from riff.notes -> notes
}

synth lead ${lead} {
  wave saw
  from up.notes -> notes
}

eq tone {
  from lead.audio -> audio
}

master out {
  from tone.audio -> audio
}
`;

const strummed = (text: string, more = '') => text.replace('synth lead', 'guitar lead')
  .replace('  wave saw\n', `  set samples/strings\n  strum D...............\n  humanize 0\n${more}`);
const guitar = (version: number, more = '') => strummed(song(version, WHOLE, WHOLE, GAP), more);
/** The same clip with nothing in bar 2: no gap. */
const emptyBar = (text: string) => text.replace(/ 2:\d:0\.75:60:100/g, '');

/** Opens the app on a song, without a diagnostic of the kind error. */
async function openSong(page: Page, text: string) {
  await openApp(page, { reset: false });
  await page.evaluate((next) => import('/app/store.js').then((s) => s.applyText(next)), text);
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.text)).toBe(text);
  expect(await page.evaluate(() => (window as any).AMPLE_STATE.doc.diagnostics.filter((d: any) => d.severity === 'error'))).toEqual([]);
}

/** The bars that sound, and those in which something is struck: at least half as loud as the loudest one. */
const heardIn = (peaks: number[]) => ({ sounds: [1, 2, 3].filter((bar) => peaks[bar] > 0.003), struck: [1, 2, 3].filter((bar) => peaks[bar] > Math.max(...peaks) / 2) });

/** The bars in which "Play preview" plays the synth, read from the sound the browser made for it; the server renders nothing. */
async function previewBars(page: Page) {
  const builds: unknown[] = [];
  page.on('request', (request) => { if (request.url().includes('/api/build') && request.method() === 'POST') builds.push(request.postDataJSON()); });
  await page.evaluate(() => {
    (window as any).__previewTap = (id: string, _out: string, audio: any) => {
      if (id === 'lead' && audio?.channels) (window as any).__lead = { rate: audio.sampleRate, left: Array.from(audio.channels[0]) };
    };
  });
  await page.click('#btn-play-options');
  await page.getByRole('menuitem', { name: /Play preview/ }).click();
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_PLAYER.state().playing), { timeout: 30000 }).toBe(true);
  await page.click('#btn-stop');
  expect(builds, 'the browser made the sound itself').toHaveLength(0);
  const { rate, left } = await page.evaluate(() => (window as any).__lead) as { rate: number; left: number[] };
  // the first quarter of a second is left out: a note of the bar before rings out there
  return heardIn([0, ...[1, 2, 3].map((bar) => left.slice(Math.round(((bar - 1) * 2 + 0.25) * rate), Math.round(bar * 2 * rate)).reduce((most, v) => Math.max(most, Math.abs(v)), 0))]);
}

/** The bars in which the live chain is heard: the meter of the synth beside the playhead, for two rounds of the loop. */
async function liveBars(page: Page) {
  expect(await page.evaluate(async () => (await import('/app/live-chain.js')).startChain('tone'))).toBe(true);
  const state = await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainState()));
  expect(state.items.find((i: any) => i.id === 'lead').kind, 'the browser plays the synth itself').toBe('local');
  await expect.poll(() => page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainLevels('lead')?.left ?? 0)), { timeout: 20000, intervals: [50] }).toBeGreaterThan(0.003);
  const heard = await page.evaluate(async () => {
    const live = await import('/app/live-chain.js');
    const bars: Record<number, { asked: number; peak: number }> = {}, until = performance.now() + 13000;
    while (performance.now() < until) {
      const at = live.chainState().position, bar = Math.floor(at / 2) + 1, inside = at % 2;
      // the edges of a bar are left out: the note before rings out, and the meter runs a little behind the playhead
      if (inside > 0.5 && inside < 1.9) {
        const mine = (bars[bar] ||= { asked: 0, peak: 0 });
        mine.asked++; mine.peak = Math.max(mine.peak, live.chainLevels('lead')?.left ?? 0);
      }
      await new Promise((next) => setTimeout(next, 20));
    }
    live.stopChain();
    return bars;
  });
  for (const bar of [1, 2, 3]) expect(heard[bar]?.asked ?? 0, `bar ${bar} was played`).toBeGreaterThan(10);
  return heardIn([0, ...[1, 2, 3].map((bar) => heard[bar].peak)]);
}

// the bars that sound and, when they are not the same, those in which it strikes
const rows: [string, string, number[], number[]?][] = [
  ['a gap in the note clip', song(4, GAP, WHOLE, WHOLE), [1, 3]],
  ['a gap in the transpose', song(4, WHOLE, GAP, WHOLE), [1, 3]],
  ['a gap in the synth', song(4, WHOLE, WHOLE, GAP), [1, 3]],
  ['a gap in a guitar', guitar(4), [1, 3]],
  ['a gap in a guitar of an ample 3 song', guitar(3), [1, 2, 3], [1, 3]],
  ['a gap in a guitar of a migrated song', guitar(4, '  gap-notes ample-legacy-v0.3.2\n'), [1, 2, 3], [1, 3]],
  ['a gap in the clip that gives the chords of a guitar', strummed(song(4, GAP, WHOLE, WHOLE)), [1, 3]],
  ['an empty bar in the clip that gives the chords of a guitar', emptyBar(strummed(song(4, WHOLE, WHOLE, WHOLE))), [1, 2, 3], [1, 3]],
  ['a guitar whose last clip ends before the song', strummed(song(4, WHOLE, WHOLE, 'at 1 for 2')), [1, 2]],
  ['no gap', song(4, WHOLE, WHOLE, WHOLE), [1, 2, 3]],
  ['a gap in the note clip of an ample 3 song', song(3, GAP, WHOLE, WHOLE), [1, 2, 3]],
];
for (const [name, text, bars, struck = bars] of rows) {
  test(`${name}: the preview plays bars ${bars.join(', ')}`, async ({ page }) => {
    await openSong(page, text);
    expect(await previewBars(page)).toEqual({ sounds: bars, struck });
  });
  test(`${name}: the live chain plays bars ${bars.join(', ')} @audio`, async ({ page }) => {
    await openSong(page, text);
    expect(await liveBars(page)).toEqual({ sounds: bars, struck });
  });
}
