import { createHash } from 'node:crypto';
import { expect, test, type Page } from '@playwright/test';
import { api, freshServerPerTest, openApp } from '../../web/tests/support';

// offset -2bars on a midi-clip (web/lib/clip-window.mjs): in a real browser the clip sounds and looks as one with the notes that are left, moved by hand.
const song = (clip: string, more = '') => 'composition "window" { ample 4  tempo 120  master-seed 3 }\n\nmidi-clip riff {\n' + clip + '}\n\n'
  + 'synth lead at 3 for 2, 5 for 2 {\n  from riff.notes -> notes\n}\n' + more + '\nmaster out {\n  from lead.audio -> audio\n}\n';
// the browser joins tied notes only in a synth with sections
const sections = (text: string) => text.replace('notes\n}\n', 'notes\n  osc 1 { wave saw }\n}\n');
const PAIRS: [string, string, string][] = [
  ['written notes', '  offset -2bars\n  notes 1:0:2:40:96 2:1:1:41:96 3:0:1:60:96 4:2:1:64:96 5:0:2:67:96 6:1:1:65:96\n', '  notes 1:0:1:60:96 2:2:1:64:96 3:0:2:67:96 4:1:1:65:96\n'],
  ['tied notes, one held over the edge', '  offset -2bars\n  notes 2:3:1:40:96;tie=1 3:0:2:40:96;tie=1 3:2:1:60:96 4:3:1:64:96;tie=2 5:0:2:64:96;tie=2\n',
    '  notes 1:2:1:60:96 2:3:1:64:96;tie=2 3:0:2:64:96;tie=2\n'],
  ['a melody', '  offset -1bars\n  melody "c3:4 c4:2 e4:2 g4:4"\n', '  melody "c4:2 e4:2 g4:4"\n'],
  ['a pipeline', '  offset -1bars\n  notes (1:0:1:48:96 2:0:1:50:96 3:1:1:52:96) |> transpose(12)\n', '  notes (1:0:1:50:96 2:1:1:52:96) |> transpose(12)\n'],
  ['a bend', '  offset -2bars\n  bend auto(1:0, 5:100)\n  notes 1:0:2:40:96 3:0:4:60:96 4:0:4:62:96\n', '  bend auto(1:50, 3:100)\n  notes 1:0:4:60:96 2:0:4:62:96\n'],
];
freshServerPerTest({ song: song(PAIRS[0][1]) });

async function play(page: Page, text: string) {
  const { version } = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text, baseVersion: version } });
  await page.goto(page.url().split('?')[0]);
  await page.waitForSelector('body[data-ready="1"]');
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(text);
  const made = await page.evaluate(async () => {
    const preview = await import('/app/clientside-preview.js' as string);
    await preview.buildAndPlayClientPreview();
    const blob: Blob | null = preview.exportClientMix({ depth: 32, limiter: false, dither: false });
    (document.querySelector('#btn-stop') as HTMLElement)?.click();
    const bytes = new Uint8Array(await blob!.arrayBuffer());
    let out = '';
    for (let at = 0; at < bytes.length; at += 32_768) out += String.fromCharCode(...bytes.subarray(at, at + 32_768));
    return { wav: btoa(out), said: document.querySelector('#toast')?.textContent ?? '' };
  });
  expect(made.said).not.toMatch(/server blocks|Taken from the build/);
  const wav = Buffer.from(made.wav, 'base64'), data = wav.subarray(wav.indexOf('data') + 8);
  expect(data.some((b) => b !== 0)).toBe(true);
  return createHash('sha256').update(data).digest('hex');
}

for (const [name, hidden, moved] of PAIRS) {
  test(`the browser plays ${name} from the edge on`, async ({ page }) => {
    await openApp(page, { reset: false });
    const as = (clip: string) => (clip.includes('tie=') ? sections(song(clip)) : song(clip));
    expect(await play(page, as(hidden))).toBe(await play(page, as(moved)));
  });
}

test('the Playlist draws the notes that are left', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page, { reset: false });
  const drawn = async (text: string) => {
    await page.evaluate(async (t) => { const store = '/app/store.js'; await (await import(store)).applyText(t); }, text);
    await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(text);
    await page.locator('#btabs button[data-t="playlist"]').click();
    const picture = (i: number) => page.locator(`#b-playlist .pl-clip[data-key="lead:${i}"] canvas.pl-notes`).evaluate((c: HTMLCanvasElement) => c.toDataURL());
    return [await picture(0), await picture(1)];
  };
  // the same lowest and highest note in both, or the pictures have another scale
  const left = await drawn(song('  notes 1:0:1:60:96 2:2:1:64:96 3:0:2:67:96 4:1:1:65:96\n'));
  expect(await drawn(song('  offset -2bars\n  notes 1:0:2:60:96 2:1:1:61:96 3:0:1:60:96 4:2:1:64:96 5:0:2:67:96 6:1:1:65:96\n'))).toEqual(left);
  // the rest of a note that began in a hidden bar is not heard, so not drawn; a held note that begins behind the edge is
  const held = await drawn(song('  notes 1:0:1:60:96 3:0:4:67:96;tie=2 4:0:2:67:96;tie=2\n'));
  expect(held).not.toEqual(left);
  expect(await drawn(song('  offset -1bars\n  notes 1:2:2:62:96;tie=1 2:0:2:62:96;tie=1 2:0:1:60:96 4:0:4:67:96;tie=2 5:0:2:67:96;tie=2\n'))).toEqual(held);
});

test('the Playlist draws a loop and clips that begin again as they are heard', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page, { reset: false });
  const drawn = async (clip: string, at: string) => {
    const text = song(clip).replace('midi-clip riff {', `midi-clip riff ${at} {`).replace('at 3 for 2, 5 for 2', 'at 1 for 3, 5 for 3');
    await page.evaluate(async (t) => { const store = '/app/store.js'; await (await import(store)).applyText(t); }, text);
    await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(text);
    await page.locator('#btabs button[data-t="playlist"]').click();
    const picture = (i: number) => page.locator(`#b-playlist .pl-clip[data-key="lead:${i}"] canvas.pl-notes`).evaluate((c: HTMLCanvasElement) => c.toDataURL());
    return [await picture(0), await picture(1)];
  };
  const by = (bars: number[]) => `  notes ${bars.map((from) => `${from}:0:1:62:96 ${from + 1}:2:1:60:96 ${from + 2}:0:1:62:96`).join(' ')}\n`;
  const list = '  offset -1bars\n  loop on\n  notes 1:2:1:60:96 2:0:1:62:96\n';
  const wanted = await drawn(by([1, 5]), 'at 1 for 3, 5 for 3');
  expect(await drawn(`  placements restart\n${list}`, 'at 1 for 3, 5 for 3')).toEqual(wanted);
  expect(await drawn(list, 'at 1 for 7')).toEqual(wanted);   // bar 5 is the first of a round here too
});

test('the piano roll keeps the hidden bars, in the shade in front of the clip', async ({ page }) => {
  await openApp(page, { reset: false });
  const open = async (clip: string) => {
    const text = song(clip);
    await page.evaluate(async (t) => { const store = '/app/store.js'; await (await import(store)).applyText(t); }, text);
    await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(text);
    await page.evaluate(async () => { const views = '/app/roll-views.js'; await (await import(views)).openRoll('riff'); });
    const roll = page.locator('dialog.mls-panel[data-hidden-bars]').last();
    await expect(roll).toBeVisible();
    return roll;
  };
  const list = '  notes 1:0:2:60:96 2:1:1:61:96 3:0:1:60:96 4:2:1:64:96 5:0:2:67:96 6:1:1:65:96\n';
  await expect(await open(list)).toHaveAttribute('data-hidden-bars', '0');
  await page.locator('dialog.mls-panel').evaluate((d: HTMLDialogElement) => d.close());
  await expect(page.locator('dialog.mls-panel')).toHaveCount(0);
  const roll = await open('  offset -2bars\n' + list);
  await expect(roll).toHaveAttribute('data-hidden-bars', '2');
  expect(await roll.evaluate((d: any) => d.mlsDebug.model().notes.length)).toBe(6);   // the hidden ones are there to edit
  expect(await roll.evaluate((d: any) => d.mlsDebug.endTick() / 4_000_000)).toBeGreaterThanOrEqual(6);
});
