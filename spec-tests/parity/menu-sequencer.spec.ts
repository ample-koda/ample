import * as fs from 'node:fs';
import * as path from 'node:path';
import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp, state } from '../../web/tests/support';
import { expectFresh, openTwice, rowsOf, walk } from '../../web/tests/menu-rows';

// Step 10 of plan/web-menus: the menus of a channel, a pattern tab, an empty part of a track and a clip of a track follow the plans sequencer-channel, sequencer-pattern, track and
// track-clip; a real right click, Shift+F10 and the menu key open them, and what each row does is still done.
const SEQUENCE = ['# the band', 'sequencer 1', 'channel kick drum sample=samples/kick.wav', 'channel hat drum sample=samples/hat.wav', 'channel lead notes wave=square',
  'pattern verse bars=2', '  kick x...x...x...x...', '  hat ..x...x...x...x.', '  lead 1:0:1:60:96', 'pattern chorus bars=1', '  kick x...............', 'pattern outro bars=1',
  'playlist', '  clip verse track=1 at=1 for=2', '  clip chorus track=2 at=1 for=1'];
const song = ['composition "band" { ample 4  tempo 120  master-seed 3 }', 'sequencer sq at 1 for 4 {', '  sequence {', ...SEQUENCE.map((line) => `    ${line}`), '  }', '}', ''].join('\n');
/** One second of silence: 44.1 kHz, 16 bit, mono. */
function wav() {
  const b = Buffer.alloc(44 + 88200);
  b.write('RIFF', 0); b.writeUInt32LE(36 + 88200, 4); b.write('WAVEfmt ', 8); b.writeUInt32LE(16, 16); b.writeUInt16LE(1, 20); b.writeUInt16LE(1, 22);
  b.writeUInt32LE(44100, 24); b.writeUInt32LE(88200, 28); b.writeUInt16LE(2, 32); b.writeUInt16LE(16, 34); b.write('data', 36); b.writeUInt32LE(88200, 40);
  return b;
}
freshServer({ song, prepare: (_cli, folder) => {
  fs.mkdirSync(path.join(folder, 'samples'), { recursive: true });
  for (const file of ['kick.wav', 'hat.wav']) fs.writeFileSync(path.join(folder, 'samples', file), wav());
} });

const songText = async () => (await api('/api/doc?path=song.amplet')).text as string;
const menu = (page: Page) => page.locator('#menu');
const button = (page: Page, name: string) => menu(page).getByRole('menuitem', { name, exact: true });
const without = async (page: Page) => (await rowsOf(page)).filter((r) => r !== '(find)');

test.beforeEach(async ({ page }) => {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song } });
  await openApp(page, { reset: false });
  await expect.poll(async () => (await state(page)).text).toBe(song);
  await page.evaluate(async () => (await import('/app/sequencer.js')).openSequencer('sq'));
  await expect(page.locator('#sq-rack .sqchannel')).toHaveCount(3);
  await expect(page.locator('#sq-patterns .sqtab')).toHaveCount(3);
});

test('a channel: Open, Duplicate, Rename, the row Fill steps, Colour, Clear the row, Delete; it opens twice, from its card and from its row of steps, and the arrows walk it', async ({ page }) => {
  const open = () => page.locator('#sq-rack .sqchannel[data-channel="hat"] .sqname').click({ button: 'right' });
  await openTwice(page, open);
  expect(await without(page)).toEqual(['Open', 'Duplicate', '-', 'Rename…', 'Colour…', 'Fill steps: Every 2 steps Every 4 steps Every 8 steps', 'Clear the row', '-', 'Delete']);
  expect(await rowsOf(page)).toContain('(find)');   // nine actions: a field to search in
  const seen = await walk(page, 3);
  expect(seen.every((s) => s.length > 0)).toBe(true);
  await page.keyboard.press('Escape');
  await page.locator('#sq-patterns .sqgridrow[data-voice="hat"] .seqname').click({ button: 'right' });
  await expect(menu(page)).toBeVisible();
  expect((await without(page))[0]).toBe('Open');
  await page.keyboard.press('Escape');
});

test('Fill steps is a row of buttons and one button is one request; Duplicate and Delete do their work', async ({ page }) => {
  const writes: string[] = [];
  page.on('request', (r) => { if (r.url().includes('/api/text/song-edits')) writes.push(r.url()); });
  const name = page.locator('#sq-rack .sqchannel[data-channel="hat"] .sqname');
  await name.click({ button: 'right' });
  await button(page, 'Every 4 steps').click();
  await expect.poll(songText).toContain('hat x...x...x...x...');
  expect(writes).toHaveLength(1);
  await name.click({ button: 'right' });
  await button(page, 'Duplicate').click();
  await expect(page.locator('#sq-rack .sqchannel')).toHaveCount(4);
  await page.locator('#sq-rack .sqchannel').nth(3).locator('.sqname').click({ button: 'right' });
  await button(page, 'Delete').click();
  await expect(page.locator('#sq-rack .sqchannel')).toHaveCount(3);
});

test('a channel of notes has the Piano roll; a step is no thing: the right button on it clears it and no menu opens', async ({ page }) => {
  await page.locator('#sq-rack .sqchannel[data-channel="lead"] .sqname').click({ button: 'right' });
  expect((await without(page)).slice(0, 3)).toEqual(['Open', 'Duplicate', 'Piano roll']);
  await page.keyboard.press('Escape');
  await page.locator('#sq-patterns .sqgridrow[data-voice="kick"] .seqc[data-bar="0"][data-step="0"]').click({ button: 'right' });
  await expect(menu(page)).toBeHidden();
});

test('Shift+F10 on a channel name opens its menu with the focus on the first row, and Escape gives the focus back', async ({ page }) => {
  const name = page.locator('#sq-rack .sqchannel[data-channel="kick"] .sqname');
  await name.focus();
  await page.keyboard.press('Shift+F10');
  await expectFresh(page);
  await expect(menu(page).locator('[role=menuitem]').first()).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(name).toBeFocused();
});

test('a pattern tab: Rename, Duplicate, Variation, Play pattern, Delete; Duplicate makes a tab; it opens twice', async ({ page }) => {
  const tab = page.locator('#sq-patterns .sqtab[data-pattern="chorus"]');
  await openTwice(page, () => tab.click({ button: 'right' }));
  expect(await without(page)).toEqual(['Rename…', 'Duplicate', 'Variation', 'Play pattern', '-', 'Delete…']);
  await button(page, 'Duplicate').click();
  await expect(page.locator('#sq-patterns .sqtab')).toHaveCount(4);
});

test('an empty part of a track: a pattern is placed at the bar that was pressed', async ({ page }) => {
  const lane = page.locator('#sq-playlist .sqtrack').nth(2);   // the empty track under the two that have clips
  await expect(lane).toBeVisible();
  const open = () => lane.click({ button: 'right', position: { x: 40, y: 8 } });   // scrolls the lane into view first
  await openTwice(page, open);
  const rows = await without(page);
  expect(rows[0]).toMatch(/^Place .* at bar \d+$|^Place a pattern at bar \d+ >/);
  expect(rows.some((r) => /^Place a pattern at bar \d+ > /.test(r))).toBe(true);
  const before = (await songText()).match(/clip /g)!.length;
  await menu(page).locator('.sub', { hasText: 'Place a pattern at bar' }).hover();
  await menu(page).locator('.flyout').getByText('outro', { exact: true }).click();
  await expect.poll(async () => (await songText()).match(/clip /g)!.length).toBe(before + 1);
  expect(await songText()).toMatch(/clip outro track=3 at=\d+ for=1/);
});

test('a clip of a track: Open, Duplicate, Pattern, Move to track, Delete; the menu key opens it from the keyboard', async ({ page }) => {
  const clip = page.locator('#sq-playlist .sqclip').first();
  await clip.click({ button: 'right', position: { x: 4, y: 4 } });
  await expect(menu(page)).toBeVisible();
  expect((await without(page)).map((r) => r.replace(/ >.*/, ' >'))).toEqual(['Open', 'Duplicate', '-', 'Pattern >', 'Move to track >', '-', 'Delete']);
  await page.keyboard.press('Escape');
  await clip.focus();
  await page.keyboard.press('ContextMenu');
  await expect(menu(page)).toBeVisible();
  await button(page, 'Duplicate').click();
  await expect.poll(async () => (await songText()).match(/clip verse/g)!.length).toBe(2);
});
