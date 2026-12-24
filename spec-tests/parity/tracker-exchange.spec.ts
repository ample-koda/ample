import fs from 'node:fs';
import { expect, test } from '@playwright/test';
import {
  BAR, bytesOf, dropFiles, editor, fileText, files, inView, isThere, moduleBytes, onDisk, openExport, readWav, saved, songText, startSong, startWith,
  trackerServer, unzip, window_,
} from './tracker-support';

// The way in as AMPLE tracks and the ways out: a module for another program with what it loses, and its sound to the sample.
trackerServer();

test('W-UI-47 a module becomes clips, samplers and a mixer, and what is lost is listed', async ({ page }) => {
  await startSong(page, 'composition "empty" { ample 4  tempo 125  master-seed 1 }\n');
  await dropFiles(page, { name: 'two.it', bytes: moduleBytes('two', 'it', (text) => text.replace('4  1 C-5 01 v64', '4  1 C-5 01 v64 O10')) });   // a sample offset: no clip has that
  const question = window_(page, 'Import a tracker module');
  await question.getByRole('radio', { name: 'Turn it into AMPLE tracks' }).check();
  await expect(question.getByRole('combobox', { name: 'Outputs' })).toBeDisabled();
  await question.getByRole('radio', { name: 'Into a new song' }).check();   // a new song gets the mixer and the master; an open song keeps its own
  await question.getByRole('button', { name: 'Import' }).click();
  await expect(question).toBeHidden();
  // into the song that is open, or into a new one: whichever has the samplers
  let made = '';
  await expect.poll(async () => {
    made = (await files()).find((f) => f.endsWith('.amplet') && f.includes('two')) ?? '';
    return made !== '' || (await songText()).includes('sampler');
  }, { timeout: 20_000 }).toBe(true);
  const text = made ? bytesOf(made).toString('utf8') : await songText();
  expect(text.match(/^midi-clip /gm)?.length).toBeGreaterThanOrEqual(3);
  expect(text.match(/^sampler /gm)?.length).toBeGreaterThanOrEqual(3);
  expect(text).toMatch(/^mixer /m);
  expect(text).not.toMatch(/^tracker /m);
  await expect(page.locator('dialog.tkdialog, #toast').filter({ hasText: /Not taken over: .*starts inside a sample/ }).first()).toBeVisible();
});

test('W-UI-52 a loss in a cell takes the cursor to its row', async ({ page }) => {
  await startWith(page, 'jump');   // its row 12 has a volume beside an effect: MOD holds one of the two
  const dialog = await openExport(page);
  await dialog.getByLabel('Export as').selectOption('mod');
  const go = dialog.getByRole('button', { name: /^Go to first: .*pattern \d+, row \d+/ }).first(), line = await go.getAttribute('aria-label');
  await go.click();
  const [, pattern, row] = /pattern (\d+), row (\d+)/.exec(line!)!;
  expect(Number(row)).toBe(12);
  await expect.poll(() => inView(page, 'v => [v.controller.grid.pattern, v.controller.grid.row]')).toEqual([Number(pattern), 12]);
});

test('W-UI-52 the export as MOD lists what is lost, and writes nothing until it is accepted', async ({ page }) => {
  await startWith(page, 'nna');
  const before = await files();
  const dialog = await openExport(page);
  await dialog.getByLabel('Export as').selectOption('mod');
  await expect(dialog.getByRole('button', { name: 'Export with these losses' })).toBeVisible();
  await expect(dialog).toContainText(/You lose \d+ kinds? of information, \d+ of them can be heard/);
  const losses = dialog.getByRole('list', { name: 'What is lost' }).getByRole('listitem');
  expect(await losses.count()).toBeGreaterThan(1);
  await expect(losses.filter({ hasText: /new note|instrument|envelope/i }).first()).toBeVisible();
  // closed: no file, not on the disk and not as a download
  let downloads = 0;
  page.on('download', () => { downloads += 1; });
  await dialog.getByRole('button', { name: 'Close' }).click();
  await expect(dialog).toBeHidden();
  expect(await files()).toEqual(before);
  expect(downloads).toBe(0);
  // accepted: a MOD with the mark of four channels. It plays by the rules of a PC program, and an M.K. with only Amiga notes would be read by those of ProTracker
  const again = await openExport(page);
  await again.getByLabel('Export as').selectOption('mod');
  const mod = await saved(page, () => again.getByRole('button', { name: 'Export with these losses' }).click());
  expect(mod.name).toBe('nna.mod');
  expect(mod.bytes.toString('latin1', 1080, 1084)).toBe('4CHN');
  await expect(again).toContainText('Saved nna.mod.');
});

test('W-UI-53 the sound is as long as the module to the sample, and the files of the channels add up to the mix', async ({ page }) => {
  const file = await startWith(page, 'tiny');
  const dialog = await openExport(page);
  await dialog.getByLabel('Export as').selectOption('wav');
  await dialog.getByLabel('Length').selectOption('exact');
  await dialog.getByLabel('Samples').selectOption('float');
  const mix = await saved(page, () => dialog.getByRole('button', { name: 'Export', exact: true }).click());
  expect(mix.name).toBe('tiny.wav');
  const whole = readWav(mix.bytes);
  expect([whole.frames, whole.rate, whole.channels]).toEqual([BAR, 44_100, 2]);
  await dialog.getByLabel('Parts').selectOption('channels');
  const parts = await saved(page, () => dialog.getByRole('button', { name: 'Export', exact: true }).click());
  expect(parts.name).toMatch(/\.zip$/);
  const stems = unzip(parts.bytes).filter((e) => /\.wav$/.test(e.path) && !/^tiny\.wav$/.test(e.path));
  expect(stems.length).toBeGreaterThanOrEqual(3);   // the channel that is empty may be left out
  const sounds = stems.map((e) => readWav(e.data));
  let worst = 0;
  for (let f = 0; f < BAR; f += 7) {
    for (const side of [0, 1]) worst = Math.max(worst, Math.abs(whole.at(f, side) - sounds.reduce((sum, s) => sum + s.at(f, side), 0)));
  }
  expect(worst).toBeLessThan(1e-5);
  expect(isThere('tiny.wav')).toBe(false);
  expect(bytesOf(file).length).toBe(fs.statSync(onDisk(file)).size);
  await expect(editor(page)).toBeVisible();
});
