import { test, expect, type Page } from '@playwright/test';
import { api, freshServerPerTest, openApp } from '../../web/tests/support';

freshServerPerTest();

// M25: a sound file and a colour on a pad, in the tab Pads. The server is a real one (the upload, the edit of the song); no audio is heard.
const valueOf = async (block: string, name: string) => {
  const found = (await api('/api/doc?path=song.amplet')).blocks.find((b: { name: string }) => b.name === block);
  return found?.parameters.find((p: { name: string }) => p.name === name)?.value ?? '';
};
const mapOf = (block: string) => valueOf(block, 'map');
/** A song of its own: the one of the test project has drums already, and the pads play the first block that has. */
async function openSong(page: Page, blocks: string) {
  await openApp(page);
  const { version } = await api('/api/doc?path=song.amplet');
  const text = `composition "t" { ample 3  tempo 120  master-seed 1 }\n\n${blocks}`;
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text, baseVersion: version } });
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
}
const BEAT = 'drums beat {\n  pattern kick:x...x...x...x...\n}\n\nmaster out {\n  from beat.audio -> audio\n}\n';
async function padsOf(page: Page) {
  await page.evaluate(() => import('/app/keys-dock.js' as string).then((m) => m.openKeysTab('pads')));
  return page.locator('#keys-dock');
}
/** A WAV of a tenth of a second of one value. */
const wav = (page: Page, value: number, seconds = 0.1): Promise<number[]> => page.evaluate(async ([v, long]) => {
  const { encodeRecording } = await import('/lib/recorder-model.mjs' as string);
  return Array.from(encodeRecording(new Float32Array(Math.round(8000 * long)).fill(v), null, 8000, '16'));
}, [value, seconds]);
const file = (name: string, bytes: number[]) => ({ name, mimeType: 'audio/wav', buffer: Buffer.from(bytes) });

test('a file on a pad is copied into the project and into the map of the kit; Undo takes both back', async ({ page }) => {
  await openSong(page, BEAT);
  const dock = await padsOf(page), pad = dock.locator('[data-pad="1"]'), choose = dock.getByLabel('Sound of the pad');
  await pad.click();
  await choose.setInputFiles(file('Door Slam.wav', await wav(page, 0.5)));
  await expect(dock.getByText('Pad 1 plays door-slam.', { exact: true })).toBeVisible();
  expect(await mapOf('beat')).toContain('note-100:samples/beat-pads/door-slam');
  await expect(pad).toContainText('door-slam');
  // another file of the same name gets a number and a note of its own; the sound this pad alone had goes
  await choose.setInputFiles(file('Door Slam.wav', await wav(page, 0.25)));
  await expect(dock.getByText('Pad 1 plays door-slam-2.', { exact: true })).toBeVisible();
  expect(await mapOf('beat')).toMatch(/^"?note-101:samples\/beat-pads\/door-slam-2"?$/);
  await dock.getByRole('button', { name: 'Undo' }).click();
  await expect.poll(() => mapOf('beat')).toMatch(/door-slam"?$/);
  await dock.getByRole('button', { name: 'Back to the standard sound' }).click();
  await expect.poll(() => mapOf('beat')).toBe('');
  await expect(pad).toContainText('kick');
});

test('a file that is no sound, or too long, is refused and nothing changes', async ({ page }) => {
  await openSong(page, BEAT);
  const dock = await padsOf(page), choose = dock.getByLabel('Sound of the pad');
  await choose.setInputFiles({ name: 'song.txt', mimeType: 'text/plain', buffer: Buffer.from('x') });
  await expect(dock.getByText('song.txt is not a sound file.')).toBeVisible();
  await choose.setInputFiles({ name: 'broken.wav', mimeType: 'audio/wav', buffer: Buffer.from('x') });
  await expect(dock.getByText('broken.wav could not be read.')).toBeVisible();
  await choose.setInputFiles(file('long.wav', await wav(page, 0.1, 61)));
  await expect(dock.getByText('long.wav is longer than 60 seconds.')).toBeVisible();
  expect(await mapOf('beat')).toBe('');
});

test('in a song without drums the other pads keep the General MIDI kit, and the new block is silent', async ({ page }) => {
  await openSong(page, 'gm lead {\n  program 0\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n');
  const dock = await padsOf(page);
  expect(await page.evaluate(() => import('/app/keys-drums.js' as string).then((m) => m.drums.block()))).toBeNull();
  await dock.locator('[data-pad="3"]').click();
  await dock.getByLabel('Sound of the pad').setInputFiles(file('door.wav', await wav(page, 0.5)));
  await expect(dock.getByText('Pad 3 plays door.', { exact: true })).toBeVisible();
  await expect(dock.getByText('Kit: General MIDI kit + pads')).toBeVisible();
  await expect(dock.locator('[data-pad="4"]')).toContainText('Clap');
  expect(await mapOf('pads')).toContain('note-100:samples/pads-pads/door');
  expect(await valueOf('pads', 'kit')).toBe('samples/pads-pads');
  expect(await valueOf('pads', 'pattern')).toMatch(/^"?note-100:\.+"?$/);
  await dock.getByRole('button', { name: 'Undo' }).click();
  await expect(dock.getByText('Kit: General MIDI kit')).toBeVisible();
});

test('a colour of a pad is kept, and the Launchkey gets it', async ({ page }) => {
  await openSong(page, BEAT);
  let dock = await padsOf(page);
  await dock.locator('[data-pad="1"]').click();
  await dock.getByLabel('Colour of the pad').selectOption('Green');
  const look = () => page.evaluate(() => import('/app/midi-devices.js' as string).then((m) => m.devices.padLook(36)));
  expect(await look()).toMatchObject({ colour: '#4fc76a', lit: 21, dim: 23 });
  await page.reload();
  dock = await padsOf(page);
  await expect.poll(look).toMatchObject({ lit: 21, dim: 23 });   // the colours are kept for a song: it has to be open again
  await dock.locator('[data-pad="1"]').click();
  await expect(dock.getByLabel('Colour of the pad')).toHaveValue('green');
  await dock.getByLabel('Colour of the pad').selectOption('By kind of drum');
  expect(await look()).toMatchObject({ lit: 5, dim: 7 });
});

test('a sound whose file is gone is silent and says missing', async ({ page }) => {
  await openSong(page, BEAT);
  const dock = await padsOf(page);
  await dock.locator('[data-pad="1"]').click();
  await dock.getByLabel('Sound of the pad').setInputFiles(file('door.wav', await wav(page, 0.5)));
  await expect(dock.getByText('Pad 1 plays door.', { exact: true })).toBeVisible();
  await api('/api/project/file?path=samples/beat-pads/door.wav', { method: 'DELETE' });
  await page.reload();
  await expect((await padsOf(page)).locator('[data-pad="1"]')).toContainText('missing', { timeout: 15000 });
  expect(await page.evaluate(async () => { const { drums } = await import('/app/keys-drums.js' as string); await drums.prepare([100]); return drums.isGone(100); })).toBe(true);
});
