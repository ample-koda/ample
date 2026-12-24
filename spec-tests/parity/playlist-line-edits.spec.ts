import { expect, test, type Page } from '@playwright/test';
import { api, chooseMenu, dialog, openApp, state } from '../../web/tests/support';

// The edits of a line through the menus of the Playlist. What each edit writes is held by spec-tests/twins/playlist-edits.json; here the way a person takes.
const song = `composition "lines" { ample 3  tempo 120  master-seed 7 }

midi-clip riff at 1 for 4 {
  notes 1:0:1:60:90
}
synth lead {
  from riff.notes -> notes
}
eq tone frozen {
  from lead.audio -> audio
  low 3 dB
}
pan side {
  from tone.audio -> audio
  pan 20
}
drums beat {
  pattern "kick:x...x...x...x..."
}
compressor squash {
  from beat.audio -> audio
  from tone.audio -> key
}
bus spare {
}
bus mix {
  from side.audio -> audio1
  from squash.audio -> audio2
}
master master {
  from mix.audio -> audio
}
`;

async function openPlaylist(page: Page, text = song) {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text, baseVersion: doc.version } });
  await api('/api/doc/save', { method: 'POST', body: { path: 'song.amplet' } });
  // the page keeps the text it shows when it goes away and puts it back on load, so it must show this song before the reload
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(text);
  await page.reload();
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(page.locator('#b-playlist .pl-line').first()).toBeVisible();
}
const text = async (page: Page) => (await state(page)).text as string;
const lineOf = (page: Page, name: string) => page.locator('#b-playlist .pl-line', { hasText: name }).first();

test('playlist lines: a step that something else reads too is not moved, and says why', async ({ page }) => {
  await openPlaylist(page);
  const before = await text(page);
  expect(before).toContain('eq tone frozen {');
  await lineOf(page, 'side').locator('.pl-fold').click();
  await page.locator('#b-playlist .pl-sub[data-block="side"] .pl-label').click({ button: 'right' });
  await chooseMenu(page, /^Move up/);
  await expect(page.locator('#toast')).toContainText('tone also feeds squash');   // the key of the compressor would hear something else
  expect(await text(page)).toBe(before);
});

test('playlist lines: a moved step keeps its flags and values', async ({ page }) => {
  await openPlaylist(page, song.replace('  from tone.audio -> key\n', ''));
  await lineOf(page, 'side').locator('.pl-fold').click();
  await page.locator('#b-playlist .pl-sub[data-block="side"] .pl-label').click({ button: 'right' });
  await chooseMenu(page, /^Move up/);
  await expect.poll(async () => await text(page)).toMatch(/from tone\.audio -> audio1/);
  const after = await text(page);
  expect(after).toMatch(/pan side \{\n\s+(pan 20\n\s+)?from lead\.audio -> audio/);
  expect(after).toContain('eq tone frozen {');
  expect(after).toContain('low 3 dB');
});

test('playlist lines: removing a line says what stays, and takes the rest', async ({ page }) => {
  await openPlaylist(page);
  await lineOf(page, 'side').locator('.pl-label').click({ button: 'right' });
  await chooseMenu(page, /^Remove the line/);
  await expect(page.getByText('Kept because other blocks read them')).toContainText('tone');
  await dialog(page, 'Remove');
  await expect.poll(async () => await text(page)).not.toMatch(/pan side/);
  const after = await text(page);
  expect(after).toMatch(/eq tone frozen \{/);
  expect(after).not.toContain('side.audio');
  await page.keyboard.press('Control+z');
  await expect.poll(async () => await text(page)).toMatch(/pan side/);
});

test('playlist lines: a new line gets notes and a bus of its own, also from the list with the other sources', async ({ page }) => {
  await openPlaylist(page);
  const add = page.locator('#b-playlist .pl-toolbar button', { hasText: '+ Line' });
  await add.click();
  await chooseMenu(page, 'New synth line');
  await expect.poll(async () => await text(page)).toMatch(/midi-clip synth-notes at 1 for 4 \{/);
  expect(await text(page)).toMatch(/from synth-bus\.audio -> audio3/);
  await add.click();
  await chooseMenu(page, 'Another source', 'New mda-epiano line');
  await expect.poll(async () => await text(page)).toMatch(/bus mda-epiano-bus \{/);
});

test('playlist lines: a line goes to another bus, and feeds one as a send', async ({ page }) => {
  await openPlaylist(page);
  const before = await text(page);
  await lineOf(page, 'squash').locator('.pl-label').click({ button: 'right' });
  await chooseMenu(page, 'Add a send to...', 'spare');
  await expect.poll(async () => await text(page)).toMatch(/bus spare \{\n\s+from squash\.audio -> audio1/);
  expect(before).not.toMatch(/from squash\.audio -> audio1/);
  await lineOf(page, 'side').locator('.pl-label').click({ button: 'right' });
  await chooseMenu(page, 'Route to another bus', 'spare');
  await expect.poll(async () => await text(page)).toMatch(/from side\.audio -> audio2/);
  expect(await text(page)).not.toMatch(/bus mix \{\n\s+from side\.audio/);
});
