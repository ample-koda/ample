import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { api, dialog, freshServer, openApp, ownServer } from '../../web/tests/support';

// New songs with the forms, versions and the assistant for a song from another program (issues 33, 45, 50, 65).
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: true }); });

test('a new version is a new file beside the song, and the song before it stays', async ({ page }) => {
  const folder = ownServer()!.folder, before = fs.readFileSync(path.join(folder, 'song.amplet'), 'utf8');
  await page.evaluate(async () => { const m = await import('/app/song-commands.js'); await m.saveNewVersion(); });
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js')).S.path)).toBe('song_2.amplet');
  expect(fs.readFileSync(path.join(folder, 'song.amplet'), 'utf8')).toBe(before);
  expect(fs.existsSync(path.join(folder, 'song_2.amplet'))).toBe(true);
});

/** One second of silence: 44.1 kHz, 16 bit, mono. */
function wav() {
  const data = Buffer.alloc(44 + 88200);
  data.write('RIFF', 0); data.writeUInt32LE(36 + 88200, 4); data.write('WAVEfmt ', 8); data.writeUInt32LE(16, 16); data.writeUInt16LE(1, 20); data.writeUInt16LE(1, 22);
  data.writeUInt32LE(44100, 24); data.writeUInt32LE(88200, 28); data.writeUInt16LE(2, 32); data.writeUInt16LE(16, 34); data.write('data', 36); data.writeUInt32LE(88200, 40);
  return data;
}

test('the assistant makes one connected song from a WAV, and explains a project of another program', async ({ page }) => {
  await page.evaluate(async () => { const m = await import('/app/migrate-song.js'); m.openMigration(); });
  const box = page.locator('#migrate');
  await expect(box).toBeVisible();
  await expect(page.locator('#migrate-make')).toBeDisabled();
  let chooser = page.waitForEvent('filechooser');
  await page.locator('#migrate-drop').click();
  await (await chooser).setFiles([{ name: 'old.flp', mimeType: 'application/octet-stream', buffer: Buffer.from('x') }]);
  await expect(page.locator('#migrate-problems')).toContainText('export MIDI and a WAV per track');
  chooser = page.waitForEvent('filechooser');
  await page.locator('#migrate-drop').click();
  await (await chooser).setFiles([{ name: 'Voice.wav', mimeType: 'audio/wav', buffer: wav() }]);
  await page.locator('#migrate-name').fill('brought-in');
  await page.locator('#migrate-make').click();
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js')).S.path)).toBe('brought-in.amplet');
  const text = fs.readFileSync(path.join(ownServer()!.folder, 'brought-in.amplet'), 'utf8');
  expect(text).toContain('import-audio');
  expect(text).toContain('master master');
});

test('File, Add new, Song opens the new song, and what was not saved in the song before is still there', async ({ page }) => {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc/edit', { method: 'POST', body: { path: 'song.amplet', baseVersion: doc.version, op: { type: 'addBlock', blockType: 'synth', name: 'unsaved' } } });
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await page.locator('.recent-files-toggle').first().click();
  await page.locator('#file-add-new').click();
  await page.locator('.recent-files-menu:not([hidden]) .file-kinds').getByRole('menuitem', { name: 'Song', exact: true }).click();
  const box = page.locator('dialog.new-file');
  const create = box.locator('.project-picker-actions button', { hasText: /^Create$/ });
  await expect(create).toBeDisabled();
  await box.locator('.new-name').fill('song');   // there is one already: the form stays and says so
  await expect(box.locator('.project-file-detail')).toContainText('is already in this folder');
  await expect(create).toBeDisabled();
  await box.locator('.new-name').fill('beat2');
  await create.click();
  await expect(box).toHaveCount(0);
  await expect(page.locator('.tab.on')).toHaveAttribute('data-path', /beat2\.amplet$/);
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js')).S.path)).toMatch(/beat2\.amplet$/);
  await page.locator('.tab[data-path="song.amplet"]').click();
  await expect(page.locator('.tab.on')).toHaveAttribute('data-path', 'song.amplet');
  await expect(page.locator('.node[data-id="unsaved"]')).toBeVisible();
  expect((await api('/api/doc?path=song.amplet')).text).toContain('synth unsaved');
});

test('the form with templates makes the song that was chosen, and Cancel makes none', async ({ page }) => {
  const folder = ownServer()!.folder;
  const openForm = async () => {
    await page.locator('.recent-files-toggle').first().click();
    await page.locator('#file-new-song-template').click();
    await expect(page.locator('#new-song-name')).toBeVisible();
  };
  await openForm();
  await page.locator('#new-song-name').fill('not-made');
  await dialog(page, 'Cancel');
  expect(fs.existsSync(path.join(folder, 'not-made.amplet'))).toBe(false);
  await openForm();
  await expect(page.locator('#new-song-template')).toHaveValue('loop');   // nobody chose a workflow: the basic loop is first, the Beat is only one more
  await page.locator('#new-song-name').fill('from-beat');
  await page.locator('#new-song-template').selectOption('beat');
  await expect(page.locator('#new-song-about')).toContainText('without steps');
  await dialog(page, 'Create');
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js')).S.path)).toBe('from-beat.amplet');
  expect(fs.readFileSync(path.join(folder, 'from-beat.amplet'), 'utf8')).toContain('kit ample-circuit');
});

/** A MIDI file of format 1 with a track per name; the third one is on the drum channel. One note of a beat each. */
function midi(names: string[]) {
  const tracks = names.map((name, i) => {
    const channel = i === 2 ? 9 : i, body = Buffer.from([0, 0xff, 3, name.length, ...Buffer.from(name), 0, 0x90 | channel, 60, 100, 0x83, 0x60, 0x80 | channel, 60, 0, 0, 0xff, 0x2f, 0]);
    const head = Buffer.alloc(8); head.write('MTrk', 0); head.writeUInt32BE(body.length, 4);
    return Buffer.concat([head, body]);
  });
  const head = Buffer.alloc(14); head.write('MThd', 0); head.writeUInt32BE(6, 4); head.writeUInt16BE(1, 8); head.writeUInt16BE(names.length, 10); head.writeUInt16BE(480, 12);
  return Buffer.concat([head, ...tracks]);
}

test('what the person chooses for each track is what the song gets, also when a file comes later', async ({ page }) => {
  const add = async (files: { name: string; mimeType: string; buffer: Buffer }[]) => {
    const chooser = page.waitForEvent('filechooser');
    await page.locator('#migrate-drop').click();
    await (await chooser).setFiles(files);
  };
  await page.evaluate(async () => { (await import('/app/migrate-song.js')).openMigration(); });
  await add([{ name: 'old.mid', mimeType: 'audio/midi', buffer: midi(['Bass', 'Lead', 'Beat']) }]);
  const lead = page.getByLabel('Instrument of Lead'), beat = page.getByLabel('Bring Beat'), voice = page.getByLabel('Bring Voice');
  await expect(lead).toHaveValue('synth');
  await lead.selectOption('piano');
  await beat.uncheck();
  await add([{ name: 'Voice.wav', mimeType: 'audio/wav', buffer: wav() }, { name: 'Choir.wav', mimeType: 'audio/wav', buffer: wav() }]);
  await expect(voice).toBeChecked();
  await expect(lead).toHaveValue('piano');   // the list was drawn again, the choices are still there
  await expect(beat).not.toBeChecked();
  await voice.uncheck();
  await page.locator('#migrate-name').fill('chosen');
  await page.locator('#migrate-make').click();
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js')).S.path)).toBe('chosen.amplet');
  const text = fs.readFileSync(path.join(ownServer()!.folder, 'chosen.amplet'), 'utf8');
  expect(text).toMatch(/^mda-piano Lead /m);
  expect(text).toMatch(/^synth Bass /m);
  expect(text).not.toMatch(/^gm /m);
  expect(text).not.toContain('Beat');
  expect(text).not.toContain('Voice');
  expect(text).toContain('Choir');
});

test('when the song cannot be made nothing of it stays in the project, and the choices are still there', async ({ page }) => {
  const refusal = JSON.stringify({ title: 'AMP5285', detail: 'It could not be made.', status: 400 });
  await page.route('**/api/migrate/song', (route) => route.fulfill({ status: 400, contentType: 'application/problem+json', body: refusal }));
  await page.evaluate(async () => { (await import('/app/migrate-song.js')).openMigration(); });
  const chooser = page.waitForEvent('filechooser');
  await page.locator('#migrate-drop').click();
  await (await chooser).setFiles([{ name: 'fails.mid', mimeType: 'audio/midi', buffer: midi(['Bass', 'Lead']) }]);
  await page.getByLabel('Bring Bass').uncheck();
  await page.locator('#migrate-make').click();
  await expect(page.locator('#migrate-problems')).toContainText('It could not be made.');
  await expect(page.getByLabel('Bring Bass')).not.toBeChecked();
  await expect(page.locator('#migrate-make')).toBeEnabled();
  expect(fs.existsSync(path.join(ownServer()!.folder, 'assets', 'fails'))).toBe(false);
});
