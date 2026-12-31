import fs from 'node:fs';
import path from 'node:path';
import { expect, test } from '@playwright/test';
import { chooseMenu } from '../../web/tests/support';
import {
  answer, at, becomes, becomesRow, bytesOf, command, editor, fileText, grid, inView, isHeard, isThere, keys, listen, newFolder, onDisk, openTracker, panel,
  picks, put, readWav, rowsOf, songOf, songText, startSong, startWith, status, tool, trackerServer, undoGivesBack, window_, write,
} from './tracker-support';

// Patterns, orders, channels, samples, instruments, envelopes, tunings and plugins: every change is checked in the text of the file and taken back with one Undo.
trackerServer();

/** The fixture `two` with instruments: every sample is one, so there are maps and envelopes. */
async function withInstruments(page: Parameters<typeof startWith>[0]) {
  const file = await startWith(page), side = await panel(page, 'Instrument');
  await side.getByRole('button', { name: 'Use instruments' }).click();
  await becomes(() => fileText(file), /^instrument 1/m);
  return { file, side };
}

test('W-UI-30 a pattern is added, copied, made shorter after a question, and deleted', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file);
  await command(page, 'Pattern', 'Add a pattern…');
  await answer(page, 'Add a pattern', { Rows: '8', Name: 'Break' });
  await becomes(() => fileText(file), 'pattern 2 "Break" rows 8');
  await undoGivesBack(page, () => fileText(file), before);
  await at(page, 0, 1);
  await command(page, 'Pattern', 'Duplicate the pattern');
  await becomes(() => fileText(file), /^pattern 2 /m);
  expect(rowsOf(await fileText(file), 2)).toEqual(rowsOf(before, 0));
  await undoGivesBack(page, () => fileText(file), before);
  await command(page, 'Pattern', 'Change the length…');
  await window_(page, 'Change the length').getByLabel('Rows', { exact: true }).fill('8');   // the question that follows has the same title
  await window_(page, 'Change the length').getByRole('button', { name: 'OK', exact: true }).click();
  const question = window_(page, 'Change the length');
  await expect(question).toContainText('3 cells in the 8 rows');   // row 8 has two cells and row 12 one
  await question.getByRole('button', { name: 'Cancel' }).click();
  expect(await fileText(file)).toBe(before);
  await command(page, 'Pattern', 'Change the length…');
  await window_(page, 'Change the length').getByLabel('Rows', { exact: true }).fill('8');   // the question that follows has the same title
  await window_(page, 'Change the length').getByRole('button', { name: 'OK', exact: true }).click();
  await question.getByRole('button', { name: 'Change the length' }).click();
  await becomes(() => fileText(file), 'pattern 0 "A" rows 8');
  await undoGivesBack(page, () => fileText(file), before);
  await command(page, 'Pattern', 'Delete the pattern');
  await expect.poll(async () => /^pattern 0 /m.test(await fileText(file))).toBe(false);
  await undoGivesBack(page, () => fileText(file), before);
});

test('W-UI-31 orders: drag, repeat, make unique and a second list', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file), orders = editor(page).getByRole('listbox', { name: 'Orders' }).getByRole('option');
  const [first, second] = [(await orders.nth(0).boundingBox())!, (await orders.nth(1).boundingBox())!];
  await page.mouse.move(first.x + 20, first.y + first.height / 2);
  await page.mouse.down();
  await page.mouse.move(second.x + 20, second.y + second.height / 2 + 2, { steps: 5 });
  await page.mouse.up();
  await becomes(() => fileText(file), /^sequence[^\n]*\{ 1 0 \}/m);
  await undoGivesBack(page, () => fileText(file), before);
  await orders.nth(0).click();
  await tool(page, 'Order menu').click();
  await chooseMenu(page, 'Repeat orders');
  await becomes(() => fileText(file), '{ 0 0 1 }');
  await orders.nth(1).click();
  await tool(page, 'Order menu').click();
  await chooseMenu(page, 'Make unique');
  await becomes(() => fileText(file), /\{ 0 2 1 \}/);
  expect(rowsOf(await fileText(file), 2)).toEqual(rowsOf(before, 0));
  await tool(page, 'Order menu').click();
  await chooseMenu(page, 'Add a sequence…');
  await answer(page, 'Add a sequence', { Name: 'Menu' });
  await becomes(() => fileText(file), /^sequence 2 "Menu"/m);
  for (let i = 0; i < 3; i++) { await grid(page).focus(); await page.keyboard.press('Control+z'); }
  await expect.poll(() => fileText(file)).toBe(before);
});

test('W-UI-32 a channel is added and the lanes of the block follow', async ({ page }) => {
  // the music stands in the song itself here; the lists of a song cannot follow a change in a file, and then the editor says so
  const folder = newFolder('two'), music = fs.readFileSync(onDisk(`${folder}/two.ampletracker`), 'utf8').trimEnd().replaceAll('"samples/', `"${folder}/samples/`);
  const inSong = music.split('\n').map((l) => `  ${l}`).join('\n');
  await startSong(page, songOf(`lanes lane1=3\nsource {\n${inSong}\n}`));
  await openTracker(page, 't');
  const followed = await songText();
  await editor(page).getByRole('button', { name: 'Channel 1 Lead' }).click();
  await chooseMenu(page, 'Add a channel…');
  await answer(page, 'Add a channel', { 'Number (empty: behind the last)': '1', Name: 'New' });
  await becomes(songText, 'lanes lane1=4');
  await undoGivesBack(page, songText, followed);
});

test('W-UI-32b a channel of a file is added, named, moved and deleted, and the editor says that songs keep their own lanes', async ({ page }) => {
  const file = await startWith(page, 'two', { body: 'lanes lane1=3' }), before = await fileText(file), song = await songText();
  await editor(page).getByRole('button', { name: 'Channel 1 Lead' }).click();
  await chooseMenu(page, 'Add a channel…');
  await answer(page, 'Add a channel', { 'Number (empty: behind the last)': '1', Name: 'New' });
  await becomes(() => fileText(file), 'channel 1 "New"');
  await expect(status(page)).toContainText('check them');
  expect(await songText()).toBe(song);
  await undoGivesBack(page, () => fileText(file), before);
  const name = editor(page).getByRole('button', { name: 'Channel 1 Lead' }), box = (await name.boundingBox())!;
  const to = (await editor(page).getByRole('button', { name: 'Channel 2 Bass' }).boundingBox())!;
  await page.mouse.move(box.x + 10, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(to.x + to.width / 2, box.y + box.height / 2, { steps: 6 });
  await page.mouse.up();
  await becomes(() => fileText(file), 'channel 1 "Bass"');
  await becomesRow(file, 0, '1 C-4 02 v32 | 2 C-5 01 v64');
  await undoGivesBack(page, () => fileText(file), before);
  await at(page, 0, 4);   // only the heads in view are there
  await editor(page).getByRole('button', { name: 'Channel 4 Empty' }).click();
  await chooseMenu(page, 'Delete the channel');
  await expect.poll(async () => (await fileText(file)).includes('channel 4')).toBe(false);
  await undoGivesBack(page, () => fileText(file), before);
});

test('W-UI-33 tempo, three rows per beat and swing', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file), side = await panel(page, 'Song');
  await put(page, side, 'Tempo', '132');
  await becomes(() => fileText(file), 'tempo 132');
  await undoGivesBack(page, () => fileText(file), before);
  await put(page, side, 'Rows per beat', '3');
  await becomes(() => fileText(file), /rows-per-beat 3/);
  await put(page, side, 'Swing, a weight per row', '120 80');
  await becomes(() => fileText(file), /swing [^\n]*120/);
});

test('W-UI-34 a pattern and an instrument of another module come in with new numbers', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file), other = newFolder('turns');
  await picks(page, `${other}/turns.ampletracker`);
  await command(page, 'Pattern', 'Take from another module…');
  await answer(page, 'Take from another module', { 'Patterns (0+2..4, empty: none)': '0' });
  await becomes(() => fileText(file), /^pattern 2 /m);
  const after = await fileText(file);
  expect(after).toMatch(/^sample 4 /m);
  const sample = /^sample 4 "[^"]*" file "([^"]+)"/m.exec(after)![1];
  expect(isThere(`${path.dirname(file)}/${sample}`)).toBe(true);
  expect(JSON.stringify(rowsOf(after, 2))).toMatch(/ 0[4-9] /);
  expect(rowsOf(after, 0)).toEqual(rowsOf(before, 0));
});

test('W-UI-35 clean up takes only what nothing uses', async ({ page }) => {
  const file = await startWith(page);
  await command(page, 'Pattern', 'Add a pattern…');
  await answer(page, 'Add a pattern', { Rows: '16', Name: 'Unused' });
  await becomes(() => fileText(file), '"Unused"');
  const before = await fileText(file);
  await command(page, 'Song', 'Clean up…');
  await expect(window_(page, 'Clean up')).toContainText('Patterns that nothing uses: 2.');
  await expect(window_(page, 'Clean up')).toContainText('Samples: all are used.');
  await answer(page, 'Clean up', {});
  await expect.poll(async () => (await fileText(file)).includes('Unused')).toBe(false);
  for (const kept of ['pattern 0 "A"', 'pattern 1 "B"', 'sample 3 "tick"']) expect(await fileText(file)).toContain(kept);
  await undoGivesBack(page, () => fileText(file), before);
});

test('W-UI-36 a sample from the project and one from bars of the song, and no file is written over', async ({ page }) => {
  const more = 'midi-clip line at 1 for 1 {\n  notes "1:0:4:60:100"\n}\n\nsynth tone {\n  from line.notes -> notes\n}';
  const file = await startWith(page, 'two', { more }), folder = path.dirname(file), side = await panel(page, 'Sample');
  write('elsewhere/pluck.wav', fs.readFileSync(onDisk(`${folder}/samples/tick.wav`)));
  const old = Buffer.from(bytesOf(`${folder}/samples/pluck.wav`));
  await picks(page, 'elsewhere/pluck.wav');
  await side.getByRole('button', { name: 'Load a sample' }).click();
  await window_(page, 'Load a sample').getByRole('button', { name: 'As a new sample' }).click();
  await becomes(() => fileText(file), /^sample 4 "pluck/m);
  expect(Buffer.compare(bytesOf(`${folder}/samples/pluck.wav`), old)).toBe(0);
  const list = window_(page, 'The block that sounds'), refused = window_(page, 'Making the sample: that did not work');
  // a sound that cannot be made says why, and that stays until it is read
  await page.route('**/api/tracker/song', (route) => (route.request().postDataJSON()?.action === 'bars'
    ? route.fulfill({ status: 422, json: { title: 'The bars have no sound.' } }) : route.fallback()));
  await side.getByRole('button', { name: 'Sample from the song' }).click();
  await list.getByRole('listbox').selectOption('tone');
  await list.getByRole('button', { name: 'OK' }).click();
  await answer(page, 'Sample from the song', { 'First bar': '1', Bars: '1' });
  await expect(refused).toContainText('The bars have no sound.');
  await refused.getByRole('button').click();
  await expect(refused).toHaveCount(0);
  await page.unroute('**/api/tracker/song');
  await side.getByRole('button', { name: 'Sample from the song' }).click();
  await list.getByRole('listbox').selectOption('tone');
  await list.getByRole('button', { name: 'OK' }).click();
  await answer(page, 'Sample from the song', { 'First bar': '1', Bars: '1' });
  await window_(page, 'Load a sample').getByRole('button', { name: 'As a new sample' }).click({ timeout: 30_000 });
  await becomes(() => fileText(file), /^sample 5 "tone-1/m);
  const made = /^sample 5 "[^"]*" file "([^"]+)"/m.exec(await fileText(file))![1];
  expect(readWav(bytesOf(`${folder}/${made}`)).frames).toBe(84_672);
});

test('W-UI-37 a recording becomes a sample, and without a microphone nothing is written', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file), side = await panel(page, 'Sample');
  await page.evaluate(() => { navigator.mediaDevices.getUserMedia = async () => { throw new DOMException('No microphone', 'NotFoundError'); }; });
  await side.getByRole('button', { name: 'Record a sample' }).click();
  await page.waitForTimeout(500);
  expect(await fileText(file)).toBe(before);
  await page.keyboard.press('Escape');
  // the recorder of the Studio gives its WAV here; what it records itself is tested with the recorder
  await inView(page, `v => { v.page.record = async (use) => use(new Uint8Array(${JSON.stringify(Array.from(bytesOf(`${path.dirname(file)}/samples/tick.wav`)))})); }`);
  await side.getByRole('button', { name: 'Record a sample' }).click();
  await window_(page, 'Load a sample').getByRole('button', { name: 'As a new sample' }).click();
  await becomes(() => fileText(file), /^sample 4 "recording/m);
});

test('W-UI-38 a loop is dragged and typed, and a wrong frame goes back', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file), side = await panel(page, 'Sample');
  await side.getByLabel('Sample', { exact: true }).selectOption('2');
  await put(page, side, 'Loop start', '20');
  await becomes(() => fileText(file), 'loop 20..200');
  await undoGivesBack(page, () => fileText(file), before);
  const start = side.getByLabel('Loop start', { exact: true });
  await expect(start).toHaveValue('0');
  await start.fill('400');
  await start.press('Enter');
  await page.waitForTimeout(600);
  expect(await fileText(file)).toBe(before);
  await start.press('Escape');
  await expect(start).toHaveValue('0');
  // the end of the loop by its handle, with the keys of the wave: Ctrl and an arrow move the handle that was taken last
  await inView(page, "v => { v.panels.get('Sample').wave.element.scrollIntoView({ block: 'center' }); }");
  const box = (await inView<{ x: number; y: number; w: number; frames: number }>(page, `v => { const p = v.panels.get('Sample'), b = p.wave.element.getBoundingClientRect();
    return { x: b.x, y: b.y, w: b.width, frames: v.controller.module.samples[1].frames }; }`));
  const x = Math.min(box.x + box.w * 200 / box.frames, box.x + box.w - 2);   // the loop may end at the very edge
  await page.mouse.move(x, box.y + 20);
  await page.mouse.down();
  await page.mouse.move(x - box.w * 40 / box.frames, box.y + 20, { steps: 4 });
  await page.mouse.up();
  await becomes(() => fileText(file), /loop 0\.\.1[4-8]\d/);
  await undoGivesBack(page, () => fileText(file), before);
});

test('W-UI-39 crop, reverse, normalize and a drawn wave make new files, and Undo names the old one again', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file), folder = path.dirname(file), side = await panel(page, 'Sample');
  const old = Buffer.from(bytesOf(`${folder}/samples/pluck.wav`)), frames = readWav(old).frames;
  const nameNow = async () => /^sample 1 "pluck" file "([^"]+)"/m.exec(await fileText(file))![1];
  for (const button of ['Reverse', 'Normalize'] as const) {
    await side.getByRole('button', { name: button, exact: true }).click();
    await expect.poll(nameNow).not.toBe('samples/pluck.wav');
    const made = await nameNow();
    expect(readWav(bytesOf(`${folder}/${made}`)).frames).toBe(frames);
    await undoGivesBack(page, () => fileText(file), before);
  }
  await side.getByRole('button', { name: 'Reverse', exact: true }).click();
  await expect.poll(nameNow).not.toBe('samples/pluck.wav');
  const back = readWav(bytesOf(`${folder}/${await nameNow()}`)), was = readWav(old);
  expect(back.at(0, 0)).toBeCloseTo(was.at(frames - 1, 0), 6);
  await undoGivesBack(page, () => fileText(file), before);
  await inView(page, "v => { v.panels.get('Sample').wave.select(10, 60); }");
  await side.getByRole('button', { name: 'Crop', exact: true }).click();
  await expect.poll(nameNow).not.toBe('samples/pluck.wav');
  expect(readWav(bytesOf(`${folder}/${await nameNow()}`)).frames).toBe(50);
  await undoGivesBack(page, () => fileText(file), before);
  await side.getByRole('button', { name: 'Draw', exact: true }).click();
  const box = await inView<{ x: number; y: number; w: number }>(page, `v => {
    const e = v.panels.get('Sample').wave.element;
    e.scrollIntoView({ block: 'nearest' });
    const b = e.getBoundingClientRect();
    return { x: b.x, y: b.y, w: b.width };
  }`);
  await page.mouse.move(box.x + 30, box.y + 10);
  await page.mouse.down();
  await page.mouse.move(box.x + 60, box.y + 30, { steps: 3 });
  await page.mouse.up();
  await expect.poll(nameNow).not.toBe('samples/pluck.wav');
  await undoGivesBack(page, () => fileText(file), before);
  expect(Buffer.compare(bytesOf(`${folder}/samples/pluck.wav`), old)).toBe(0);
});

test('W-UI-40 keys are mapped to another sample, and what the next note does is chosen', async ({ page }) => {
  const { file, side } = await withInstruments(page), before = await fileText(file);
  await command(page, 'Instrument', 'Map keys to a sample…');
  await answer(page, 'Map keys to a sample', { 'From key': 'C-3', 'To key': 'B-3', 'Sample (empty: as it is)': '3' });
  await becomes(() => fileText(file), 'map C-3..B-3 = 3');
  await undoGivesBack(page, () => fileText(file), before);
  await put(page, side, 'The next note', 'continue');
  await becomes(() => fileText(file), /nna continue/);
  await undoGivesBack(page, () => fileText(file), before);
  // the keys of the picture: a drag over some of them asks what they play
  await side.getByLabel('Keys of the instrument').focus();
  await keys(page, 'Shift+ArrowRight', 'Shift+ArrowRight', 'Enter');
  await expect(window_(page, 'Map keys to a sample').getByLabel('To key')).toHaveValue('D-5');
  await page.keyboard.press('Escape');
});

test('W-UI-41 envelope points are added, moved and deleted in order, with hold and carry', async ({ page }) => {
  const { file } = await withInstruments(page), side = await panel(page, 'Envelope');
  const draw = side.getByLabel('Volume envelope', { exact: true });
  await draw.focus();
  await keys(page, 'Insert');
  await becomes(() => fileText(file), /volume-envelope[^\n]* 0:64/);
  await draw.focus();
  await keys(page, 'Insert');
  await expect(side).toContainText('Point 1 of 2');
  await becomes(() => fileText(file), /volume-envelope[^\n]* 0:64 \d+:64/);   // the panel shows the point before the file has it
  const before = await fileText(file);
  await draw.focus();
  await keys(page, 'PageDown', 'ArrowDown');
  await becomes(() => fileText(file), /:63/);
  await undoGivesBack(page, () => fileText(file), before);
  await draw.focus();
  await keys(page, 'PageDown');
  for (let i = 0; i < 40; i++) await page.keyboard.press('Shift+ArrowLeft');   // it cannot pass the point before it
  await page.waitForTimeout(600);
  const ticks = [.../volume-envelope[^{\n]*\{([^}]*)\}/.exec(await fileText(file))![1].matchAll(/(\d+):/g)].map((m) => Number(m[1]));
  expect(ticks).toEqual([...ticks].sort((a, b) => a - b));
  expect(new Set(ticks).size).toBe(ticks.length);
  await side.getByRole('button', { name: 'Hold from this point' }).click();
  await becomes(() => fileText(file), /sustain/);
  await side.getByLabel('Carry', { exact: true }).check();
  await becomes(() => fileText(file), /carry/);
  await draw.focus();
  await keys(page, 'PageDown', 'Delete');
  await expect(side).toContainText('Point 1 of 1');
});

test('W-UI-42 a Scala file with 19 steps becomes a tuning of an instrument, and a wrong one is refused with its line', async ({ page }) => {
  const { file } = await withInstruments(page), side = await panel(page, 'Tuning'), before = await fileText(file);
  const steps = Array.from({ length: 19 }, (_, i) => ` ${((i + 1) * 1200 / 19).toFixed(6)}`);
  const open = async (name: string, text: string) => {
    const chooser = page.waitForEvent('filechooser');
    await side.getByRole('button', { name: 'Open a Scala file' }).click();
    await (await chooser).setFiles({ name, mimeType: 'text/plain', buffer: Buffer.from(text) });
  };
  await open('wrong.scl', '! wrong.scl\n!\nWrong\n 3\n!\n 100.0\n noise\n 1200.0\n');
  await expect(editor(page).locator('.tkstatus')).toContainText(/line \d/i);
  expect(await fileText(file)).toBe(before);
  await open('nineteen.scl', `! nineteen.scl\n!\nNineteen\n 19\n!\n${steps.join('\n')}\n`);
  await becomes(() => fileText(file), /^tuning 1 "nineteen"/m);
  await side.getByRole('button', { name: 'Give the instrument a tuning' }).click();
  await answer(page, 'Give the instrument a tuning', { Tuning: '1' });
  await expect(side).toContainText('Used by instrument 1.');
});

test('W-UI-43 a dial of an FM sound changes one number, and it sounds', async ({ page }) => {
  const folder = newFolder('two'), file = `${folder}/two.ampletracker`;
  const text = fs.readFileSync(onDisk(file), 'utf8').replace(/^sample 1 .*$/m, 'sample 1 "bell" opl 21 31 4F 00 F2 D2 52 73 00 00 06 00');
  fs.writeFileSync(onDisk(file), text);
  await startWith(page, 'tiny', { open: false });
  await listen(page);
  await openTracker(page, file);
  const side = await panel(page, 'Sample'), dial = side.getByRole('slider', { name: 'both feedback', exact: true });
  await expect(dial).toHaveAttribute('aria-valuenow', '3');
  await dial.focus();
  await page.keyboard.press('ArrowRight');
  await becomes(() => fileText(file), 'opl 21 31 4F 00 F2 D2 52 73 00 00 08 00');
  await undoGivesBack(page, () => fileText(file), text);
  await tool(page, 'Play song').click();
  await isHeard(page);
  await keys(page, 'F8');
});

test('W-UI-44 a plugin slot says that a browser cannot play it, and the block sets whether it plays @quarantine', async ({ page }) => {
  await startWith(page, 'plug');
  const before = await songText(), side = await panel(page, 'Plugins');
  await expect(side).toContainText('In this editor the slot is silent.');
  await side.getByLabel('Plugin plays').uncheck();
  await becomes(songText, /plugin\d+\.enabled off/);
  await undoGivesBack(page, songText, before);
  await side.getByRole('slider', { name: 'Plugin mix', exact: true }).focus();
  await page.keyboard.press('ArrowLeft');
  await becomes(songText, /plugin\d+\.mix 99 ?%/);
  await undoGivesBack(page, songText, before);
});

test('W-UI-65 the length of a tick is chosen in Compatibility and is a line of the block', async ({ page }) => {
  await startWith(page);
  const before = await songText(), side = await panel(page, 'Compatibility'), ticks = side.getByLabel('Length of a tick');
  await expect(ticks).toHaveValue('exact');
  await expect(side).toContainText('slowly runs ahead');
  await ticks.selectOption('openmpt');
  await becomes(songText, /^\s*ticks openmpt$/m);
  await undoGivesBack(page, songText, before);
  await expect(ticks).toHaveValue('exact');
});
