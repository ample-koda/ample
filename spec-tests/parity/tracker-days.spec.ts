import { createHash } from 'node:crypto';
import fs from 'node:fs';
import { expect, Page, test } from '@playwright/test';
import { api, chooseMenu, node } from '../../web/tests/support';
import {
  answer, at, becomes, becomesRow, bytesOf, command, dropFiles, editor, fileText, grid, isHeard, isSilent, keys, listen, moduleBytes, onDisk, openExport, openTracker, panel, picks, putSong, record,
  rowsOf, saved, songText, startSong, startWith, tool, trackerServer, unzip, window_, write,
} from './tracker-support';

// Three days with the tracker (plan/tracker/WORKFLOWS.md section 13): a person goes through each without a stop. The twins of S-UI-61 to S-UI-63.
trackerServer();
test.describe.configure({ timeout: 180_000 });

const hash = (bytes: Uint8Array) => createHash('sha256').update(bytes).digest('hex');
/** The card menu of a block: what a tracker can do stands under Block tools. */
async function cardMenu(page: Page, block: string, ...labels: string[]) {
  await page.keyboard.press('Escape');
  await node(page, block).click({ button: 'right', position: { x: 20, y: 10 } });
  await chooseMenu(page, 'Block tools', ...labels);
}
/** Writes a whole new text of the song that is open, as the source editor does. */
async function writeSong(page: Page, change: (text: string) => string) {
  const next = change(await songText());
  await putSong(next);
  await expect.poll(async () => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(next);
}
/** Waits until the page has the song the server has: a change that waits for its answer is in the file first, and the editor of a block opens from the page. */
const pageHasSong = (page: Page) => expect.poll(async () => await page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text) === await songText(), { timeout: 60_000 }).toBe(true);
const closeEditor = (page: Page) => page.evaluate(async () => { await (await import('/app/tracker.js' as string)).closeTracker(); });
const errors = (page: Page): Promise<string[]> => page.evaluate(() => (window as any).AMPLE_STATE.doc.diagnostics
  .filter((d: any) => d.severity === 'error').map((d: any) => `${d.code ?? d.id} ${d.line}`));

test('W-UI-61 the old module', async ({ page }) => {
  test.setTimeout(300_000);   // 25 minutes of music on 64 channels: a Debug server reads that for ten seconds and more, twice for the import
  const original = moduleBytes('big');
  await startSong(page, 'composition "host" { ample 4  tempo 125  master-seed 1 }\n\nmaster out {\n}\n');
  await dropFiles(page, { name: 'x.it', bytes: original });
  const ask = window_(page, 'Import a tracker module');
  await ask.getByRole('radio', { name: 'Play the original' }).check();
  await ask.getByRole('button', { name: 'Import' }).click();
  await expect(page.locator('#toast')).toContainText('Taking x.it into the project');
  await expect.poll(songText, { timeout: 120_000 }).toMatch(/^tracker (\S+)/m);
  const block = /^tracker (\S+)/m.exec(await songText())![1], file = /file "?([^"\s]+\.it)"?/.exec(await songText())![1];
  await listen(page);
  await pageHasSong(page);
  await openTracker(page, block);
  await tool(page, 'Play song').click();
  await isHeard(page);
  await tool(page, 'Stop').click();
  await isSilent(page);
  // a lane of its own for channel 3, with a reverb on it
  await editor(page).getByRole('button', { name: /^Channel 3\b/ }).first().click();
  await chooseMenu(page, 'Give this channel a lane');
  await expect.poll(songText, { timeout: 60_000 }).toContain('lanes lane1="c3"');   // the channel has a name, and that is what is written; the server reads the big module again first
  await closeEditor(page);
  await writeSong(page, (text) => `${text.trimEnd()}\n\nreverb room {\n  from ${block}.lane1 -> audio\n}\n`);
  expect(await errors(page)).toEqual([]);
  // mute channel 5 and two semitones up, both in the block
  await writeSong(page, (text) => text.replace('lanes lane1="c3"', 'lanes lane1="c3"\n  mute 5\n  pitch 2'));
  expect(await errors(page)).toEqual([]);
  // editable: the block gets a text, and the file that was dropped stays as it was
  await cardMenu(page, block, 'Make it editable');
  await expect.poll(songText, { timeout: 120_000 }).toMatch(/file "?[^"\s]+\.ampletracker"?/);
  const text = /file "?([^"\s]+\.ampletracker)"?/.exec(await songText())![1], before = await fileText(text);
  expect(hash(bytesOf(file))).toBe(hash(original));
  await pageHasSong(page);
  await openTracker(page, block);
  await tool(page, 'Play song').click();
  await isHeard(page);
  if (await tool(page, 'Follow').getAttribute('aria-pressed') === 'true') await tool(page, 'Follow').click();
  await record(page);
  await at(page, 2, 4);
  await keys(page, 'z');
  await expect.poll(async () => rowsOf(await fileText(text))[2] ?? '').toMatch(/4 C-4 /);
  await isHeard(page);
  await tool(page, 'Stop').click();
  // the way out: nothing but the note is different, and the original is the file that was dropped
  const it = await openExport(page);
  await it.getByLabel('Export as').selectOption('it');
  await expect(it).toContainText('Nothing is lost.');
  await it.getByRole('button', { name: 'Close' }).click();
  await grid(page).focus();
  await page.keyboard.press('Control+z');
  await expect.poll(() => fileText(text)).toBe(before);
  await closeEditor(page);
  await openTracker(page, file);
  const old = await openExport(page);
  await old.getByLabel('Export as').selectOption('original');
  const back = await saved(page, () => old.getByRole('button', { name: 'Export', exact: true }).click());
  expect(hash(back.bytes)).toBe(hash(original));
});

test('W-UI-62 the new tune', async ({ page }) => {
  await startSong(page, 'composition "tune" { ample 4  tempo 125  master-seed 1 }\n\nmaster out {\n}\n');
  await api('/api/project/new', { method: 'POST', body: { kind: 'tracker', name: 'new', folder: 'tunes' } });
  const file = 'tunes/new.ampletracker', samples = [moduleSample('pluck'), moduleSample('saw')];
  write('sounds/pluck.wav', samples[0]);
  write('sounds/saw.wav', samples[1]);
  await openTracker(page, file);
  const side = await panel(page, 'Sample');
  for (const name of ['pluck', 'saw']) {
    await picks(page, `sounds/${name}.wav`);
    await side.getByRole('button', { name: 'Load a sample' }).click();
    await window_(page, 'Load a sample').getByRole('button', { name: 'As a new sample' }).click();
    await becomes(() => fileText(file), new RegExp(`^sample \\d+ "${name}`, 'm'));
  }
  // a pattern of 32 rows and one more, by the keyboard: a lead and a bass
  await command(page, 'Pattern', 'Change the length...');
  await window_(page, 'Change the length').getByLabel('Rows').fill('32');
  await window_(page, 'Change the length').getByRole('button', { name: 'OK' }).click();
  await becomes(() => fileText(file), /^pattern 0 [^\n]*rows 32/m);
  await editor(page).getByRole('textbox', { name: 'Step', exact: true }).fill('4');
  await keys(page, 'Enter');
  await editor(page).getByRole('textbox', { name: 'Instrument', exact: true }).fill('2');
  await keys(page, 'Enter');
  await record(page);
  await at(page, 0, 1);
  await keys(page, 'z', 'c', 'b', 'm', 'z', 'c', 'b', 'm');
  await editor(page).getByRole('textbox', { name: 'Instrument', exact: true }).fill('3');
  await keys(page, 'Enter');
  await at(page, 0, 2);
  await keys(page, 'z', 'z', 'b', 'b', 'z', 'z', 'b', 'b');
  await becomesRow(file, 28, '1 B-4 02 | 2 G-4 03');
  // a copy whose bass is five semitones higher
  await command(page, 'Pattern', 'Duplicate the pattern');
  await becomes(() => fileText(file), /^pattern 1 /m);
  await page.evaluate(async () => { (await import('/app/tracker.js' as string)).trackerInfo().view.goTo({ pattern: 1, row: 0, channel: 1 }); });
  await at(page, 0, 2);
  await keys(page, 'Control+a');   // the channel
  for (let i = 0; i < 5; i++) await page.keyboard.press('Control+ArrowUp');
  await becomesRow(file, 28, '1 B-4 02 | 2 C-5 03', 1);
  await becomesRow(file, 28, '1 B-4 02 | 2 G-4 03', 0);
  // the order 0 0 1 0
  await writeOrders(page, file);
  // in the song, next to drums, with the tempo of the song
  await closeEditor(page);
  await writeSong(page, () => ['composition "tune" { ample 4  tempo 125  master-seed 1 }', '', 'tracker tune {', `  file "${file}"`, '  tempo song', '}', '',
    'drums kit at 1 for 4 {', '  pattern "kick:x...x...x...x..."', '}', '', 'mixer both {', '  from tune.audio -> audio1', '  from kit.audio -> audio2', '}', '',
    'master out {', '  from both.audio -> audio', '}', ''].join('\n'));
  expect(await errors(page)).toEqual([]);
  const frames = () => page.evaluate(async () => {
    const s = await import('/app/store.js' as string), a = await import('/app/api.js' as string);
    await s.build();
    const got = await fetch(`/api/takes/${encodeURIComponent(s.S.build.takes.tune)}/download?format=wav`, { headers: { 'X-Ample-Token': a.getToken() } });
    const all = new Uint8Array(await got.arrayBuffer());
    const sum = await crypto.subtle.digest('SHA-256', all);
    return { size: all.length, sum: [...new Uint8Array(sum)].join(',') };
  });
  const slow = await frames();
  await writeSong(page, (text) => text.replace('tempo 125', 'tempo 132'));
  const fast = await frames();
  expect(fast.size / slow.size).toBeCloseTo(125 / 132, 2);
  // away and back: the same text and the same sound
  const [song, tune] = [await songText(), await fileText(file)];
  expect((await api('/api/doc/save', { method: 'POST', body: { path: 'song.amplet' } })).version).toBeTruthy();
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  expect([await songText(), await fileText(file)]).toEqual([song, tune]);
  expect((await frames()).sum).toBe(fast.sum);
});

/** The orders 0 0 1 0 by the keys of the list and its menu: Insert repeats the order that is chosen, the menu asks which pattern. */
async function writeOrders(page: Page, file: string) {
  const list = editor(page).getByRole('listbox', { name: 'Orders' });
  for (const now of [2, 3]) {
    await list.focus();
    await keys(page, 'Home', 'Insert');
    await expect(list.getByRole('option')).toHaveCount(now);
  }
  await list.focus();
  await keys(page, 'End', 'Shift+F10');
  await chooseMenu(page, 'Insert an order...');
  await answer(page, 'Insert an order', { 'Pattern (-1 skip, -2 end)': '1' });
  await becomes(() => fileText(file), /^sequence[^\n]*\{ 0 0 1 0 \}/m);
}

const moduleSample = (name: string) => fs.readFileSync(new URL(`../tracker-block/fixtures/samples/${name}.wav`, import.meta.url));

test('W-UI-63 the coder', async ({ page }) => {
  const text = (row12: string) => `composition "code" { ample 4  tempo 125  master-seed 1 }

helper riff(Notes n) -> Notes { return n |> transpose(+12) }

tracker t {
  source {
    tracker 1
    format it
    speed 6  tempo 125
    channel 1 "Lead"
    channel 2 "Bass"
    sample 1 "bell" opl 21 31 4F 00 F2 D2 52 73 00 00 06 00
    pattern 0 "A" rows 16 {
       0  1 C-5 01
      12  ${row12}
    }
    pattern 1 "B" rows 16 {
       0  1 G-5 01
    }
    fill pattern 0 channel 2 rows 0..15 instrument 1 = riff(chords("C"))
    sequence 1 { 0 1 }
  }
}

master out {
  from t.audio -> audio
}
`;
  // the grid says what it takes: this line is the twelfth row of the pattern and holds a note that does not exist
  const wrong = text('1 H-5 01');
  await startSong(page, wrong);
  const line = wrong.split('\n').findIndex((l) => l.includes('H-5')) + 1;
  await expect.poll(() => errors(page)).toContainEqual(expect.stringMatching(new RegExp(` ${line}$`)));
  await writeSong(page, () => text('1 E-5 01'));
  await expect.poll(() => errors(page)).toEqual([]);
  // to a file, and open it as a grid
  await cardMenu(page, 't', 'Extract the music to a file');
  await becomes(songText, /file "?[^"\s]+\.ampletracker"?/);
  const file = /file "?([^"\s]+\.ampletracker)"?/.exec(await songText())![1];
  expect(await fileText(file)).toContain('fill pattern 0 channel 2 rows 0..15');
  await openTracker(page, 't');
  await tool(page, 'Pattern menu').click();
  await chooseMenu(page, 'Pattern', 'Bake every fill line');
  await expect.poll(async () => (await fileText(file)).includes('fill pattern')).toBe(false);
  expect(rowsOf(await fileText(file))[0]).toContain('2 G-6 01');
  // and back into the song
  await closeEditor(page);
  await cardMenu(page, 't', 'Keep the music in the song');
  await becomes(songText, /source \{/);
  expect(await songText()).toContain('1 E-5 01');
  expect(await errors(page)).toEqual([]);
  expect(fs.existsSync(onDisk(file))).toBe(true);
});
