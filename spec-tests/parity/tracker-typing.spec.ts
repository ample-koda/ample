import { expect, test } from '@playwright/test';
import { chooseMenu } from '../../web/tests/support';
import {
  answer, at, becomes, becomesRow, command, editor, field, fileText, grid, inView, isHeard, isSilent, keys, listen, openTracker, plays, record, rowsOf,
  startWith, status, tool, trackerServer, undoGivesBack, window_,
} from './tracker-support';

// Typing in the pattern editor through the real keys: every step is checked in the text of the file, and one Undo takes it back.
trackerServer();

test('W-UI-18 a bar typed with keys only, at another octave and step', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file);
  await record(page);
  await at(page, 0, 4);
  await keys(page, 'Control+=', 'Alt+=');   // octave 5, step 2
  await expect(field(page, 'Octave')).toHaveValue('5');
  await expect(field(page, 'Step')).toHaveValue('2');
  await keys(page, 'z', 'x', 'c', 'q');
  await becomesRow(file, 6, '4 C-6 01');
  const rows = rowsOf(await fileText(file));
  expect(rows[0]).toContain('4 C-5 01');
  expect(rows[2]).toBe('4 D-5 01');
  expect(rows[4]).toContain('4 E-5 01');
  for (let i = 0; i < 4; i++) await page.keyboard.press('Control+z');
  await expect.poll(() => fileText(file)).toBe(before);
});

test('W-UI-19 digits change a value, a wrong one is refused with a reason, and the help opens', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  await at(page, 0, 1, 2);
  await keys(page, '3', '2');
  await becomesRow(file, 0, '1 C-5 01 v32 | 2 C-4 02 v32');
  await at(page, 4, 1, 2);
  const before = await fileText(file);
  await keys(page, 'z');   // a digit always begins a value (v09), so it is never wrong; a letter that is no volume command is
  await expect(status(page)).toContainText(/^z\d\d is no volume\. Write v64/);
  await page.waitForTimeout(600);   // longer than the wait of a save: nothing may come
  expect(await fileText(file)).toBe(before);
  await at(page, 0, 1, 3);
  await keys(page, 'Control+F1');
  await expect(page.locator('dialog.tkdialog')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(grid(page)).toBeFocused();
});

test('W-UI-20 a note off, clearing, and a row that comes in', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file);
  await record(page);
  await at(page, 2, 1);
  await keys(page, '1');
  await becomesRow(file, 2, '1 ===');
  await undoGivesBack(page, () => fileText(file), before);
  await at(page, 4, 1);
  await keys(page, 'Delete');
  await expect.poll(async () => rowsOf(await fileText(file))[4] ?? '').not.toContain('C-5');
  await undoGivesBack(page, () => fileText(file), before);
  await at(page, 4, 1);
  await keys(page, 'Insert');
  await becomesRow(file, 5, '1 C-5 01 v64');
  expect(rowsOf(await fileText(file))[8]).toBe('3 C-5 03 v64');   // only this channel went down
  await undoGivesBack(page, () => fileText(file), before);
});

test('W-UI-21 a key sounds until it is let go, and writes nothing while Record is off', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file);
  await listen(page);
  await at(page, 1, 1);
  await field(page, 'Instrument').fill('2');   // the sample that goes on
  await page.keyboard.press('Enter');
  await grid(page).focus();
  await page.keyboard.down('q');
  await isHeard(page);
  await page.keyboard.up('q');
  await isSilent(page);
  expect(await fileText(file)).toBe(before);
});

test('W-UI-22 a note while the song plays goes to the row that is heard, and a chord of a MIDI keyboard to three channels', async ({ page }) => {
  await page.addInitScript(() => {
    const input = { name: 'fake', onmidimessage: null as ((e: { data: number[] }) => void) | null };
    (window as any).fakeMidi = (...data: number[]) => input.onmidimessage?.({ data });
    (navigator as any).requestMIDIAccess = async () => ({ inputs: new Map([['fake', input]]), onstatechange: null });
  });
  const file = await startWith(page);
  await page.evaluate(async () => (await import('/app/midi-hub.js' as string)).setMidi(true));
  await record(page);
  await at(page, 1, 2);
  await page.evaluate(() => { for (const key of [60, 64, 67]) (window as any).fakeMidi(0x90, key, 100); });
  await becomesRow(file, 1, '2 C-5 01 v50 | 3 E-5 01 v50 | 4 G-5 01 v50');
  await page.evaluate(() => { for (const key of [60, 64, 67]) (window as any).fakeMidi(0x80, key, 0); });
  // a program change chooses the instrument (counted from 1) and writes nothing
  const written = await fileText(file);
  await page.evaluate(() => (window as any).fakeMidi(0xc0, 1));
  await expect(field(page, 'Instrument')).toHaveValue('2');
  await page.evaluate(() => (window as any).fakeMidi(0xc0, 0));
  await expect(field(page, 'Instrument')).toHaveValue('1');
  expect(await fileText(file)).toBe(written);
  // the pattern goes round every 1.92 s; the row that is heard moves, and the cursor with it
  await at(page, 0, 4);
  if (await tool(page, 'Follow').getAttribute('aria-pressed') !== 'true') await tool(page, 'Follow').click();
  await grid(page).focus();
  await keys(page, 'Shift+F6');
  await plays(page);
  await expect.poll(() => inView<number>(page, 'v => v.controller.grid.row')).toBeGreaterThan(4);
  const heard = await inView<number>(page, 'v => v.controller.grid.row');
  await keys(page, 'e');
  await becomes(() => fileText(file), /4 E-5 01/);
  const row = Number(Object.entries(rowsOf(await fileText(file))).find(([, cells]) => cells.includes('4 E-5'))![0]);
  expect((row - heard + 16) % 16).toBeLessThan(8);
  await keys(page, 'F8');
  await plays(page, false);
});

test('W-UI-22 after a click on the transport the note keys go to the pattern, and after a key they stay', async ({ page }) => {
  await startWith(page);
  for (const name of ['Play song', 'Play pattern', 'Play from here', 'Record', 'Follow', 'Stop']) {
    await tool(page, name).click();
    await expect(grid(page), name).toBeFocused();
    await tool(page, name).focus();
    await page.keyboard.press('Space');
    await expect(tool(page, name), name).toBeFocused();
  }
});

test('W-UI-23 select, cut, paste, and a paste that keeps what is there', async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  const file = await startWith(page), before = await fileText(file);
  await record(page);
  await at(page, 0, 1);
  await keys(page, 'Shift+ArrowRight', 'Shift+ArrowRight', 'Shift+ArrowRight', 'Shift+ArrowRight', 'Control+x');
  await becomesRow(file, 0, '2 C-4 02 v32');
  await at(page, 2, 1);
  await keys(page, 'Control+v');
  await becomesRow(file, 2, '1 C-5 01 v64');
  await at(page, 8, 3);
  await keys(page, 'Control+Shift+v');   // the cell has everything already, so nothing changes in it
  await page.waitForTimeout(600);
  expect(rowsOf(await fileText(file))[8]).toBe('1 C-5 01 v64 | 3 C-5 03 v64');
  await grid(page).focus();
  await keys(page, 'Control+z', 'Control+z', 'Control+z');
  await expect.poll(() => fileText(file)).toBe(before);
});

test('W-UI-24 cells of OpenMPT come in, and go out as OpenMPT reads them', async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  const file = await startWith(page);
  await record(page);
  await at(page, 1, 4);
  await page.evaluate(() => navigator.clipboard.writeText('ModPlug Tracker  IT\n|G-501v48...\n|...........\n|A-5.....D04\n'));
  await keys(page, 'Control+v');
  await becomesRow(file, 1, '4 G-5 01 v48');
  await becomesRow(file, 3, '4 A-5 .. ... D04');
  await at(page, 1, 4);
  await keys(page, 'Shift+ArrowDown', 'Shift+ArrowDown');
  await tool(page, 'Pattern menu').click();
  await chooseMenu(page, 'Copy for another tracker');
  await expect.poll(() => page.evaluate(() => navigator.clipboard.readText())).toMatch(/^ModPlug Tracker\s+IT\r?\n\|G-5/);
});

test('W-UI-25 transpose, interpolate and shrink through the menu', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file);
  await at(page, 0, 1);
  await keys(page, 'Shift+End');
  await command(page, 'Selection', 'Transpose…');
  await answer(page, 'Transpose', { Semitones: '3' });
  await becomesRow(file, 12, '1 D#5 01 v64');
  await undoGivesBack(page, () => fileText(file), before);
  await record(page);
  await at(page, 4, 1, 2);
  await keys(page, '0', '0');
  await becomesRow(file, 4, '1 C-5 01 v00');
  await at(page, 0, 1, 2);
  await keys(page, 'Shift+ArrowDown', 'Shift+ArrowDown', 'Shift+ArrowDown', 'Shift+ArrowDown', 'Control+j');
  await becomesRow(file, 2, '1 ... .. v32');
  await at(page, 0, 1);
  await keys(page, 'Shift+End', 'Shift+ArrowRight', 'Shift+ArrowRight', 'Shift+ArrowRight', 'Shift+ArrowRight');
  await command(page, 'Selection', 'Shrink to half length');
  await becomesRow(file, 6, '1 C-5 01 v64');
});

test('W-UI-26 instrument 1 becomes 2 in the whole song, with the count', async ({ page }) => {
  const file = await startWith(page), before = await fileText(file);
  await keys(page, 'Control+f');
  const find = window_(page, 'Find and replace in the pattern');
  await expect(find).toBeVisible();
  await find.getByLabel('Find instrument').fill('1');
  await find.getByLabel('Replace instrument').fill('2');
  await find.getByLabel('Where').selectOption({ label: 'In the whole song' });
  await find.getByRole('button', { name: 'Replace all' }).click();
  await expect(find.getByRole('status')).toHaveText('Changed 8 cells.');
  await expect.poll(async () => (await fileText(file)).match(/[CD]-5 02 v64/g)?.length).toBe(8);
  await find.getByRole('button', { name: 'Close' }).click();
  await undoGivesBack(page, () => fileText(file), before);
});

test('W-UI-27 ten edits, ten times Undo, ten times Redo', async ({ page }) => {
  const file = await startWith(page), texts = [await fileText(file)];
  await record(page);
  await at(page, 0, 4);
  for (const key of ['z', 's', 'x', 'd', 'c', 'v', 'g', 'b', 'h', 'n']) {
    await page.keyboard.press(key);
    await expect.poll(() => fileText(file), { timeout: 15_000 }).not.toBe(texts.at(-1));
    texts.push(await fileText(file));
  }
  for (let i = 9; i >= 0; i--) { await page.keyboard.press('Control+z'); await expect.poll(() => fileText(file), { timeout: 15_000 }).toBe(texts[i]); }
  for (let i = 1; i <= 10; i++) { await page.keyboard.press('Control+y'); await expect.poll(() => fileText(file), { timeout: 15_000 }).toBe(texts[i]); }
});

test('W-UI-28 another key scheme and a key of my own are still there after a reload, and Esc and Tab keep working', async ({ page }) => {
  await startWith(page);
  await tool(page, 'Tracker settings').click();
  const settings = window_(page, 'Tracker settings');
  await settings.getByLabel('Key scheme').selectOption('it');
  const goTo = settings.getByLabel(/^Keys of Go to/);
  await goTo.fill('Ctrl+F4');
  await goTo.press('Tab');
  await expect(settings.getByRole('alert')).toBeVisible();   // a key of the browser is refused, and the old one comes back
  await expect(goTo).not.toHaveValue('Ctrl+F4');
  await goTo.fill('Ctrl+Shift+G');
  await goTo.press('Tab');
  await expect(settings.getByRole('alert')).toBeHidden();
  await settings.getByRole('button', { name: 'Close' }).click();
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await openTracker(page, 't');
  expect(await page.evaluate(async () => (await import('/app/tracker/settings.js' as string)).trackerSettings().scheme)).toBe('it');
  await keys(page, 'Tab');
  await expect(editor(page).locator('.tkcursor')).toHaveAttribute('aria-colindex', '2');
  await keys(page, 'Control+Shift+G');
  await expect(window_(page, 'Go to')).toBeVisible();
  await keys(page, 'Escape');
  await expect(window_(page, 'Go to')).toBeHidden();
  await expect(grid(page)).toBeFocused();
  await page.evaluate(async () => (await import('/app/tracker/settings.js' as string)).changeSettings({ scheme: 'ample', ownKeys: {} }));
});

test('W-UI-29 a row that is changed while the pattern plays is heard in the same music', async ({ page }) => {
  const file = await startWith(page);
  await listen(page);
  await record(page);
  await keys(page, 'Shift+F6');
  await isHeard(page);
  if (await tool(page, 'Follow').getAttribute('aria-pressed') === 'true') await tool(page, 'Follow').click();   // else the note goes to the row that is heard
  await at(page, 15, 4);
  await keys(page, 'q');
  await becomesRow(file, 15, '4 C-5 01');
  await plays(page);
  await isHeard(page);
  await keys(page, 'F8');
  await isSilent(page);
});

test('W-UI-57 the cell under the cursor has a full name, and a fast move says one thing', async ({ page }) => {
  await startWith(page);
  await at(page, 0, 1);
  const cell = editor(page).locator('.tkcursor');
  await expect(cell).toHaveAttribute('aria-label', /row 0.*channel 1.*C-5/i);
  await page.evaluate(() => {
    const says = document.querySelector('.tkgrid [aria-live]')!, w = window as any;
    w.tkSaid = [];
    new MutationObserver(() => w.tkSaid.push(says.textContent)).observe(says, { childList: true, characterData: true, subtree: true });
  });
  for (let i = 0; i < 50; i++) await page.keyboard.press('ArrowDown', { delay: 0 });
  await expect.poll(() => page.evaluate(() => (window as any).tkSaid.length)).toBeGreaterThan(0);
  const said = await page.evaluate(() => (window as any).tkSaid as string[]);
  expect(said.length).toBeLessThan(10);
  expect(said.at(-1)).toBe(await cell.getAttribute('aria-label'));
});

test('W-UI-18 the pattern keeps the keys when the editor that is open is asked for again', async ({ page }) => {
  const file = await startWith(page);
  await record(page);
  await at(page, 2, 4);
  await openTracker(page, 't');   // says that the pattern has the focus
  await keys(page, 'z');
  await becomesRow(file, 2, '4 C-4 01');
  // away and back: the same editor, with the cursor where it was
  await page.evaluate(async () => (await import('/app/views.js' as string)).setView('blocks'));
  await openTracker(page, 't');
  await keys(page, 'x');
  await becomesRow(file, 3, '4 D-4 01');
});
