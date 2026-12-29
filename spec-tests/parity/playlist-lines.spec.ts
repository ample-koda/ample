// The edits of the lines and clips of the Playlist through its menus: the rules are the shared ones of docs/song-edits.md, here the page asks for them and each is one undo step.
import { expect, test, type Page } from '@playwright/test';
import { api, chooseMenu, dialog, openApp, state } from '../../web/tests/support';

const SONG = `composition "lines" { ample 3  tempo 120  master-seed 1 }

drums beat at 1 for 4, 7 for 2 {
  pattern kick:x...x...x...x...
}

eq beat-eq {
  low 2 dB   # warm
  from beat.audio -> audio
}

volume beat-level {
  gain -3 dB
  from beat-eq.audio -> audio
}

bus beatbus {
  from beat-level.audio -> audio1
}

drums hats at 1 for 4 {
  pattern hat:x.x.x.x.x.x.x.x.
}

bus hatbus {
  from hats.audio -> audio1
}

bus mix {
  from beatbus.audio -> audio1
  from hatbus.audio -> audio2
}

master out {
  from mix.audio -> audio
}
`;

const text = async (page: Page) => (await state(page)).text as string;
const label = (page: Page, name: string) => page.locator('#b-playlist .pl-line', { hasText: name }).locator('.pl-label');

async function open(page: Page, song = SONG) {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
  const { version } = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text: song, baseVersion: version } });
  await openApp(page, { reset: false });
  await expect.poll(() => text(page)).toBe(song);
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(page.locator('#b-playlist .pl-line').first()).toBeVisible();
}

// one Ctrl+Z takes the whole edit back
async function undone(page: Page) {
  await page.keyboard.press('Control+z');
  await expect.poll(() => text(page)).toBe(SONG);
}

test('playlist lines: an effect moves along its chain, and one undo takes it back', async ({ page }) => {
  await open(page);
  await label(page, 'beat').locator('xpath=..').locator('.pl-fold').click();
  await page.locator('#b-playlist .pl-sub[data-block="beat-level"] .pl-label').click({ button: 'right' });
  await chooseMenu(page, 'Earlier');
  await expect.poll(() => text(page)).toMatch(/volume beat-level \{[^}]*from beat\.audio -> audio/);
  expect(await text(page)).toMatch(/from beat-level\.audio -> audio\n/);
  await undone(page);
  await page.locator('#b-playlist .pl-sub[data-block="beat-eq"] .pl-label').click({ button: 'right' });
  const earlier = page.locator('#menu .menu-ibtn[aria-label="Earlier"]');
  await expect(earlier).toHaveAttribute('aria-disabled', 'true');   // grey, with its reason
  await expect(earlier).toHaveAttribute('title', /It is already first/);
  expect(await text(page)).toBe(SONG);
});

test('playlist lines: a new effect and a new line are the chosen block', async ({ page }) => {
  await open(page);
  await label(page, 'hats').click({ button: 'right' });
  await chooseMenu(page, 'Add effect');
  await chooseMenu(page, /^Reverb$/);
  await expect.poll(() => text(page)).toMatch(/reverb hatbus-reverb \{/);
  expect((await state(page)).sel).toEqual(['hatbus-reverb']);
  await undone(page);
  await page.locator('#b-playlist .pl-toolbar button', { hasText: '+ Line' }).click();
  await chooseMenu(page, 'New synth line');
  await expect.poll(() => text(page)).toMatch(/synth synth \{[^]*from synth-notes\.notes -> notes[^]*midi-clip synth-notes at 1 for 4 \{[^]*bus synth-bus \{[^]*from synth\.audio -> audio1/);
  expect(await text(page)).toContain('from synth-bus.audio -> audio3');
  expect((await state(page)).sel).toEqual(['synth']);
  // the new line shows the clip of its notes, which goes to another line with the instrument that plays it
  await expect(page.locator('#b-playlist .pl-line .pl-clip[data-key="synth-notes:0"]')).toBeVisible();
  await page.locator('#b-playlist .pl-line .pl-clip[data-key="synth-notes:0"]').click({ button: 'right' });
  await chooseMenu(page, 'Move to line', /hat/);
  await expect.poll(() => text(page)).toMatch(/bus hatbus \{[^}]*from synth\.audio -> audio2/);
  await page.keyboard.press('Control+z');
  await expect.poll(() => text(page)).not.toMatch(/bus hatbus \{[^}]*from synth\.audio/);
  await undone(page);
});

test('playlist lines: a new line goes on the mixer that has one sound', async ({ page }) => {
  await open(page, `composition "one" { ample 3  tempo 120  master-seed 1 }

drums beat at 1 for 4 {
  pattern kick:x...x...x...x...
}

mixer console {
  inputs 4
  from beat.audio -> audio1
}

master out {
  from console.audio -> audio
}
`);
  await page.locator('#b-playlist .pl-toolbar button', { hasText: '+ Line' }).click();
  await chooseMenu(page, 'New synth line');
  await expect.poll(() => text(page)).toMatch(/bus synth-bus \{/);
  expect(await text(page)).toMatch(/mixer console \{[^}]*from synth-bus\.audio -> audio2/);
});

// the song with the line of the hats straight on the mix: no bus of its own
const NO_BUS = SONG.replace('  from hatbus.audio -> audio2', '  from hats.audio -> audio2').replace(/bus hatbus \{[^}]*\}\n\n/, '');

test('playlist lines: a clip does not go to a block that plays the whole song already', async ({ page }) => {
  await open(page, NO_BUS.replace('drums hats at 1 for 4 {', 'drums hats {'));
  await page.locator('#b-playlist .pl-clip[data-key="beat:1"]').click({ button: 'right' });
  await chooseMenu(page, 'Move to line', /hat/);
  await expect(page.locator('#toast').filter({ hasText: 'hats has no placement, so it plays the whole song already. Give it a placement first.' })).toBeVisible();
});

test('playlist lines: a line without a bus of its own takes the part itself', async ({ page }) => {
  await open(page, NO_BUS);
  await page.locator('#b-playlist .pl-clip[data-key="beat:1"]').click({ button: 'right' });
  await chooseMenu(page, 'Move to line', /hat/);
  await expect.poll(() => text(page)).toContain('drums hats at 1 for 4, 7 for 2 {');
  expect(await text(page)).toContain('drums beat at 1 for 4 {');
});

test('playlist lines: a clip goes to another line as a copy, and a copy of its block goes on its own bus', async ({ page }) => {
  await open(page);
  await page.locator('#b-playlist .pl-clip[data-key="beat:1"]').click({ button: 'right' });
  await chooseMenu(page, 'Move to line', /hat/);
  await expect.poll(() => text(page)).toContain('drums beat-moved at 7 for 2 {');
  expect(await text(page)).toContain('drums beat at 1 for 4 {');
  expect(await text(page)).toContain('from beat-moved.audio -> audio2');
  await undone(page);
  await page.locator('#b-playlist .pl-clip[data-key="hats:0"]').click({ button: 'right' });
  await chooseMenu(page, 'Copy as a new block');
  await expect(page.locator('#toast').filter({ hasText: 'Copied as hats-copy, on the bus hatbus.' })).toBeVisible();
  expect(await text(page)).toContain('from hats-copy.audio -> audio2');
  await undone(page);
});

test('playlist lines: a line gets a send and another bus, and is removed with its cable', async ({ page }) => {
  await open(page);
  await label(page, 'hats').click({ button: 'right' });
  await chooseMenu(page, 'Routing', 'Add a send to', 'beatbus');
  await expect.poll(() => text(page)).toContain('from hatbus.audio -> audio2\n}\n\ndrums hats');
  expect(await text(page)).toMatch(/bus mix \{[^}]*from hatbus\.audio -> audio2/);
  await undone(page);
  await label(page, 'hats').click({ button: 'right' });
  await chooseMenu(page, 'Routing', 'Route into', 'beatbus');
  await expect.poll(() => text(page)).not.toMatch(/bus mix \{[^}]*from hatbus/);
  await undone(page);
  await label(page, 'hats').click({ button: 'right' });
  await chooseMenu(page, 'Delete…');
  await dialog(page, 'Remove');
  await expect.poll(() => text(page)).toBe(SONG.replace(/drums hats [^]*?bus hatbus \{[^}]*\}\n\n/, '\n\n').replace('  from hatbus.audio -> audio2\n', ''));   // an empty line between blocks stays
  await undone(page);
});
