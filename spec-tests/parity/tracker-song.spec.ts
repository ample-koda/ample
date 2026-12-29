import fs from 'node:fs';
import path from 'node:path';
import { BrowserContext, expect, Page, test } from '@playwright/test';
import { api, bottomTab, chooseMenu, node, openApp, ownServer } from '../../web/tests/support';
import {
  at, becomes, becomesRow, bytesOf, dropFiles, editor, fileText, files, grid, inView, isHeard, isSilent, isThere, keys, listen, moduleBytes, newFolder, onDisk,
  openTracker, panel, picks, plays, put, record, rowsOf, songOf, songText, startSong, startWith, status, tool, trackerServer, undoGivesBack, window_, write,
} from './tracker-support';

// The tracker block in a song: it comes in, it is placed and set, its lanes and channels, and what goes between the song and the module.
trackerServer();
const EMPTY = 'composition "host" { ample 4  tempo 125  master-seed 1 }\n\nmaster out {\n}\n';
const importWindow = 'Import a tracker module';

test('W-UI-01 a module on the board becomes a block that sounds, and the file is copied', async ({ page }) => {
  await startSong(page, EMPTY);
  const bytes = moduleBytes('tiny');
  await dropFiles(page, { name: 'tiny.it', bytes });
  const ask = window_(page, importWindow);
  await expect(ask).toContainText('4 channels, 1 pattern, 3 samples');
  await ask.getByRole('radio', { name: 'Play the original' }).check();
  await ask.getByRole('button', { name: 'Import' }).click();
  await becomes(songText, /tracker \w+/);
  const text = await songText(), file = /file "?(trackers\/[^"\s]+\.it)"?/.exec(text)![1], block = /^tracker (\S+)/m.exec(text)![1];
  expect(text).toMatch(new RegExp(`from ${block}\\.audio -> audio`));
  expect(Buffer.compare(bytesOf(file), Buffer.from(bytes))).toBe(0);
  await expect(node(page, block)).toBeVisible();
  await listen(page);
  await openTracker(page, block);
  await tool(page, 'Play song').click();
  await isHeard(page);
  await tool(page, 'Stop').click();
  await isSilent(page);
});

test('I-09 two modules that fall together are asked about one after the other', async ({ page }) => {
  await startSong(page, EMPTY);
  await dropFiles(page, { name: 'one.it', bytes: moduleBytes('tiny') }, { name: 'broken.it', bytes: new Uint8Array(40) }, { name: 'two.it', bytes: moduleBytes('two') });
  const ask = window_(page, importWindow);
  await expect(ask).toContainText('one.it');
  await ask.getByRole('button', { name: 'Import' }).click();
  await expect(ask).toContainText('two.it');   // the broken one says so itself and does not hold up the next
  await expect(ask).toHaveCount(1);
  await ask.getByRole('button', { name: 'Import' }).click();
  await expect.poll(async () => (await songText()).match(/^tracker /gm)?.length).toBe(2);
});

test('W-UI-02 a module is only looked at: a read-only bar, it plays, and the project gets no file', async ({ page }) => {
  await startSong(page, EMPTY);
  write('looked/tiny.it', moduleBytes('tiny'));
  const before = (await files()).sort();
  await listen(page);
  await openTracker(page, 'looked/tiny.it');
  await expect(editor(page).locator('.tknotice').first()).toContainText('This is the original file');
  await tool(page, 'Play song').click();
  await isHeard(page);
  await tool(page, 'Stop').click();
  expect((await files()).sort()).toEqual(before);
});

test('W-UI-03 Compatibility says what the file is, and another program can be heard without a change', async ({ page }) => {
  await startSong(page, EMPTY);
  write('looked/turns.it', moduleBytes('turns'));
  await openTracker(page, 'looked/turns.it');
  const side = await panel(page, 'Compatibility');
  await expect(side).toContainText(/: (sure|a guess)\./);
  await expect(side).toContainText('It plays by the rules');
  const before = Buffer.from(bytesOf('looked/turns.it'));
  await side.getByLabel('Hear it as').selectOption('schism');
  await tool(page, 'Play song').click();
  await plays(page);
  await tool(page, 'Stop').click();
  expect(Buffer.compare(bytesOf('looked/turns.it'), before)).toBe(0);
});

test('W-UI-04 another subsong of the block has its own length', async ({ page }) => {
  await startWith(page, 'subs', { open: false });
  const card = node(page, 't'), text = await songText();
  // the orders that the playlist draws for the block
  const spans = () => page.evaluate(async () => {
    const { trackerArrangement } = await import('/lib/tracker-host/arrangement.mjs' as string), store = await import('/app/store.js' as string);
    const source = await import('/app/tracker-source.js' as string), block = store.flat().nodes.find((n: any) => n.id === 't');
    return JSON.stringify((await trackerArrangement(await source.trackerState(block, block.params, { rate: 44100, bars: 8 }))).spans.map((s: any) => [s.at, s.pattern]));
  });
  const before = await spans();
  await card.click();
  await page.locator('#props [role="tab"][data-key="parameters"]').click();
  const box = page.locator('#props .prop', { hasText: 'subsong' }).locator('input').first();
  await box.fill('1');
  await box.press('Enter');
  await becomes(songText, /subsong 1/);
  await expect.poll(spans, { timeout: 15_000 }).not.toBe(before);
  await page.keyboard.press('Escape');
  await page.locator('#cv').focus();
  await page.keyboard.press('Control+z');
  await expect.poll(songText).toBe(text);
});

test('W-UI-05 the block starts at an order that is chosen in the editor', async ({ page }) => {
  await startWith(page);
  const before = await songText();
  await editor(page).getByRole('option', { name: 'Order 1' }).first().click();
  await tool(page, 'Order menu').click();
  await chooseMenu(page, 'Start the block here');
  await becomes(songText, 'start 1:0');
  await undoGivesBack(page, songText, before);
  await tool(page, 'Order menu').click();
  await chooseMenu(page, 'End the block here');
  await becomes(songText, /stop \d/);
});

test('W-UI-06 a block of 4 bars that goes round', async ({ page }) => {
  await startWith(page, 'tiny', { open: false });
  const { version } = await api('/api/doc?path=song.amplet');
  const made = await api('/api/doc/edits', { method: 'POST', body: { path: 'song.amplet', baseVersion: version, ops: [
    { type: 'setParts', block: 't', parts: [{ at: 1, length: 4, name: '' }] }, { type: 'setParameter', block: 't', name: 'end', value: 'loop' },
  ] } });
  expect(made.version, JSON.stringify(made).slice(0, 300)).toBeTruthy();
  const text = await songText();
  expect(text).toMatch(/tracker t at 1 for 4/);
  expect(text).toContain('end loop');
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await expect(node(page, 't')).toContainText('4');
});

test('W-UI-07 the message of a module is text, whatever is in it', async ({ page }) => {
  const file = await startWith(page, 'tiny', { open: false });
  await openTracker(page, file);
  const side = await panel(page, 'Message'), evil = '<img src=x onerror="window.tkEvil=1"><b>hi</b>';
  const before = await fileText(file);
  await side.getByLabel('Song message').fill(evil);
  await side.getByLabel('Names of samples and instruments').focus();
  await expect.poll(() => fileText(file)).not.toBe(before);
  await expect(side.getByLabel('Song message')).toHaveValue(evil);
  expect(await page.evaluate(() => [document.querySelectorAll('.tktracker img, .tktracker b img').length, (window as any).tkEvil ?? null])).toEqual([0, null]);
  await undoGivesBack(page, () => fileText(file), before);
});

test('W-UI-08 a sample that is not there: its place says so, and a picked file is copied next to the others', async ({ page }) => {
  const file = await startWith(page, 'tiny', { open: false }), folder = path.dirname(file);
  fs.rmSync(onDisk(`${folder}/samples/saw.wav`));
  write('elsewhere/saw.wav', fs.readFileSync(onDisk(`${folder}/samples/pluck.wav`)));
  await openTracker(page, file);
  const side = await panel(page, 'Compatibility');
  await expect(side).toContainText('saw');
  await picks(page, 'elsewhere/saw.wav');
  await side.getByRole('button', { name: 'Pick the file of sample 2' }).click();
  await expect(side).toContainText('Every sample is here');
  await expect.poll(async () => /sample 2 "saw" file "([^"]+)"/.exec(await fileText(file))?.[1]).not.toBe('samples/saw.wav');   // the text is saved a moment later
  const written = /sample 2 "saw" file "([^"]+)"/.exec(await fileText(file))![1];
  expect(isThere(`${folder}/${written}`)).toBe(true);
  expect(isThere('elsewhere/saw.wav')).toBe(true);
});

test('W-UI-09 a double click on order 1 is heard from its first row', async ({ page }) => {
  await startWith(page);
  await listen(page);
  await editor(page).getByRole('option', { name: 'Order 1, 1' }).or(editor(page).getByRole('option', { name: /^Order 1/ })).first().dblclick();
  await plays(page);
  await isHeard(page);
  expect(await inView<number>(page, 'v => v.controller.grid.pattern')).toBe(1);
  await keys(page, 'F8');
});

test('W-UI-10 a tracker on two places begins again at the second one', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));   // the tab is there only while its setting is on
  await startWith(page, 'tiny', { open: false, body: 'placements restart' });
  const { version } = await api('/api/doc?path=song.amplet');
  await api('/api/doc/edits', { method: 'POST', body: { path: 'song.amplet', baseVersion: version, ops: [
    { type: 'setParts', block: 't', parts: [{ at: 1, length: 1, name: '' }, { at: 3, length: 1, name: '' }] },
  ] } });
  expect(await songText()).toMatch(/at 1 for 1, 3 for 1/);
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await bottomTab(page, 'playlist');
  await expect(page.locator('.pl-clip[aria-label^="t,"]').first()).toBeVisible();
});

test('W-UI-11 an import takes the tempo over, and a block that follows the song says its tempo', async ({ page }) => {
  await startSong(page, EMPTY.replace('tempo 125', 'tempo 90'));
  await dropFiles(page, { name: 'tiny.it', bytes: moduleBytes('tiny') });
  const ask = window_(page, importWindow);
  await ask.getByLabel('Take the tempo of the module').check();
  await ask.getByRole('button', { name: 'Import' }).click();
  await becomes(songText, 'tempo 125');
  const block = /^tracker (\S+)/m.exec(await songText())![1];
  await openTracker(page, block);
  await expect(editor(page)).toContainText('tempo 125');
});

test('W-UI-12 a dial that is held while the song is checked does not jump back', async ({ page }) => {
  await startWith(page);
  const dial = editor(page).getByRole('slider', { name: 'Channel 1 gain', exact: true }), box = (await dial.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width / 2, box.y - 30, { steps: 4 });
  const held = Number(await dial.getAttribute('aria-valuenow'));
  expect(held).not.toBe(0);
  const { version, text } = await api('/api/doc?path=song.amplet');   // another window writes the song meanwhile
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text: `${text}# another line\n`, baseVersion: version } });
  await page.waitForTimeout(700);
  expect(Number(await dial.getAttribute('aria-valuenow'))).toBe(held);
  await page.mouse.up();
  await expect.poll(songText).toContain(`gain ${held} dB`);
  expect(await songText()).toContain('# another line');
});

test('W-UI-13 the playlist shows the patterns and the channels of a tracker', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));   // the tab is there only while its setting is on
  await startWith(page, 'two', { open: false });
  await bottomTab(page, 'playlist');
  await page.getByRole('button', { name: 'Open every line to show its chain' }).click();
  const rows = page.locator('.pl-notes');
  await expect(rows.first()).toBeAttached({ timeout: 15_000 });
  // two patterns of a bar each: the second begins at the second bar, half way
  const spans = await page.evaluate(async () => {
    const { trackerArrangement } = await import('/lib/tracker-host/arrangement.mjs' as string);
    const store = await import('/app/store.js' as string), source = await import('/app/tracker-source.js' as string);
    const block = store.flat().nodes.find((n: any) => n.id === 't');
    return (await trackerArrangement(await source.trackerState(block, block.params, { rate: 44100, bars: 2 }))).spans.map((s: any) => [s.at, s.pattern]);
  });
  expect(spans).toEqual([[0, 0], [1, 1]]);
});

test('W-UI-14 a channel gets a lane from its head, and the block an output', async ({ page }) => {
  await startWith(page);
  const before = await songText();
  await editor(page).getByRole('button', { name: 'Channel 3 Drum' }).click();
  await chooseMenu(page, 'Give this channel a lane');
  await becomes(songText, /lanes lane1=(3|"?Drum"?)/);
  await undoGivesBack(page, songText, before);
});

test('W-UI-15 mute is for the ear, and with "Also in the song" it is written', async ({ page }) => {
  await startWith(page);
  const before = await songText(), mute = tool(page, 'Mute channel 2');
  await mute.click();
  await expect(mute).toHaveAttribute('aria-pressed', 'true');
  expect(await inView<boolean>(page, 'v => v.heads.isSilent(2)')).toBe(true);
  expect(await songText()).toBe(before);
  await mute.click();
  await tool(page, 'Mute in song').click();
  await mute.click();
  await becomes(songText, 'mute 2');
  await undoGivesBack(page, songText, before);
});

test('W-UI-16 the pan dial of a head writes the channel section of the block', async ({ page }) => {
  await startWith(page);
  const before = await songText();
  await editor(page).getByRole('slider', { name: 'Channel 2 pan', exact: true }).focus();
  await page.keyboard.press('ArrowRight');
  await becomes(songText, /channel2\.pan 1\b/);
  await undoGivesBack(page, songText, before);
});

test('W-UI-17 a new tracker block and a new tracker file sound at once', async ({ page }) => {
  await startSong(page, EMPTY);
  const { version } = await api('/api/doc?path=song.amplet');
  await api('/api/doc/edit', { method: 'POST', body: { path: 'song.amplet', baseVersion: version, op: { type: 'addBlock', blockType: 'tracker', name: 'fresh', starter: true } } });
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await listen(page);
  await openTracker(page, 'fresh');
  await tool(page, 'Play song').click();
  await isHeard(page);
  await tool(page, 'Stop').click();
  const made = await api('/api/project/new', { method: 'POST', body: { kind: 'tracker', name: 'Night train' } });
  await openTracker(page, made.path ?? 'trackers/Night train.ampletracker');
  await expect(editor(page).locator('.tkcursor')).toHaveAttribute('aria-label', /C-5/);
});

test('W-UI-45 an instrument is played by a synth: three changes, one Undo', async ({ page }) => {
  await startWith(page);
  const before = await songText(), side = await panel(page, 'Instrument');
  await side.getByRole('button', { name: 'Play with an AMPLE block' }).click();
  await window_(page, 'Play with an AMPLE block').getByRole('button', { name: 'Synth' }).click();
  await becomes(songText, /^synth /m);
  const text = await songText();
  expect(text).toMatch(/note-lanes notes1=ins:1/);
  expect(text).toMatch(/from t\.notes1 -> notes/);
  // the synth stands beside the master: that is told in a window, and the change is there already
  await expect(window_(page, 'What does not come along')).toContainText('has no wire yet');
  await window_(page, 'What does not come along').getByRole('button', { name: 'OK' }).click();
  await undoGivesBack(page, songText, before);
});

test('W-UI-46 an instrument for notes of the song, and a sampler of it', async ({ page }) => {
  await startWith(page);
  const before = await songText(), side = await panel(page, 'Instrument');
  await side.getByRole('button', { name: 'Use this instrument in the song' }).click();
  await expect.poll(async () => (await songText()).match(/^tracker /gm)?.length).toBe(2);
  expect(await songText()).toContain('play notes');
  // the new block stands beside the master: that is told in a window, and the change is there already
  await expect(window_(page, 'What does not come along')).toContainText('has no wire yet');
  await window_(page, 'What does not come along').getByRole('button', { name: 'OK' }).click();
  await undoGivesBack(page, songText, before);
  await panel(page, 'Instrument');
  await side.getByRole('button', { name: 'Make a sampler of this instrument' }).click();
  await becomes(songText, /^sampler /m);
});

test('W-UI-48 notes of a clip become cells, and a fill line is baked', async ({ page }) => {
  const clip = 'midi-clip tune at 1 for 1 {\n  notes "c4:1/4 e4:1/4 g4:1/4 c5:1/4"\n}';
  const file = await startWith(page, 'two', { more: clip });
  await at(page, 0, 4);
  const before = await fileText(file);
  await tool(page, 'Pattern menu').click();
  await chooseMenu(page, 'Pattern', 'Paste the notes of a clip…');
  await window_(page, 'Notes from a clip or a formula').getByRole('button', { name: 'OK' }).click();
  await becomes(() => fileText(file), /fill/);
  const filled = await fileText(file);
  await tool(page, 'Pattern menu').click();
  await chooseMenu(page, 'Pattern', 'Bake every fill line');
  await expect.poll(async () => /fill/.test(await fileText(file))).toBe(false);
  const rows = rowsOf(await fileText(file));
  for (const [row, note] of [[0, 'C-5'], [4, 'E-5'], [8, 'G-5'], [12, 'C-6']] as const) expect(rows[row]).toContain(`4 ${note}`);
  await undoGivesBack(page, () => fileText(file), filled);
  await undoGivesBack(page, () => fileText(file), before);
});

test('W-UI-49 the lanes and patterns of a tracker are pads of Perform', async ({ page }) => {
  await startWith(page, 'two', { open: false, body: 'lanes lane1=1+2' });
  const names = await page.evaluate(async () => {
    const { padNames } = await import('/lib/tracker-host/arrangement.mjs' as string), store = await import('/app/store.js' as string), source = await import('/app/tracker-source.js' as string);
    const block = store.flat().nodes.find((n: any) => n.id === 't');
    return padNames(await source.trackerState(block, block.params, { rate: 44100, bars: 2 }));
  });
  expect(names).toEqual(['lane1 Lead, Bass', '0 A', '1 B']);
});

test('W-UI-50 the text of a block goes to a file and comes back as it was', async ({ page }) => {
  const folder = newFolder('tiny'), music = fs.readFileSync(onDisk(`${folder}/tiny.ampletracker`), 'utf8').trimEnd().split('\n').map((l) => `  ${l}`).join('\n');
  await startSong(page, songOf(`samples "${folder}"\nsource {\n${music}\n}`));
  const before = await songText();
  await node(page, 't').click({ button: 'right' });
  await chooseMenu(page, 'Tracker', 'Extract the music to a file');
  await becomes(songText, /file "?trackers\/[^"\n]+\.ampletracker/);
  expect(await songText()).not.toContain('source {');
  await node(page, 't').click({ button: 'right' });
  await chooseMenu(page, 'Tracker', 'Keep the music in the song');
  await becomes(songText, 'source {');
  // the rows and the samples are the same words again; only the line of the folder may stand elsewhere
  const rows = (text: string) => text.split('\n').filter((l) => /^\s+\d+ {2}/.test(l));
  expect(rows(await songText())).toEqual(rows(before));
  expect(await songText()).toContain('samples/pluck.wav');
});

test('W-UI-54 a key in the original asks once, Cancel changes nothing, and the original stays', async ({ page }) => {
  await startSong(page, EMPTY);
  write('looked/ask.it', moduleBytes('tiny'));
  const bytes = Buffer.from(bytesOf('looked/ask.it')), before = (await files()).sort();
  await openTracker(page, 'looked/ask.it');
  await record(page);
  await keys(page, 'z');
  const ask = window_(page, 'Make it editable?');
  await ask.getByRole('button', { name: 'Cancel' }).click();
  await grid(page).focus();
  await keys(page, 'x');
  await expect(ask).toBeHidden();   // it was asked; the bar and the button stay
  expect((await files()).sort()).toEqual(before);
  await tool(page, 'Make it editable').click();
  await expect(editor(page).locator('.tknotice').first()).toBeHidden();
  await expect.poll(async () => (await files()).filter((f) => /trackers\/ask[^/]*\.ampletracker$/.test(f)).length).toBe(1);
  expect(Buffer.compare(bytesOf('looked/ask.it'), bytes)).toBe(0);
});

test('W-UI-55 a file that another program writes while an edit waits asks which one stays', async ({ page }) => {
  test.setTimeout(120_000);
  const file = await startWith(page);
  await record(page);
  const theirs = (await fileText(file)).replace('title "Two"', 'title "Theirs"');
  // the save of the edit waits until the other program has written
  await page.route('**/api/file', async (route) => {
    if (route.request().method() === 'PUT') write(file, theirs);
    await route.continue();
  }, { times: 1 });
  await at(page, 1, 4);
  await keys(page, 'z');
  const ask = page.getByRole('dialog', { name: 'The file was changed somewhere else' });   // the question of the page, not a window of the tracker
  await expect(ask).toBeVisible({ timeout: 15_000 });
  await ask.getByRole('button', { name: 'Take theirs' }).click();
  await expect.poll(() => inView<string>(page, 'v => v.controller.module.title')).toBe('Theirs');
  await grid(page).focus();
  await keys(page, 'Control+z');   // mine is one Undo away
  await becomes(() => fileText(file), 'C-4 01');   // z in octave 4, as the editor opens
  await expect.poll(async () => rowsOf(await fileText(file))[1]).toBe('4 C-4 01');
});

test('W-UI-55 a change that comes while the one before is being saved is saved too, and so are those after it', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  let begun = () => {}, go = () => {};
  const underWay = new Promise<void>((done) => { begun = done; }), wait = new Promise<void>((done) => { go = done; });
  await page.route('**/api/file', async (route) => {
    if (route.request().method() !== 'PUT') return route.fallback();
    begun();
    await wait;
    return route.continue();
  });
  await at(page, 1, 4);
  await keys(page, 'z');
  await underWay;   // the first save is on its way and gets no answer yet
  await at(page, 2, 4);
  await keys(page, 'x');
  await expect.poll(() => inView<boolean>(page, 'v => !v.controller.waiting && /D-4/.test(v.controller.document.host)')).toBe(true);
  go();
  await becomesRow(file, 2, '4 D-4 01');
  await at(page, 3, 4);
  await keys(page, 'c');
  await becomesRow(file, 3, '4 E-4 01');
});

test('W-UI-55 a save goes on after a conflict whose other text could not be read', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  let refused = 0, lost = 0;
  await page.route('**/api/file**', async (route) => {
    if (route.request().method() === 'PUT' && refused === 0) { refused++; return route.fulfill({ status: 409, json: { title: 'It changed.' } }); }
    if (route.request().method() === 'GET' && refused === 1 && lost === 0) { lost++; return route.abort(); }
    return route.fallback();
  });
  await at(page, 1, 4);
  await keys(page, 'z');
  await expect.poll(() => lost).toBe(1);
  await at(page, 2, 4);
  await keys(page, 'x');
  await becomesRow(file, 2, '4 D-4 01');
  await becomesRow(file, 1, '4 C-4 01');
});

test('W-UI-55 the editor does not close over a change that could not be saved', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  await page.route('**/api/file', (route) => (route.request().method() === 'PUT' ? route.abort() : route.fallback()));
  await at(page, 1, 4);
  await keys(page, 'z');
  await page.locator('#tk-close').click();
  const ask = page.getByRole('dialog', { name: 'The tracker text is not saved' });
  await expect(ask).toBeVisible();
  await ask.getByRole('button', { name: 'Stay here' }).click();
  await expect(grid(page)).toBeVisible();
  expect(await inView<boolean>(page, 'v => /C-4/.test(v.controller.document.host)')).toBe(true);
  await page.unroute('**/api/file');
  await page.locator('#tk-close').click();
  await expect(editor(page)).toHaveCount(0);
  expect(rowsOf(await fileText(file))[1]).toBe('4 C-4 01');
});

test('W-UI-55 a change that could not be saved is saved when the connection is back, also when nobody types', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  let refused = 0;
  await page.route('**/api/file', (route) => (route.request().method() === 'PUT' ? (refused++, route.abort()) : route.fallback()));
  await at(page, 1, 4);
  await keys(page, 'z');
  await expect.poll(() => refused).toBeGreaterThan(1);   // it tries again by itself
  await page.unroute('**/api/file');
  await page.evaluate(() => window.dispatchEvent(new Event('online')));
  await becomesRow(file, 1, '4 C-4 01');
});

test('W-UI-55 a save that was written while its answer was lost is no conflict, and what came after it is saved too', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  let written = 0;
  await page.route('**/api/file', async (route) => {
    if (route.request().method() !== 'PUT' || written > 0) return route.fallback();
    await route.fetch();   // the server writes it
    written++;
    await at(page, 2, 4);
    await keys(page, 'x');   // and there is another change before the answer is lost
    return route.abort();
  });
  await at(page, 1, 4);
  await keys(page, 'z');
  await becomesRow(file, 2, '4 D-4 01');
  await becomesRow(file, 1, '4 C-4 01');
  await expect.poll(() => inView<boolean>(page, 'v => v.host.save()')).toBe(true);
  await expect(page.getByRole('dialog', { name: 'The file was changed somewhere else' })).toHaveCount(0);
});

for (const by of ['after a time', 'when the connection is back']) {
  test(`W-UI-55 a save that gets no answer is given up ${by}, and it is saved again`, async ({ page }) => {
    const file = await startWith(page);
    await record(page);
    await page.clock.install();
    let sent = 0;
    await page.route('**/api/file', (route) => {
      if (route.request().method() !== 'PUT' || sent++ > 0) return route.fallback();
      return undefined;   // no answer and no error
    });
    await at(page, 1, 4);
    await keys(page, 'z');
    await page.clock.fastForward(1000);
    await expect.poll(() => sent).toBe(1);
    await at(page, 2, 4);
    await keys(page, 'x');
    await page.clock.fastForward(1000);
    expect(sent).toBe(1);   // the second change waits for the first save and makes no line of saves behind it
    if (by === 'after a time') {
      await page.clock.fastForward(21_000);   // given up
      await expect(page.getByText('is not saved yet: the server did not answer in time').first()).toBeVisible();
      await page.clock.fastForward(3000);     // and tried again
    }
    if (by !== 'after a time') await page.evaluate(() => window.dispatchEvent(new Event('online')));
    await becomesRow(file, 2, '4 D-4 01');
    await becomesRow(file, 1, '4 C-4 01');
    expect(sent).toBe(2);
  });
}

test('W-UI-55 a save that is refused for good is not tried for ever, and the next change saves everything', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  await page.clock.install();
  let refused = 0;
  await page.route('**/api/file', (route) => {
    if (route.request().method() !== 'PUT') return route.fallback();
    refused++;
    return route.fulfill({ status: 403, json: { title: 'This project is only to look at.' } });
  });
  await at(page, 1, 4);
  await keys(page, 'z');
  await page.clock.fastForward(1000);
  await expect(page.getByText('is not saved: This project is only to look at.').first()).toBeVisible();
  for (let i = 0; i < 4; i++) await page.clock.fastForward(61_000);
  expect(refused).toBe(1);
  await page.unroute('**/api/file');
  await at(page, 2, 4);
  await keys(page, 'x');
  await page.clock.fastForward(1000);
  await becomesRow(file, 2, '4 D-4 01');
  await becomesRow(file, 1, '4 C-4 01');
});

test('W-UI-55 nothing is saved any more when the editor is closed without saving', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file);
  await record(page);
  await page.clock.install();
  let sent = 0;
  await page.route('**/api/file', (route) => (route.request().method() === 'PUT' ? (sent++, route.abort()) : route.fallback()));
  await at(page, 1, 4);
  await keys(page, 'z');
  await page.clock.fastForward(1000);
  await page.locator('#tk-close').click();
  await page.getByRole('dialog', { name: 'The tracker text is not saved' }).getByRole('button', { name: 'Close without saving' }).click();
  await expect(editor(page)).toHaveCount(0);
  await page.unroute('**/api/file');
  const until = sent;
  await page.route('**/api/file', (route) => { if (route.request().method() === 'PUT') sent++; return route.fallback(); });
  await page.evaluate(() => window.dispatchEvent(new Event('online')));
  await page.clock.fastForward(180_000);
  expect(sent).toBe(until);
  expect(await fileText(file)).toBe(before);
  await expect(page.getByText('is saved.')).toHaveCount(0);
});

test('W-UI-55 the browser asks before a page goes with a change that is not saved, and not after it', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  const asks = () => page.evaluate(() => !window.dispatchEvent(new Event('beforeunload', { cancelable: true })));
  expect(await asks()).toBe(false);
  await page.route('**/api/file', (route) => (route.request().method() === 'PUT' ? route.abort() : route.fallback()));
  await at(page, 1, 4);
  await keys(page, 'z');
  await expect.poll(() => inView<boolean>(page, 'v => /C-4/.test(v.host.text())')).toBe(true);
  expect(await asks()).toBe(true);
  await page.unroute('**/api/file');
  expect(await asks()).toBe(true);   // and this writes it
  await becomesRow(file, 1, '4 C-4 01');
  await expect.poll(asks).toBe(false);
});

test('W-UI-55 an old answer about a changed file does not put the old text back', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  let asked = () => {}, go = () => {}, answered = () => {};
  const isAsked = new Promise<void>((done) => { asked = done; }), wait = new Promise<void>((done) => { go = done; }), isAnswered = new Promise<void>((done) => { answered = done; });
  await page.route('**/api/file?**', async (route) => {
    const old = await route.fetch();   // the text from before the edit
    asked();
    await wait;
    await route.fulfill({ response: old });
    answered();
  }, { times: 1 });
  await page.evaluate(() => document.dispatchEvent(new CustomEvent('ample:files-changed')));
  await isAsked;
  await at(page, 1, 4);
  await keys(page, 'z');
  await becomesRow(file, 1, '4 C-4 01');
  go();
  await isAnswered;
  await at(page, 2, 4);
  await keys(page, 'x');
  await becomesRow(file, 2, '4 D-4 01');
  await becomesRow(file, 1, '4 C-4 01');
  await expect(page.getByRole('dialog', { name: 'The file was changed somewhere else' })).toHaveCount(0);
});

// what the browser keeps of a tracker file that is not saved
const noSave = (page: Page) => page.route('**/api/file', (route) => (
  route.request().method() === 'PUT' ? route.abort() : route.fallback()));
const copies = (page: Page): Promise<{ text: string; baseText: string }[]> => page.evaluate(() => Object.keys(localStorage)
  .filter((key) => key.startsWith('ample.tracker-copy:')).map((key) => JSON.parse(localStorage.getItem(key)!)));
const copiedRows = async (page: Page, row: number) => (await copies(page)).map((copy) => rowsOf(copy.text)[row]);
const putBack = (page: Page) => page.getByRole('dialog', { name: 'Put your changes back?' });

/** Opens the app in a new tab of the same browser, and the tracker in it without waiting: a question can come first. */
async function openAgain(context: BrowserContext) {
  const next = await context.newPage();
  await next.setViewportSize({ width: 1500, height: 950 });
  await openApp(next, { reset: false });
  await next.evaluate(async () => {
    const { openTracker: open } = await import('/app/tracker.js' as string);
    open('t');
  });
  return next;
}

/** A note on row 1 that cannot be saved, and the page is closed over it; the tracker is opened again in a new page. */
async function closedOverAChange(page: Page, meanwhile = (_file: string) => {}) {
  test.setTimeout(120_000);   // the app starts two or three times
  const file = await startWith(page), before = await fileText(file), context = page.context();
  await record(page);
  // no request leaves the page: one that a route holds goes on to the server when the page closes, and then the change is saved after all
  await page.evaluate(() => {
    const real = window.fetch;
    window.fetch = (what, how) => (how?.method === 'PUT' ? Promise.reject(new TypeError('Failed to fetch')) : real(what, how));
  });
  await at(page, 1, 4);
  await keys(page, 'z');
  await expect.poll(() => copiedRows(page, 1)).toEqual(['4 C-4 01']);
  await page.close();
  expect(await fileText(file)).toBe(before);
  meanwhile(file);
  const next = await openAgain(context);
  return { file, next };
}

test('W-UI-55 a change that was not saved when the page closed is put back and saved, and Undo takes it away', async ({ page }) => {
  const { file, next } = await closedOverAChange(page), before = await fileText(file);
  await expect(putBack(next)).toContainText(file);
  await expect(putBack(next)).not.toContainText('was changed after that');
  await expect(putBack(next).getByRole('button', { name: 'Put them back' })).toBeFocused();   // and not the one that throws away
  await putBack(next).getByRole('button', { name: 'Put them back' }).click();
  await becomesRow(file, 1, '4 C-4 01');
  await expect.poll(() => copies(next)).toEqual([]);
  await grid(next).focus();
  await keys(next, 'Control+z');   // the tracker of a block: a step of the file and not of the song
  await expect.poll(() => fileText(file)).toBe(before);
});

test('W-UI-55 changes that were kept and are thrown away do not come back', async ({ page }) => {
  const { file, next } = await closedOverAChange(page), before = await fileText(file);
  await putBack(next).getByRole('button', { name: 'Throw them away' }).click();
  await expect(grid(next)).toBeFocused();
  expect(await copies(next)).toEqual([]);
  expect(await inView<string>(next, 'v => v.host.text()')).toBe(before);
  expect(await fileText(file)).toBe(before);
});

test('W-UI-55 a question about kept changes that is not answered keeps them, also when there are new ones', async ({ page }) => {
  const { file, next } = await closedOverAChange(page);
  await expect(putBack(next)).toBeVisible();
  await putBack(next).getByRole('button', { name: 'Not now' }).click();
  await expect(grid(next)).toBeFocused();
  await record(next);
  await at(next, 2, 4);
  await keys(next, 'x');
  await becomesRow(file, 2, '4 D-4 01');
  await expect.poll(() => copiedRows(next, 1)).toEqual(['4 C-4 01']);   // the one without an answer; what was saved is gone
  await next.close();
  const third = await openAgain(page.context());
  await expect(putBack(third)).toContainText('was changed after that');   // by the edit of row 2
});

test('W-UI-55 the question about kept changes says that the file was changed, also when that happens while it is open', async ({ page }) => {
  const { file, next } = await closedOverAChange(page), text = await fileText(file);
  await expect(putBack(next)).not.toContainText('was changed after that');
  write(file, text.replace('title "Two"', 'title "Theirs"'));
  const read = next.waitForResponse((r) => r.url().includes('/api/file?'));
  await next.evaluate(() => document.dispatchEvent(new CustomEvent('ample:files-changed')));
  await (await read).finished();
  await next.evaluate((at) => fetch(at).then((answer) => answer.text()), (await read).url());   // the page has read that answer when this one is there
  await putBack(next).getByRole('button', { name: 'Put them back' }).click();
  await expect(putBack(next)).toContainText('they replace what is in the file now');
  await expect(putBack(next).getByRole('button', { name: 'Not now' })).toBeFocused();
  expect(await fileText(file)).toContain('title "Theirs"');   // nothing is written before the person knows
  await putBack(next).getByRole('button', { name: 'Put them back' }).click();
  await becomesRow(file, 1, '4 C-4 01');
  expect(await fileText(file)).toContain('title "Two"');
});

test('W-UI-55 kept changes that are in the file already are removed without a question', async ({ page }) => {
  let kept = '';
  const { next } = await closedOverAChange(page, (file) => {
    kept = fs.readFileSync(onDisk(file), 'utf8').replace(/\r?\n/g, '\n');
    write(file, kept.replace('title "Two"', 'title "Theirs"'));
  });
  await expect(putBack(next)).toContainText('was changed after that');
  await next.keyboard.press('Escape');
  await expect(grid(next)).toBeFocused();
  const [copy] = await copies(next), file = await inView<string>(next, 'v => v.host.path');
  expect(copy.baseText).toBe(kept);
  write(file, copy.text);
  await next.close();
  const third = await openAgain(page.context());
  await expect(grid(third)).toBeFocused();
  await expect(putBack(third)).toHaveCount(0);
  expect(await copies(third)).toEqual([]);
});

test('W-UI-55 a save of an older text leaves the copy of a newer one, and the last save leaves none', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file);
  await record(page);
  let go = () => {}, sent = 0;
  const wait = new Promise<void>((done) => { go = done; });
  await page.route('**/api/file', async (route) => {
    if (route.request().method() !== 'PUT') return route.fallback();
    if (++sent === 1) { await wait; return route.continue(); }
    return route.abort();   // the newer text does not get there
  });
  await at(page, 1, 4);
  await keys(page, 'z');
  await expect.poll(() => sent).toBe(1);
  expect((await copies(page)).map((copy) => copy.baseText)).toEqual([before]);
  await at(page, 2, 4);
  await keys(page, 'x');
  await expect.poll(() => copiedRows(page, 2)).toEqual(['4 D-4 01']);
  go();
  await becomesRow(file, 1, '4 C-4 01');
  await expect.poll(() => sent).toBeGreaterThan(1);   // the first one is confirmed
  const saved = await fileText(file);
  expect(await copiedRows(page, 2)).toEqual(['4 D-4 01']);
  expect((await copies(page))[0].baseText).toBe(saved);   // so the question does not call one's own save a change of somebody else
  await page.unroute('**/api/file');
  await page.evaluate(() => window.dispatchEvent(new Event('online')));
  await becomesRow(file, 2, '4 D-4 01');
  await expect.poll(() => copies(page)).toEqual([]);
});

test('W-UI-55 a page that goes keeps the last change at once, and closing without saving keeps nothing', async ({ page }) => {
  await startWith(page);
  await record(page);
  await noSave(page);
  await page.clock.install();
  await page.clock.pauseAt(Date.now() + 60_000);
  await at(page, 1, 4);
  await keys(page, 'z');
  await expect.poll(() => inView<boolean>(page, 'v => /C-4/.test(v.host.text())')).toBe(true);
  expect(await copies(page)).toEqual([]);   // the moment after a change is not over
  await page.evaluate(() => window.dispatchEvent(new Event('pagehide')));
  expect(await copiedRows(page, 1)).toEqual(['4 C-4 01']);
  await page.locator('#tk-close').click();
  await page.getByRole('dialog', { name: 'The tracker text is not saved' }).getByRole('button', { name: 'Close without saving' }).click();
  await expect(editor(page)).toHaveCount(0);
  expect(await copies(page)).toEqual([]);
});

test('W-UI-55 a tab does not remove or replace what another tab keeps of the same file', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  await noSave(page);
  const second = await openAgain(page.context());
  await expect(grid(second)).toBeFocused();
  await record(second);
  await at(page, 1, 4);
  await keys(page, 'z');
  await expect.poll(() => copiedRows(second, 1)).toEqual(['4 C-4 01']);
  await at(second, 2, 4);
  await keys(second, 'x');
  await becomesRow(file, 2, '4 D-4 01');
  await expect.poll(() => inView<boolean>(second, 'v => v.host.save()')).toBe(true);
  expect(await copiedRows(second, 1)).toEqual(['4 C-4 01']);
});

for (const how of ['throws', 'holds damaged entries']) {
  test(`W-UI-55 a browser storage that ${how} does not stop editing, saving or the question before the page goes`, async ({ page }) => {
    const file = await startWith(page), errors: string[] = [];
    page.on('pageerror', (error) => errors.push(error.message));
    await record(page);
    await page.evaluate(({ broken, path: at }) => {
      const project = (window as any).AMPLE_STATE.project.id;
      localStorage.setItem(`ample.tracker-copy:${project}:a`, '{not json');
      localStorage.setItem(`ample.tracker-copy:${project}:b`, JSON.stringify({ path: at, text: 7, updated: 1 }));
      if (!broken) return;
      const full = () => { throw new DOMException('full', 'QuotaExceededError'); };
      Object.assign(Storage.prototype, { setItem: full, getItem: full, removeItem: full, key: full });
    }, { broken: how === 'throws', path: file });
    await noSave(page);
    await at(page, 1, 4);
    await keys(page, 'z');
    await expect(page.getByText('is not saved yet').first()).toBeVisible();
    expect(await page.evaluate(() => window.dispatchEvent(new Event('beforeunload', { cancelable: true })))).toBe(false);
    await page.unroute('**/api/file');
    await page.evaluate(() => window.dispatchEvent(new Event('online')));
    await becomesRow(file, 1, '4 C-4 01');
    await page.locator('#tk-close').click();
    await expect(editor(page)).toHaveCount(0);
    await openTracker(page, 't');
    await expect(putBack(page)).toHaveCount(0);
    expect(errors).toEqual([]);
  });
}

test('W-UI-55 kept changes of the tracker and a draft of the Source view of one file stay apart', async ({ page }) => {
  const { file, next } = await closedOverAChange(page), saved = await fileText(file);
  await expect(putBack(next)).toBeVisible();
  await next.keyboard.press('Escape');
  await expect(grid(next)).toBeFocused();
  const found = await next.evaluate(async ({ path: at, text }) => {
    const project = (window as any).AMPLE_STATE.project.id, lib = await import('/lib/recovery-drafts.mjs' as string);
    const before = lib.listRecoveryDrafts(localStorage, project).length;
    lib.saveRecoveryDraft(localStorage, project, at, text.replace('title "Two"', 'title "Typed"'), text, Date.now());
    await (await import('/app/source.js' as string)).saveRecoveryDraftsForCheckpoint();   // what a checkpoint saves
    return { before, after: lib.listRecoveryDrafts(localStorage, project).length };
  }, { path: file, text: saved });
  expect(found).toEqual({ before: 0, after: 0 });
  expect(await fileText(file)).toBe(saved.replace('title "Two"', 'title "Typed"'));   // the draft, and not the copy of the tracker
  expect(await copiedRows(next, 1)).toEqual(['4 C-4 01']);
});

test('W-UI-08b the values of a block that are refused give their reason and the old value comes back', async ({ page }) => {
  const file = await startWith(page), side = await panel(page, 'Song'), before = await fileText(file);
  await put(page, side, 'Tempo', '5000');
  await expect(side.getByLabel('Tempo', { exact: true }).first()).toHaveAttribute('aria-invalid', 'true');
  await side.getByLabel('Tempo', { exact: true }).first().press('Escape');
  await expect(side.getByLabel('Tempo', { exact: true }).first()).toHaveValue('125');
  expect(await fileText(file)).toBe(before);
  await expect(status(page)).toBeVisible();
});

test('W-UI-51 the menu of a pattern asks Koda about the place and the selection', async ({ page }) => {
  const file = await startWith(page, 'tiny');
  await inView(page, 'v => { window.kodaAsked = []; v.page.koda = (...asked) => window.kodaAsked.push(asked); }');
  const ask = async (label: string) => {
    await tool(page, 'Pattern menu').click();
    await chooseMenu(page, 'Koda', label);
    return page.evaluate(() => (window as any).kodaAsked.pop());
  };
  await at(page, 4, 1);
  await keys(page, 'Shift+ArrowDown', 'Shift+ArrowDown');
  const [what, question, changes] = await ask('What does this pattern do?');
  expect(what).toMatchObject({ kind: 'tracker', file, name: 't', place: 'pattern 0, rows 4 to 6, channels 1 to 1' });
  expect(what.text).toContain('0  1 C-5 01 v64');
  expect([question, changes]).toEqual(['What does this pattern do?', false]);
  expect((await ask('Write a bass for these rows'))[2]).toBe(true);
  expect((await ask('Explain this effect'))[0].text).toContain('No effect.');
});

test('W-UI-51 rows of an assistant proposal show before and after, and Accept is one Undo', async ({ page }) => {
  test.setTimeout(240_000);
  fs.writeFileSync(path.join(ownServer()!.home, 'ai-policy.json'), JSON.stringify({ codexPath: path.resolve('web/tests/fixtures/fake-codex.js') }));
  const file = `${newFolder('tiny')}/tiny.ampletracker`, folder = file.slice(0, file.lastIndexOf('/'));
  const text = fs.readFileSync(onDisk(file), 'utf8').replaceAll('samples/', `${folder}/samples/`).trimEnd();
  const song = songOf(`source {\n${text.split('\n').map((l) => `  ${l}`).join('\n')}\n}`);
  await startSong(page, song);
  await api('/api/ai/settings', { method: 'POST', body: { assistant: 'codex-server', mode: 'manual', acknowledgeRisk: true } });
  const body = { kind: 'comment', scope: 'file', path: 'song.amplet', song: 'song.amplet', prompt: 'Change a row. TRACKER_ROW' };
  const task = await api('/api/ai/tasks', { method: 'POST', body });
  await expect.poll(async () => (await api(`/api/ai/tasks/${task.id}`)).build?.status, { timeout: 120_000 }).toBe('ok');
  await page.evaluate((id) => import('/app/ai.js' as string).then((m) => m.openAiTask(id)), task.id);
  await page.locator('[data-tab="changes"]').click();
  await expect(page.locator('#ai-diff .del').filter({ hasText: '1 C-5 01 v64' })).toHaveCount(1);
  await expect(page.locator('#ai-diff .add').filter({ hasText: '1 G-5 01 v64' })).toHaveCount(1);
  expect(await songText()).toBe(song);
  await expect(page.locator('#ai-accept')).toBeEnabled({ timeout: 60_000 });
  await page.locator('#ai-accept').click();
  await becomes(songText, 'G-5 01 v64');
  await page.evaluate(() => (document.getElementById('ai-task') as HTMLDialogElement | null)?.close());
  await page.locator('#btn-undo').click();
  await expect.poll(songText, { timeout: 15_000 }).toBe(song);
});
