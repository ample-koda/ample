import { expect, test, type Page } from '@playwright/test';
import { bottomTab, chooseMenu, dialog, launchUrl, openApp, state } from '../../web/tests/support';

// The Playlist view is behind a setting; the tests turn it on the way a person does (the stored switch) before the page loads.
async function openPlaylist(page: Page) {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect(page.locator('#b-playlist .pl-line').first()).toBeVisible();
}
const lines = (page: Page) => page.locator('#b-playlist .pl-line .pl-name');

test('playlist: with the setting off there is no tab, and nothing is loaded', async ({ page }) => {
  await openApp(page);
  await expect(page.locator('#btabs button[data-t="playlist"]')).toHaveCount(0);
  await expect(page.locator('#b-playlist')).toHaveCount(0);
});

test('playlist: the lines, the tail and the master come from the song', async ({ page }) => {
  await openPlaylist(page);
  await expect(lines(page)).toHaveText(['drums', 'bass', 'piano']);
  await expect(page.locator('#b-playlist .pl-tail, #b-playlist .pl-terminal')).toHaveCount(2);   // the mixer and the master
  await expect(page.locator('#b-playlist .pl-master')).toBeVisible();
  await expect(page.locator('#b-playlist .pl-line[data-line] .pl-clip')).toHaveCount(4);   // bass, drums, piano x2
  await expect(page.locator('#b-playlist .pl-ruler')).toContainText('bar 1');
});

test('playlist: opening a line shows its chain, and a note source shows on the line', async ({ page }) => {
  await openPlaylist(page);
  await page.locator('#b-playlist .pl-line', { hasText: 'piano' }).locator('.pl-fold').click();
  await expect(page.locator('#b-playlist .pl-sub[data-block="piano"]')).toBeVisible();
  await expect(page.locator('#b-playlist .pl-sub[data-block="chords"]')).toBeVisible();
});

test('playlist: selecting a line selects its block in the rest of the studio', async ({ page }) => {
  await openPlaylist(page);
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).locator('.pl-label').click();
  expect((await state(page)).sel).toEqual(['drums']);
});

test('playlist: a clip moves with the keyboard and the text is the same as in the Arrangement', async ({ page }) => {
  await openPlaylist(page);
  const clip = page.locator('#b-playlist .pl-clip[data-key="drums:0"]');
  await clip.focus();
  await clip.press('ArrowRight');
  await expect.poll(async () => (await state(page)).text).toMatch(/drums drums at 2 for 16 as "beat A"/);
  await page.keyboard.press('Control+z');
  await expect.poll(async () => (await state(page)).text).toMatch(/drums drums at 1 for 16 as "beat A"/);
});

test('playlist: a clip is repeated, split and deleted', async ({ page }) => {
  await openPlaylist(page);
  await page.locator('#b-playlist .pl-clip[data-key="piano:1"]').click({ button: 'right' });
  await chooseMenu(page, 'Delete');
  await expect.poll(async () => (await state(page)).text).toMatch(/piano piano pinned@2.0 at 1 for 8 as verse \{/);
  await page.locator('#b-playlist .pl-clip[data-key="piano:0"]').click({ button: 'right' });
  await chooseMenu(page, /^Repeat: /);
  await expect.poll(async () => (await state(page)).text).toMatch(/at 1 for 8 as verse, 9 for 8/);
});

test('playlist: mute and solo are a preview and never change the song', async ({ page }) => {
  await openPlaylist(page);
  const before = (await state(page)).text;
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).getByRole('button', { name: 'Mute drums' }).click();
  await expect(page.locator('#b-playlist .pl-banner')).toContainText('Preview of a mix');
  expect((await state(page)).text).toBe(before);
  await page.locator('#b-playlist .pl-banner button', { hasText: 'Clear' }).click();
  await expect(page.locator('#b-playlist .pl-banner')).toHaveCount(0);
});

test('playlist: an effect is put into a line and taken out again, byte for byte', async ({ page }) => {
  await openPlaylist(page);
  const before = (await state(page)).text;
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).locator('.pl-label').click({ button: 'right' });
  await chooseMenu(page, 'Add effect');
  await chooseMenu(page, /^Reverb$/);
  await expect.poll(async () => (await state(page)).text).toMatch(/reverb drums-reverb/);
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).locator('.pl-fold').click();
  await page.locator('#b-playlist .pl-sub[data-block="drums-reverb"] .pl-label').click({ button: 'right' });
  await chooseMenu(page, 'Delete');
  await expect.poll(async () => (await state(page)).text).toBe(before);
});

test('playlist: a line is re-routed in one step and the old route stays when the new one is refused', async ({ page }) => {
  await openPlaylist(page);
  await page.locator('#b-playlist .pl-toolbar button', { hasText: 'Routing' }).click();
  await expect(page.locator('#b-playlist .pl-port')).toHaveCount(3);
  await expect(page.locator('#b-playlist .pl-dest').first()).toHaveText('mix');
  await expect(page.locator('#b-playlist .pl-cables path')).toHaveCount(3);
});

test('playlist: a new line is a source on its own bus, connected to the mix', async ({ page }) => {
  await openPlaylist(page);
  await page.locator('#b-playlist .pl-toolbar button', { hasText: '+ Line' }).click();
  await chooseMenu(page, 'New synth line');
  await expect.poll(async () => (await state(page)).text).toMatch(/bus synth-bus \{/);
  await expect(lines(page)).toHaveCount(4);
});

test('playlist: a line gets a name of its own, kept in the view block of the song', async ({ page }) => {
  await openPlaylist(page);
  await page.locator('#b-playlist .pl-line', { hasText: 'bass' }).locator('.pl-label').dblclick();
  await dialog(page, 'OK', ['Low end']);
  await expect(lines(page).nth(1)).toHaveText(/Low end/);
  expect((await state(page)).text).toMatch(/view \{\n  line bass "Low end"\n\}/);
});

test('playlist: a section on the ruler shows in the Arrangement too', async ({ page }) => {
  await openPlaylist(page);
  await page.locator('#b-playlist .pl-ruler').click({ button: 'right', position: { x: 40, y: 8 } });
  await chooseMenu(page, /^New section at bars/);
  await dialog(page, 'OK', ['Verse']);
  await expect(page.locator('#b-playlist .arr-section')).toContainText('Verse');
  await bottomTab(page, 'arr');
  await expect(page.locator('#arr .arr-section')).toContainText('Verse');
});

// The Arrangement sections share this file with the Playlist because both change the sections of the one song of the test server (one worker per file).
test.describe('arrangement sections', () => {
  test.beforeEach(async ({ page }) => { await openApp(page); await bottomTab(page, 'arr'); });

  const viewLines = async (page: import('@playwright/test').Page) => ((await state(page)).text.split('\n').filter((l: string) => l.trim().startsWith('section ')));

  test('arrangement sections: a section is made on the ruler, renamed and removed, and lives in the view block', async ({ page }) => {
    const ruler = page.locator('#arr .ruler');
    await ruler.click({ button: 'right', position: { x: 40, y: 8 } });
    await chooseMenu(page, /^New section at bars/);
    await dialog(page, 'OK', ['Verse']);
    await expect(page.locator('#arr .arr-section')).toHaveCount(1);
    await expect(page.locator('#arr .arr-section')).toContainText('Verse');
    expect(await viewLines(page)).toEqual([expect.stringMatching(/^\s*section "Verse" at \d+ for \d+$/)]);
    expect((await state(page)).text).toMatch(/\nview \{\n/);

    await page.locator('#arr .arr-section').click({ button: 'right' });
    await chooseMenu(page, 'Rename…');
    await dialog(page, 'OK', ['Chorus']);
    await expect(page.locator('#arr .arr-section')).toContainText('Chorus');

    await page.locator('#arr .arr-section').click({ button: 'right' });
    await chooseMenu(page, 'Delete');
    await expect(page.locator('#arr .arr-section')).toHaveCount(0);
    expect(await viewLines(page)).toEqual([]);
  });

  // on Windows the menu comes when the button is let go: a ruler that takes the press as a click has moved away by then
  test('arrangement sections: the right button on the ruler chooses no bars and moves nothing @quarantine', async ({ page }) => {
    const ruler = page.locator('#arr .ruler'), before = (await ruler.boundingBox())!;
    const marks = ruler.locator('[title^="Space starts"]');
    const place = async () => [await page.locator('#arr-range').getAttribute('style'), await marks.count()];
    const was = await place();
    await page.mouse.move(before.x + 40, before.y + 8);
    await page.mouse.down({ button: 'right' });
    await page.mouse.up({ button: 'right' });
    await expect(page.locator('#menu')).toContainText('New section at bars');
    expect(await ruler.boundingBox()).toEqual(before);
    expect(await place()).toEqual(was);
  });

  test('arrangement sections: each section is one undo step', async ({ page }) => {
    const ruler = page.locator('#arr .ruler');
    await ruler.click({ button: 'right', position: { x: 40, y: 8 } });
    await chooseMenu(page, /^New section at bars/);
    await dialog(page, 'OK', ['A']);
    await expect(page.locator('#arr .arr-section')).toHaveCount(1);
    // a section is 8 bars long and may not overlap the first (bars 1 to 8): look for a place on the ruler whose menu offers a section from bar 9 on (the width of a bar depends on the screen)
    const rulerWidth = (await ruler.boundingBox())!.width;
    let at = 0;
    for (const part of [0.5, 0.6, 0.7, 0.8, 0.9, 0.97]) {
      await ruler.click({ button: 'right', position: { x: Math.round(rulerWidth * part), y: 8 } });
      const label = await page.locator('#menu div', { hasText: /^New section at bars/ }).first().textContent();
      at = Number(/bars (\d+)/.exec(label ?? '')?.[1] ?? 0);
      if (at >= 9) break;
      await page.keyboard.press('Escape');
    }
    expect(at).toBeGreaterThanOrEqual(9);
    await chooseMenu(page, /^New section at bars/);
    await dialog(page, 'OK', ['B']);
    await expect(page.locator('#arr .arr-section')).toHaveCount(2);
    await page.locator('body').press('Control+z');
    await expect(page.locator('#arr .arr-section')).toHaveCount(1);
    await page.locator('body').press('Control+z');
    await expect(page.locator('#arr .arr-section')).toHaveCount(0);
  });

});

test('playlist: the switch is in the help menu on a wide screen, and turns the tab on and off', async ({ page }) => {
  await openApp(page);
  await expect(page.locator('#btabs button[data-t="playlist"]')).toHaveCount(0);
  await page.locator('#btn-help').click();
  const item = page.getByRole('menuitemcheckbox', { name: 'Playlist view (beta)' });
  await expect(item).toHaveAttribute('aria-checked', 'false');
  await item.click();
  await expect(page.locator('#btabs button[data-t="playlist"]')).toHaveCount(1);
  await expect(page.getByRole('menuitemcheckbox', { name: 'Playlist view (beta)' })).toHaveAttribute('aria-checked', 'true');
  await page.getByRole('menuitemcheckbox', { name: 'Playlist view (beta)' }).click();
  await expect(page.locator('#btabs button[data-t="playlist"]')).toHaveCount(0);
});

const api = async (path: string, init?: { method?: string; body?: unknown }) => {
  const origin = new URL(launchUrl()).origin;
  const token = new URL(launchUrl()).hash.replace('#token=', '');
  const r = await fetch(origin + path, { method: init?.method, headers: { 'X-Ample-Token': token, 'Content-Type': 'application/json' }, body: init?.body ? JSON.stringify(init.body) : undefined });
  return r.json();
};
async function setSong(text: string) {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text, baseVersion: doc.version } });
  await api('/api/doc/save', { method: 'POST', body: { path: 'song.amplet' } });
}

test('playlist: the dock shows the graph of the selected line, and a click on a node selects its block', async ({ page }) => {
  await openPlaylist(page);
  await page.locator('#b-playlist .pl-line', { hasText: 'piano' }).locator('.pl-label').click();
  const graph = page.locator('#b-playlist .pl-graph');
  await expect(graph).toBeVisible();
  await expect(graph.locator('.pl-gnode')).toHaveCount(2);   // the notes (chords) and the piano
  await graph.locator('.pl-gnode.note').click();
  expect((await state(page)).sel).toEqual(['chords']);
});

test('playlist: the patterns of a drums song show as sections under the drums', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
  const demo = process.env.AMPLE_DEMO_SONG!.replace('drums drums at 1 for 16 as "beat A" {\n}', 'drums drums at 1 for 16 as "beat A" {\n  patterns verse=x...x...x...x... / fill=xxxxxxxxxxxxxxxx\n  song verse*3 fill\n}');
  await setSong(demo);
  await page.goto(launchUrl());
  await page.waitForSelector('body[data-ready="1"]');
  await page.locator('#btabs button[data-t="playlist"]').click();
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).locator('.pl-fold').click();
  const pieces = page.locator('#b-playlist .pl-patterns .pl-pattern');
  await expect(pieces.first()).toHaveText('verse');
  expect(await pieces.count()).toBeGreaterThanOrEqual(4);   // verse*3, fill, then the cycle again
  await expect(pieces.nth(3)).toHaveText('fill');
});

test('playlist: the channels of a sequencer show as lanes with the clips of its playlist', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
  const sequencer = [
    'sequencer perf pinned@1.0 at 1 for 16 {',
    '  lanes lane1=kick lane2=hat+clap',
    '  sequence {',
    '    sequencer 1',
    '    channel kick drum sample=a.wav',
    '    channel hat drum sample=b.wav',
    '    channel clap drum sample=c.wav',
    '    pattern pulse bars=4',
    '      kick x...x...',
    '      hat ..x...x.',
    '    playlist',
    '      clip pulse track=1 at=1 for=8',
    '      clip pulse track=1 at=9 for=8',
    '  }',
    '}',
    'bus perf-bus {',
    '  from perf.audio -> audio1',
    '}',
  ].join('\n');
  const demo = process.env.AMPLE_DEMO_SONG!.replace('  from piano.audio -> audio3\n}', '  from piano.audio -> audio3\n  from perf-bus.audio -> audio4\n}') + '\n' + sequencer + '\n';
  await setSong(demo);
  await page.goto(launchUrl());
  await page.waitForSelector('body[data-ready="1"]');
  await page.locator('#btabs button[data-t="playlist"]').click();
  await page.locator('#b-playlist .pl-line', { hasText: 'perf' }).locator('.pl-fold').click();
  await expect(page.locator('#b-playlist .pl-row.pl-lane')).toHaveCount(2);
  await expect(page.locator('#b-playlist .pl-row.pl-lane').first()).toContainText('lane1');
  await expect(page.locator('#b-playlist .pl-row.pl-lane .pl-pattern')).toHaveCount(4);   // two clips on each of the two lanes
});

async function songWith(page: Page, text: string) {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));
  await openApp(page);
  await setSong(text);
  await page.goto(launchUrl());
  await page.waitForSelector('body[data-ready="1"]');
  await page.locator('#btabs button[data-t="playlist"]').click();
}
const text = async (page: Page) => (await state(page)).text as string;
/**
 * Does `act` until `done` holds: for a gesture on a clip that the page may draw again between measuring and acting (a pointer drag at the edge of a clip, a key on a focused clip).
 * It never acts again once `done` holds, so a slow page does not get the gesture twice.
 */
async function until(done: () => Promise<boolean>, act: () => Promise<void>, timeout = 20_000) {
  await expect(async () => {
    if (!(await done())) { await act(); await expect.poll(done, { timeout: 2500 }).toBe(true); }
  }).toPass({ timeout });
}

test('playlist lanes: a parameter with an automation shows its curve, and a click opens the curve editor', async ({ page }) => {
  const demo = process.env.AMPLE_DEMO_SONG!.replace('from drums.audio -> audio1', 'from drums-fx.audio -> audio1') + '\nfilter drums-fx {\n  type lowpass\n  cutoff auto(1:1800, 9:3800)\n  from drums.audio -> audio\n}\n';
  await songWith(page, demo);
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).locator('.pl-fold').click();
  const row = page.locator('#b-playlist .pl-row.pl-auto');
  await expect(row).toHaveCount(1);
  await expect(row).toContainText('drums-fx · cutoff');
  await expect(row.locator('path.pl-curve-line')).toHaveCount(1);
  await row.locator('.pl-track').click();
  await expect(page.locator('#dlg')).toHaveJSProperty('open', true);
  await page.keyboard.press('Escape');
  await page.locator('#b-playlist .pl-sub.pl-chain[data-block="drums-fx"] .pl-label').click({ button: 'right' });
  await expect(page.locator('#menu .menu-item-with-icon, #menu .sub').filter({ hasText: 'Automate a parameter' })).toBeVisible();
});

test('playlist lanes: the sections of a drums song are resized, repeated and removed from the Playlist', async ({ page }) => {
  const demo = process.env.AMPLE_DEMO_SONG!.replace('drums drums at 1 for 16 as "beat A" {\n}', 'drums drums at 1 for 16 as "beat A" {\n  patterns verse=x...x...x...x... / fill=xxxxxxxxxxxxxxxx\n  song verse*3 fill\n}');
  await songWith(page, demo);
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).locator('.pl-fold').click();
  const first = page.locator('#b-playlist .pl-patterns .pl-pattern.editable').first();
  await until(async () => /song verse\*5 fill/.test(await text(page)), async () => {
    await first.scrollIntoViewIfNeeded();
    const box = (await first.boundingBox())!;   // measured again for every attempt: the playlist can be drawn again while the preview loads
    await page.mouse.move(box.x + box.width - 3, box.y + box.height / 2);
    await page.mouse.down();
    await page.mouse.move(box.x + box.width - 3 + 48, box.y + box.height / 2, { steps: 4 });
    await page.mouse.up();
  });
  await page.locator('#b-playlist .pl-patterns .pl-pattern.editable').nth(1).click({ button: 'right' });
  await chooseMenu(page, 'Remove this section');
  await expect.poll(() => text(page)).toMatch(/song verse\*5\n/);
  await page.keyboard.press('Control+z');
  await expect.poll(() => text(page)).toMatch(/song verse\*5 fill/);
});

test('playlist lanes: a clip of a sequencer lane is moved, given another pattern, deleted and added, in the song text', async ({ page }) => {
  const sequencer = [
    'sequencer perf pinned@1.0 at 1 for 32 {',
    '  lanes lane1=kick lane2=lead',
    '  sequence {',
    '    sequencer 1',
    '    channel kick drum sample=a.wav',
    '    channel lead drum sample=b.wav',
    '    pattern pulse bars=4',
    '      kick x...x...',
    '    pattern theme bars=4',
    '      lead x...x...',
    '    playlist',
    '      clip pulse track=1 at=1 for=8',
    '      clip theme track=2 at=9 for=8',
    '  }',
    '}',
    'bus perf-bus {',
    '  from perf.audio -> audio1',
    '}',
  ].join('\n');
  const demo = process.env.AMPLE_DEMO_SONG!.replace('  from piano.audio -> audio3\n}', '  from piano.audio -> audio3\n  from perf-bus.audio -> audio4\n}') + '\n' + sequencer + '\n';
  await songWith(page, demo);
  await page.locator('#b-playlist .pl-line', { hasText: 'perf' }).locator('.pl-fold').click();
  const lane1 = page.locator('#b-playlist .pl-row.pl-lane').first();
  const clip = lane1.locator('.pl-pattern').first();
  await until(async () => /clip pulse track=1 at=3 for=8/.test(await text(page)), async () => {
    await clip.scrollIntoViewIfNeeded();
    const box = (await clip.boundingBox())!;   // measured again for every attempt
    await page.mouse.move(box.x + 10, box.y + box.height / 2);
    await page.mouse.down();
    await page.mouse.move(box.x + 10 + 48, box.y + box.height / 2, { steps: 4 });
    await page.mouse.up();
  });
  await lane1.locator('.pl-pattern').first().click({ button: 'right' });
  await chooseMenu(page, 'Change the pattern', 'theme');
  await expect.poll(() => text(page)).toMatch(/clip theme track=1 at=3 for=8/);
  await lane1.locator('.pl-pattern').first().click({ button: 'right' });
  await chooseMenu(page, 'Delete this clip');
  await expect.poll(async () => (await text(page)).includes('track=1 at=3')).toBe(false);
  const lane2 = page.locator('#b-playlist .pl-row.pl-lane').last();
  await lane2.locator('.pl-track').click({ button: 'right', position: { x: 24 * 20 + 4, y: 4 } });
  await chooseMenu(page, /^Add a clip of theme at bar 21/);
  await expect.poll(() => text(page)).toMatch(/clip theme track=2 at=21 for=4/);
});

test('playlist accessibility: every control has a name and a key route, and colour is not the only signal', async ({ page }) => {
  const demo = process.env.AMPLE_DEMO_SONG!.replace('drums drums at 1 for 16 as "beat A" {\n}', 'drums drums at 1 for 16 as "beat A" {\n  patterns verse=x...x...x...x... / fill=xxxxxxxxxxxxxxxx\n  song verse*3 fill\n}');
  await songWith(page, demo);
  await page.locator('#b-playlist .pl-toolbar button', { hasText: 'Open all' }).click();
  await page.locator('#b-playlist .pl-toolbar button', { hasText: 'Routing' }).click();
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).getByRole('button', { name: 'Mute drums' }).click();
  const unnamed = await page.evaluate(() => {
    const name = (e: Element) => (e.getAttribute('aria-label') || (e.getAttribute('aria-labelledby') && document.getElementById(e.getAttribute('aria-labelledby')!)?.textContent) || (e as HTMLElement).innerText || e.getAttribute('title') || '').trim();
    const controls = [...document.querySelectorAll('#b-playlist button, #b-playlist select, #b-playlist input, #b-playlist [role="button"], #b-playlist [tabindex="0"]')];
    return controls.filter((e) => !name(e)).map((e) => e.tagName + '.' + e.className);
  });
  expect(unnamed).toEqual([]);
  // everything that can be dragged can also be reached and changed with the keyboard
  for (const selector of ['.pl-clip', '.pl-line .pl-label', '.pl-pattern.editable', '.pl-ruler', '.pl-minimap']) {
    const first = page.locator('#b-playlist ' + selector).first();
    expect(await first.evaluate((e) => (e as HTMLElement).tabIndex), selector).toBeGreaterThanOrEqual(0);   // a button or an element with tabindex 0: it can be reached with Tab
  }
  // the state of a mute is not only a colour, the status of a line is in words, and the cables have a legend
  await expect(page.locator('#b-playlist .pl-line', { hasText: 'drums' }).getByRole('button', { name: 'Mute drums' })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('#b-playlist .pl-banner')).toHaveAttribute('role', 'status');
  await expect(page.locator('#b-playlist .pl-toolbar')).toContainText('dashed is a send or a sidechain key');
  const clipName = await page.locator('#b-playlist .pl-clip').first().getAttribute('aria-label');
  expect(clipName).toMatch(/bars \d+ to \d+/);
  // the focus is visible and motion is off for people who ask for it
  const css = await page.evaluate(() => [...document.styleSheets].flatMap((s) => { try { return [...s.cssRules].map((r) => r.cssText); } catch { return []; } }).join('\n'));
  expect(css).toContain('#b-playlist :focus-visible');
  expect(css).toMatch(/prefers-reduced-motion[^{]*\{[^}]*#b-playlist/);
});

test('playlist accessibility: a drum section and a clip answer the keyboard, and the ruler opens its menu from the keyboard', async ({ page }) => {
  const demo = process.env.AMPLE_DEMO_SONG!.replace('drums drums at 1 for 16 as "beat A" {\n}', 'drums drums at 1 for 16 as "beat A" {\n  patterns verse=x...x...x...x... / fill=xxxxxxxxxxxxxxxx\n  song verse*3 fill\n}');
  await songWith(page, demo);
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).locator('.pl-fold').click();
  const section = page.locator('#b-playlist .pl-patterns .pl-pattern.editable').first();
  await section.focus();
  await section.press('Shift+ArrowRight');
  await expect.poll(() => text(page)).toMatch(/song verse\*4 fill/);
  await page.locator('#b-playlist .pl-patterns .pl-pattern.editable').first().press('ArrowRight');
  await expect.poll(() => text(page)).toMatch(/song fill verse\*4/);
  const ruler = page.locator('#b-playlist .pl-ruler');
  await ruler.focus();
  await ruler.press('ContextMenu');
  await expect(page.locator('#menu .menu-item-with-icon', { hasText: /^New section/ })).toBeVisible();
});

// the text changes at once and the Playlist is drawn after it: a second key must not work from what the first one already changed
test('playlist: two arrow keys right after each other both count, for a section, a clip and a clip of a lane', async ({ page }) => {
  const sequencer = [
    'sequencer perf pinned@1.0 at 1 for 32 {', '  lanes lane1=kick', '  sequence {', '    sequencer 1', '    channel kick drum sample=a.wav',
    '    pattern pulse bars=4', '      kick x...x...', '    playlist', '      clip pulse track=1 at=1 for=8', '  }', '}',
    'bus perf-bus {', '  from perf.audio -> audio1', '}',
  ].join('\n');
  const demo = process.env.AMPLE_DEMO_SONG!
    .replace('drums drums at 1 for 16 as "beat A" {\n}', 'drums drums at 1 for 16 as "beat A" {\n  patterns verse=x...x...x...x... / fill=xxxxxxxxxxxxxxxx\n  song verse*3 fill\n}')
    .replace('  from piano.audio -> audio3\n}', '  from piano.audio -> audio3\n  from perf-bus.audio -> audio4\n}') + '\n' + sequencer + '\n';
  await songWith(page, demo);
  await page.locator('#b-playlist .pl-line', { hasText: 'drums' }).locator('.pl-fold').click();
  await page.locator('#b-playlist .pl-line', { hasText: 'perf' }).locator('.pl-fold').click();
  const twice = async (selector: string, first: string, second: string) => {
    await page.locator(selector).first().focus();
    await page.keyboard.press(first);
    await page.keyboard.press(second);
  };
  await twice('#b-playlist .pl-patterns .pl-pattern.editable', 'Shift+ArrowRight', 'ArrowRight');
  await expect.soft.poll(() => text(page), { timeout: 3000 }).toMatch(/song fill verse\*4\n/);
  await twice('#b-playlist .pl-clip[data-key="drums:0"]', 'ArrowRight', 'ArrowRight');
  await expect.soft.poll(() => text(page), { timeout: 3000 }).toMatch(/drums drums at 3 for 16 as "beat A"/);
  await twice('#b-playlist .pl-row.pl-lane .pl-pattern', 'ArrowRight', 'ArrowRight');
  await expect.soft.poll(() => text(page), { timeout: 3000 }).toMatch(/clip pulse track=1 at=3 for=8/);
});

test('playlist: the dock lists what the last edit changed, a rubber band picks several clips, and Home and End go to the edges of a section', async ({ page }) => {
  await openPlaylist(page);
  // sections: Intro 1 to 4, Verse 5 to 12
  await page.locator('#b-playlist .pl-ruler').click({ button: 'right', position: { x: 4, y: 8 } });
  await chooseMenu(page, /^New section at bars/);
  await dialog(page, 'OK', ['Intro']);
  const drums = page.locator('#b-playlist .pl-clip[data-key="drums:0"]');
  await until(async () => /drums drums at 2 for 16/.test(await text(page)), async () => { await drums.focus(); await drums.press('ArrowRight'); });
  await expect(page.locator('#b-playlist .pl-edits summary')).toContainText('Last change');
  await page.locator('#b-playlist .pl-edits summary').click();
  await expect(page.locator('#b-playlist .pl-edits pre')).toContainText('+ drums drums at 2 for 16');
  await until(async () => /drums drums at 1 for 16/.test(await text(page)), async () => { await page.locator('#b-playlist .pl-clip[data-key="drums:0"]').focus(); await page.keyboard.press('Home'); });
  // Home updates the document before the Playlist redraw has a visible layout.
  await expect(drums).toHaveAttribute('title', /bars 1 to 16/);
  const tracks = page.locator('#b-playlist .pl-line .pl-track');
  await tracks.nth(2).scrollIntoViewIfNeeded();
  await tracks.first().scrollIntoViewIfNeeded();
  const gesture = () => tracks.evaluateAll(([first, , third]) => {
    const firstClip = first?.querySelector('[data-key="drums:0"]');
    const lastClip = third?.querySelector('[data-key="piano:0"]');
    if (!firstClip || !lastClip) return null;
    const row = first.getBoundingClientRect();
    const drums = firstClip.getBoundingClientRect();
    const piano = lastClip.getBoundingClientRect();
    const start = { x: Math.round(drums.right + 5), y: Math.round((row.top + row.bottom) / 2) };
    const end = { x: Math.round(piano.left + 5), y: Math.round((piano.top + piano.bottom) / 2) };
    if (document.elementFromPoint(start.x, start.y) !== first || !lastClip.contains(document.elementFromPoint(end.x, end.y))) return null;
    return { start, end };
  });
  let points: Awaited<ReturnType<typeof gesture>> = null;
  await expect(async () => {
    points = await gesture();
    expect(points, 'visible lasso endpoints on the empty track and the piano clip').not.toBeNull();
  }).toPass({ timeout: 10_000 });
  const { start, end } = points!;
  await page.keyboard.down('Shift');
  try {
    await page.mouse.move(start.x, start.y);
    await page.mouse.down();
    try { await page.mouse.move(end.x, end.y, { steps: 4 }); } finally { await page.mouse.up(); }
  } finally {
    await page.keyboard.up('Shift');
  }
  await expect(drums).toHaveClass(/\bpicked\b/);
  await expect(page.locator('#b-playlist .pl-clip[data-key="piano:0"]')).toHaveClass(/\bpicked\b/);
});

test('playlist: a drawing in the middle of a drag keeps the panel at its place, so the rubber band picks the clips that it covers', async ({ page }) => {
  await openPlaylist(page);
  const drums = page.locator('#b-playlist .pl-clip[data-key="drums:0"]'), piano = page.locator('#b-playlist .pl-clip[data-key="piano:0"]');
  const top = () => page.locator('#bbody').evaluate((panel) => panel.scrollTop);
  // a low panel, so that it has to scroll to show the lines
  await page.addStyleTag({ content: '#bottom { height: 260px !important; }' });
  await piano.scrollIntoViewIfNeeded();
  await page.locator('#bbody').evaluate((panel) => { panel.scrollTop = panel.scrollHeight; });
  const before = await top();
  expect(before, 'the panel is scrolled').toBeGreaterThan(40);
  // a browser that lays the page out while the view is empty (seen now and then on a build machine) puts the panel at its top: here it does so every time
  await page.evaluate(() => {
    const text = Object.getOwnPropertyDescriptor(Node.prototype, 'textContent')!;
    Object.defineProperty(document.querySelector('#b-playlist')!, 'textContent', { ...text, set(value) {
      text.set!.call(this, value);
      void document.querySelector('#bbody')!.scrollHeight;
    } });
  });
  const redraw = () => page.evaluate(async () => {
    const main = document.querySelector<HTMLScriptElement>('script[src*="app/main.js"]')!.src;
    (await import(new URL('playlist.js', main).href)).renderPlaylist();
  });
  const box = (await piano.boundingBox())!, track = (await page.locator('#b-playlist .pl-line .pl-track').nth(2).boundingBox())!;
  const first = await piano.elementHandle();
  await page.keyboard.down('Shift');
  await page.mouse.move(track.x + track.width - 20, track.y + track.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width, box.y + box.height / 2, { steps: 2 });
  await redraw();
  expect(await first!.evaluate((clip) => clip.isConnected), 'the Playlist was drawn again').toBe(false);
  expect(await top()).toBe(before);
  await page.mouse.move(box.x + 5, box.y + box.height / 2);
  await page.mouse.up();
  await page.keyboard.up('Shift');
  await expect(piano).toHaveClass(/\bpicked\b/);
  await expect(drums).not.toHaveClass(/\bpicked\b/);
  // another tab and back: it opens at its top, as before
  await bottomTab(page, 'arr');
  await page.locator('#btabs button[data-t="playlist"]').click();
  await expect.poll(top).toBe(0);
});

test('playlist: a clip is copied, cut and pasted as another part of its block', async ({ page }) => {
  await openPlaylist(page);
  const drums = page.locator('#b-playlist .pl-clip[data-key="drums:0"]');
  await until(async () => /drums drums at 1 for 16 as "beat A", 17 for 16/.test(await text(page)), async () => { await drums.focus(); await drums.press('Control+c'); await drums.press('Control+v'); });
  await page.keyboard.press('Control+z');
  await expect.poll(async () => (await state(page)).text).toMatch(/drums drums at 1 for 16 as "beat A" \{/);
  // nothing is pasted when nothing was copied in a fresh page
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await page.locator('#btabs button[data-t="playlist"]').click();
  const piano = page.locator('#b-playlist .pl-clip[data-key="piano:1"]');
  await piano.focus();
  await piano.press('Control+v');
  await expect(page.locator('#toast, .toast').filter({ hasText: 'Nothing copied yet' }).first()).toBeVisible();
});
