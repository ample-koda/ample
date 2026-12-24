import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

// The bar on top (issues 13, 29, 46, 47, 48, 62, 71, 72), with a real mouse and keyboard, for both workflows and for a person who never chose one.
freshServer();
const as = (page: Page, id: 'ample' | 'nectar' | null) => page.addInitScript((w) => { if (w) localStorage.setItem('ample.workflow', JSON.stringify(w)); }, id);
const tempo = async () => Number((await api('/api/doc?path=song.amplet')).project.tempo);
const undoSteps = (page: Page) => page.evaluate(() => import('/app/store.js' as string).then((s) => s.S.undo.length));

for (const id of ['ample', 'nectar', null] as const) {
  test(`${id ?? 'never chose'}: one Play, one Stop, one tempo and one metronome stand in the bar`, async ({ page }) => {
    await as(page, id);
    await openApp(page, { reset: false });
    const bar = page.getByRole('group', { name: 'Transport', exact: true });
    await expect(bar).toBeVisible();
    await expect(bar.locator('#btn-preview')).toHaveCount(1);
    await expect(bar.locator('#btn-stop')).toHaveCount(1);
    await expect(bar.getByRole('spinbutton', { name: 'Tempo' })).toHaveCount(1);
    await expect(page.getByRole('button', { name: 'Metronome' })).toHaveCount(1);
  });
}

test('a drag over the tempo writes once, when it is let go, and one Undo takes it back', async ({ page }) => {
  await as(page, 'nectar');
  await openApp(page, { reset: false });
  const box = page.locator('#tb-tempo'), before = await tempo(), steps = await undoSteps(page), at = (await box.boundingBox())!;
  await page.mouse.move(at.x + at.width / 2, at.y + at.height / 2);
  await page.mouse.down();
  await page.mouse.move(at.x + at.width / 2, at.y + at.height / 2 - 40, { steps: 8 });
  await expect(box).toHaveAttribute('aria-valuenow', String(before + 10));
  expect(await tempo()).toBe(before);   // the song is not written while the mouse is down
  await page.mouse.up();
  await expect.poll(tempo).toBe(before + 10);
  expect(await undoSteps(page)).toBe(steps + 1);
  await page.locator('#btn-undo').click();
  await expect.poll(tempo).toBe(before);
});

test('a typed tempo: Enter writes, Esc does not, a wrong one says why', async ({ page }) => {
  await openApp(page, { reset: false });
  const before = await tempo(), box = page.locator('#tb-tempo');
  await box.dblclick();
  await page.keyboard.press('Control+A');
  await page.keyboard.type('900');
  await page.keyboard.press('Enter');
  await expect(box.getByRole('alert').or(page.locator('.tb-error'))).toContainText('between 20 and 300');
  await page.keyboard.press('Escape');
  expect(await tempo()).toBe(before);
  await box.dblclick();
  await page.keyboard.press('Control+A');
  await page.keyboard.type('97,5');
  await page.keyboard.press('Enter');
  await expect.poll(tempo).toBe(97.5);
});

test('the metronome is switched in the bar and changes nothing in the song', async ({ page }) => {
  await openApp(page, { reset: false });
  const steps = await undoSteps(page), click = page.getByRole('button', { name: 'Metronome' });
  await click.click();
  await expect(click).toHaveAttribute('aria-pressed', 'true');
  expect(await undoSteps(page)).toBe(steps);
  await page.reload();
  await expect(page.getByRole('button', { name: 'Metronome' })).toHaveAttribute('aria-pressed', 'true');
});

test('a real click on the ruler while nothing plays sets where the song starts; Stop goes back to bar 1, and the song is not written', async ({ page }) => {
  await as(page, 'nectar');
  await openApp(page, { reset: false });
  const steps = await undoSteps(page), ruler = page.locator('#nectar-playlist .pl-ruler');
  await expect(ruler).toBeVisible();   // the Playlist is drawn a moment after the page is ready
  const box = (await ruler.boundingBox())!;
  await page.mouse.click(box.x + 150, box.y + box.height / 2);
  const mark = page.locator('#nectar-playlist .start-mark');
  await expect(mark).toHaveCount(1);
  const bar = Number(/bar (\d+)/.exec(String(await mark.getAttribute('title')))![1]);
  expect(bar).toBeGreaterThan(1);
  await expect(page.locator('#tb-place')).toHaveText(new RegExp(`^${String(bar).padStart(3, '0')}:1`));
  await page.locator('#btn-stop').click();
  await expect(page.locator('#tb-place')).toHaveText(/^001:1/);
  await expect(mark).toHaveCount(0);
  expect(await undoSteps(page)).toBe(steps);
});

test('Pattern plays the drums of a Beat round and round without a sequencer that is open, and Stop ends it', async ({ page }) => {
  test.setTimeout(120_000);
  await as(page, 'nectar');
  await openApp(page, { reset: false });
  const steps = await undoSteps(page), loop = () => page.evaluate(() => import('/app/loopplayer.js' as string).then((m) =>
    ({ playing: m.state().playing as boolean, position: m.state().position as number })));
  await page.locator('#tb-pattern').click();
  await expect(page.locator('#tb-pattern')).toHaveAttribute('aria-pressed', 'true');
  await page.locator('#btn-preview').click();
  await expect.poll(async () => (await loop()).playing, { timeout: 60_000 }).toBe(true);
  // one bar goes round: after more than two bars of time the place is still inside the first bar of the block
  await page.waitForTimeout(5000);
  expect((await loop()).playing).toBe(true);
  await expect(page.locator('#tb-place')).toHaveText(/^001:/);
  await page.locator('#btn-stop').click();
  await expect.poll(async () => (await loop()).playing).toBe(false);
  expect(await undoSteps(page)).toBe(steps);
  await page.locator('#tb-song').click();
  await expect(page.locator('#tb-song')).toHaveAttribute('aria-pressed', 'true');
});

// Space: in AMPLE it is the song, as it always was; in Nectar the player that is in front. Both with a build that stands ready, so that nothing else is made.
const loops = (page: Page) => page.evaluate(() => import('/app/loopplayer.js' as string).then((m) => m.state().playing as boolean));
const songPlays = (page: Page) => page.evaluate(() => (window as any).AMPLE_PLAYER.state().playing as boolean);
async function built(page: Page) {
  await page.keyboard.press('Control+b');
  await expect(page.locator('#btxt')).toHaveText('idle', { timeout: 120_000 });
  await page.locator('body').click({ position: { x: 5, y: 400 } });
}
for (const id of [null, 'ample'] as const) {
  test(`${id ?? 'never chose'}: Space plays and stops the song, also when Pattern was chosen before`, async ({ page }) => {
    test.setTimeout(180_000);
    await as(page, id);
    await page.addInitScript(() => localStorage.setItem('ample.sq.playMode', 'pattern'));
    await openApp(page, { reset: false });
    await expect(page.locator('#tb-pattern')).toBeHidden();
    await built(page);
    await page.keyboard.press('Space');
    await expect.poll(() => songPlays(page)).toBe(true);
    expect(await loops(page)).toBe(false);
    await page.keyboard.press('Space');
    await expect.poll(() => songPlays(page)).toBe(false);
  });
}

test('Nectar: Space plays the pattern when Pattern is chosen, pauses the song when Song is', async ({ page }) => {
  test.setTimeout(180_000);
  await as(page, 'nectar');
  await openApp(page, { reset: false });
  await page.evaluate(() => import('/app/store.js' as string).then((m) => m.build()));
  await expect(page.locator('#btxt')).toHaveText('idle', { timeout: 120_000 });
  await page.locator('#tb-pattern').click();
  await page.locator('body').click({ position: { x: 2, y: 2 } });
  await page.keyboard.press('Space');
  await expect.poll(() => loops(page), { timeout: 60_000 }).toBe(true);
  await page.keyboard.press('Space');
  await expect.poll(() => loops(page)).toBe(false);
  await page.locator('#tb-song').click();
  await page.locator('body').click({ position: { x: 2, y: 2 } });
  await page.keyboard.press('Space');
  await expect.poll(() => songPlays(page), { timeout: 60_000 }).toBe(true);
  await page.keyboard.press('Space');
  await expect.poll(() => songPlays(page)).toBe(false);
});

test('Play starts with: the choice stands in the settings and in the menu of the bar, and holds after a reload', async ({ page }) => {
  await as(page, 'ample');
  await openApp(page, { reset: false });
  const way = () => page.evaluate(() => import('/app/play-way.js' as string).then((m) => m.wayToPlay() as string));
  expect(await way()).toBe('exact');   // as it always was
  await page.locator('#tb-more').click();
  await page.locator('#menu').getByText('Live: plays without a build, as far as the browser can').click();
  expect(await way()).toBe('live');
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  expect(await way()).toBe('live');   // the way that was used last
  await page.evaluate(() => import('/app/workflow.js' as string).then((m) => m.setBehaviour('transport.start', 'build')));
  expect(await way()).toBe('exact');
  await page.evaluate(() => import('/app/workflow-settings.js' as string).then((m) => m.openWorkflowSettings()));
  const choice = page.getByLabel('Play starts with');
  await expect(choice).toHaveValue('build');
  await expect(choice.locator('option')).toHaveCount(3);
  await page.evaluate(() => { localStorage.removeItem('ample.play.last'); return import('/app/workflow.js' as string).then((m) => m.setBehaviour('transport.start', null)); });
});

test('Nectar: while the preview of the browser plays the bar says so, and not when the build plays', async ({ page }) => {
  test.setTimeout(240_000);
  await as(page, 'nectar');
  await openApp(page, { reset: false });
  // another tempo: the song is out of date, so the live way has to make a preview
  await page.locator('#tb-tempo').dblclick();
  await page.keyboard.press('Control+A');
  await page.keyboard.type('111');
  await page.keyboard.press('Enter');
  await expect.poll(tempo).toBe(111);
  const play = page.locator('#btn-preview'), note = page.locator('#tb-preview');
  await expect(play).toHaveText('▶ Play preview');
  await expect(note).toBeHidden();
  await play.click();
  await expect.poll(() => songPlays(page), { timeout: 120_000 }).toBe(true);
  await expect(note).toHaveText('Preview');
  await expect(note).toHaveAttribute('title', /can sound different/);
  await expect(page.locator('#b-playing')).toHaveText('▶ preview of the song');
  await page.locator('#btn-stop').click();
  await expect(note).toBeHidden();
  await page.evaluate(() => import('/app/store.js' as string).then((m) => m.build()));
  await expect(page.locator('#btxt')).toHaveText('idle', { timeout: 120_000 });
  await play.click();
  await expect.poll(() => songPlays(page)).toBe(true);
  await expect(note).toBeHidden();
  await expect(page.locator('#b-playing')).toHaveText('▶ the song');
  await page.locator('#btn-stop').click();
});

test('the file of the song is the same with the metronome on and off', async ({ page }) => {
  test.setTimeout(180_000);
  await as(page, 'ample');
  await openApp(page, { reset: false });
  await built(page);
  // the audio as the download gives it, while the song plays
  const file = () => page.evaluate(async () => {
    const { getToken } = await import('/app/api.js' as string), { S, flat } = await import('/app/store.js' as string);
    const { masterTakeOf } = await import('/lib/transport-model.mjs' as string), nodes = flat().nodes as { id: string }[];
    const take = masterTakeOf(S.build.takes || {}, nodes.map((n) => n.id), nodes) as string;
    const answer = await fetch(`/api/takes/${encodeURIComponent(take)}/download?format=wav`, { headers: { 'X-Ample-Token': getToken() } });
    const hash = await crypto.subtle.digest('SHA-256', await answer.arrayBuffer());
    return `${answer.status} ${[...new Uint8Array(hash)].map((b) => b.toString(16).padStart(2, '0')).join('')}`;
  });
  const click = page.getByRole('button', { name: 'Metronome' });
  if ((await click.getAttribute('aria-pressed')) === 'true') await click.click();
  const off = await file();
  expect(off).toMatch(/^200 /);
  await click.click();
  await page.locator('#btn-preview').click();
  await expect.poll(() => songPlays(page)).toBe(true);
  await page.waitForTimeout(1500);
  expect(await file()).toBe(off);
  // and a build that is made again while it clicks: the same song gives the same sound
  await page.locator('#btn-stop').click();
  await page.evaluate(() => import('/app/store.js' as string).then((m) => m.build()));
  await expect(page.locator('#btxt')).toHaveText('idle', { timeout: 120_000 });
  expect(await file()).toBe(off);
  await click.click();
});

test.describe('a song without a pattern', () => {
  freshServer({ song: 'composition "still" { ample 4  tempo 100  master-seed 1 }\n\nmidi-clip c at 1 for 2 {\n  chords Am F\n}\n\n'
    + 'synth pad {\n  from c.notes -> notes\n}\n\nmaster out {\n  from pad.audio -> audio\n}\n' });
  test('Pattern says why it cannot be chosen, and Song stays chosen', async ({ page }) => {
    await as(page, 'nectar');
    await openApp(page, { reset: false });
    const pattern = page.locator('#tb-pattern');
    await expect(pattern).toHaveAttribute('aria-disabled', 'true');
    await expect(pattern).toHaveAttribute('title', /no pattern in this song/);
    await pattern.click({ force: true });
    await expect(pattern).toHaveAttribute('aria-pressed', 'false');
    await expect(page.locator('#tb-song')).toHaveAttribute('aria-pressed', 'true');
  });
});
