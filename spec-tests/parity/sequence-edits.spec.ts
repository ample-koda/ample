import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, node, openApp, state } from '../../web/tests/support';

// Every change in the sequencer is an edit that the server makes of the text of the sequence (docs/song-edits.md). The page waits for the answer, so what a person does in the meantime must
// not be lost: each test here holds the answers back, as a slow line would.
const SEQUENCE = [
  'sequencer 1',
  'channel kick drum sample=samples/kick.wav vol=-3',
  'channel hat drum sample=samples/hat.wav',
  'pattern verse bars=1',
  '  kick x...x...x...x...',
  '  hat ..x...x...x...x.',
  'pattern fill bars=1',
  '  kick xxxx............',
  'playlist',
  '  clip verse track=1 at=1 for=4',
].join('\n');
const song = [
  'composition "band" { ample 3  tempo 120  master-seed 3 }',
  'sequencer sq at 1 for 4 {',
  '  lanes lane1=kick lane2=hat+kick',
  '  sequence {',
  ...SEQUENCE.split('\n').map((line) => `    ${line}`),
  '  }',
  '}',
  '',
].join('\n');
freshServer({ song });

test.beforeEach(async ({ page }) => {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song } });
  await openApp(page, { reset: false });
  await expect.poll(async () => (await state(page)).text).toBe(song);
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await node(page, 'sq').click({ position: { x: 20, y: 36 } });
  await page.locator('#open-sequencer').click();
  await expect(page.locator('#sq-rack .sqchannel')).toHaveCount(2);
});

/** Holds the answers of the edits back until `letGo`; the server has made the edit by then. */
async function hold(page: Page) {
  let letGo: () => void = () => {};
  const held = new Promise<void>((done) => { letGo = done; });
  let asked = 0;
  await page.route('**/api/text/song-edits', async (route) => { asked++; const response = await route.fetch(); await held; await route.fulfill({ response }); });
  return { letGo, asked: () => asked };
}
/** Lets the answers go and waits until the page has seen them. */
async function land(page: Page, answers: { letGo: () => void }) {
  const back = page.waitForResponse('**/api/text/song-edits');
  answers.letGo();
  await back;
  await page.evaluate(() => new Promise((done) => { requestAnimationFrame(() => requestAnimationFrame(done)); }));
}
const cell = (page: Page, voice: string, step: number) => page.locator(`#sq-patterns .sqgridrow[data-voice="${voice}"] .seqc[data-bar="0"][data-step="${step}"]`);
const lanes = async (page: Page) => (await state(page)).text.match(/^ {2}lanes (.*)$/m)?.[1];
const undo = (page: Page) => page.locator('#sq-undo').click();

test('clicks that come faster than the answers are all made, in their order, and each is one step of Undo', async ({ page }) => {
  const answers = await hold(page);
  await cell(page, 'kick', 1).click();
  await cell(page, 'kick', 2).click();
  await cell(page, 'kick', 2).click();   // counts on from the click before it: a hit, then an accent
  await expect.poll(answers.asked).toBe(1);
  answers.letGo();
  await expect(cell(page, 'kick', 2)).toHaveAttribute('data-value', 'X');
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', 'x');
  await undo(page);
  await expect(cell(page, 'kick', 2)).toHaveAttribute('data-value', 'x');
  await undo(page);
  await expect(cell(page, 'kick', 2)).toHaveAttribute('data-value', '.');
  await undo(page);
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', '.');
  await expect(page.locator('#sq-undo')).toBeDisabled();
});

test('Undo that is pressed while an edit is on its way takes that edit back, not the one before it', async ({ page }) => {
  await cell(page, 'kick', 1).click();
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', 'x');
  const answers = await hold(page);
  await cell(page, 'hat', 0).click();
  await expect.poll(answers.asked).toBe(1);
  await page.keyboard.press('Control+z');
  await land(page, answers);
  await expect(page.locator('#sq-redo')).toBeEnabled();
  await expect(cell(page, 'hat', 0)).toHaveAttribute('data-value', '.');
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', 'x');
});

test('what is typed in a field while an edit comes back stays in the field and is kept', async ({ page }) => {
  const answers = await hold(page);
  await cell(page, 'kick', 1).click();
  await expect.poll(answers.asked).toBe(1);
  const volume = page.locator('#sq-rack .sqchannel[data-channel="kick"]').getByLabel('Level in dB of kick');
  await volume.click();
  await volume.press('Control+a');
  await volume.pressSequentially('-1');
  await land(page, answers);   // the page does not draw the field again under the typing
  await expect(volume).toHaveValue('-1');
  await expect(volume).toBeFocused();
  await volume.pressSequentially('2');
  await volume.press('Enter');
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', 'x');
  // the click and the level are the two steps of Undo; a number that is half typed is none
  await undo(page);
  await expect(volume).toHaveValue('-3');
  await undo(page);
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', '.');
  await expect(page.locator('#sq-undo')).toBeDisabled();
  await page.locator('#sq-redo').click();
  await page.locator('#sq-redo').click();
  await expect(volume).toHaveValue('-12');
  await page.locator('#sq-apply').click();
  await expect(page.locator('#sq')).toBeHidden();
  await expect.poll(async () => (await state(page)).text).toContain('channel kick drum sample=samples/kick.wav vol=-12');
  expect((await state(page)).text).toContain('  kick xx..x...x...x...');
});

test('a channel that is renamed takes its rows and its lanes along, and one Undo puts both back', async ({ page }) => {
  await page.locator('#sq-rack .sqchannel[data-channel="kick"]').locator('.sqname').click();
  await page.locator('dialog[open] input').first().fill('boom');
  await page.locator('dialog[open] button', { hasText: 'OK' }).click();
  await expect(page.locator('#sq-patterns .sqgridrow[data-voice="boom"]')).toHaveCount(1);
  await expect.poll(() => lanes(page)).toBe('lane1=boom lane2=hat+boom');
  await undo(page);
  await expect(page.locator('#sq-patterns .sqgridrow[data-voice="kick"]')).toHaveCount(1);
  await expect.poll(() => lanes(page)).toBe('lane1=kick lane2=hat+kick');
  await expect(page.locator('#sq-undo')).toBeDisabled();
});

test('a name that is in use is refused with the reason, and nothing changes', async ({ page }) => {
  await page.locator('#sq-rack .sqchannel[data-channel="kick"]').locator('.sqname').click();
  await page.locator('dialog[open] input').first().fill('hat');
  await page.locator('dialog[open] button', { hasText: 'OK' }).click();
  await expect(page.locator('#toast')).toContainText('hat');
  await expect(page.locator('#sq-rack .sqchannel[data-channel="kick"]')).toHaveCount(1);
  await expect(page.locator('#sq-undo')).toBeDisabled();
  expect((await state(page)).text).toBe(song);
});

test('Apply while an edit is on its way writes that edit too, and the song gets one step of Undo', async ({ page }) => {
  const steps = () => page.evaluate(async () => (await import('/app/store.js')).S.undo.length);
  const before = await steps();
  const answers = await hold(page);
  await cell(page, 'hat', 0).click();
  await expect.poll(answers.asked).toBe(1);
  await page.locator('#sq-apply').click();
  answers.letGo();
  await expect(page.locator('#sq')).toBeHidden();
  await expect.poll(async () => (await state(page)).text).toContain('      hat x.x...x...x...x.');
  expect(await steps()).toBe(before + 1);
  await page.evaluate(async () => (await import('/app/store.js')).undo());
  await expect.poll(async () => (await state(page)).text).toBe(song);
});

test('an edit that changes nothing is no step of Undo', async ({ page }) => {
  const level = page.locator('#sq-rack .sqchannel[data-channel="kick"]').getByLabel('Level in dB of kick');
  const sent: string[] = [];
  page.on('request', (request) => { if (request.url().endsWith('/api/text/song-edits')) sent.push(request.postData() ?? ''); });
  await level.fill('-3');   // the level it has: the page asks for no edit
  await level.dispatchEvent('change');
  await cell(page, 'hat', 0).click();
  await expect(cell(page, 'hat', 0)).toHaveAttribute('data-value', 'x');
  expect(sent.map((body) => JSON.parse(body).ops.map((op: { type: string }) => op.type))).toEqual([['seq.step']]);
  await undo(page);
  await expect(cell(page, 'hat', 0)).toHaveAttribute('data-value', '.');
  await expect(page.locator('#sq-undo')).toBeDisabled();
});

test('a sequence with a mistake is not written over when it is only looked at', async ({ page }) => {
  await page.locator('#sq-apply').click();   // nothing was changed, so nothing is written
  await expect(page.locator('#sq')).toBeHidden();
  const broken = song.replace('channel hat drum', 'channel hat wobble');
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: broken } });
  await expect.poll(async () => (await state(page)).text).toBe(broken);
  await page.evaluate(async () => (await import('/app/sequencer.js')).openSequencer('sq'));
  await expect(page.locator('#sq')).toContainText('line 3');
  expect(await page.evaluate(async () => (await import('/app/sequencer.js')).sequencerInfo()?.dirty)).toBe(false);
  await page.evaluate(async () => (await import('/app/store.js')).save());
  await page.locator('#sq-apply').click();
  await expect(page.locator('#sq')).toBeHidden();
  expect((await state(page)).text).toBe(broken);
});

test('a sequence that Koda proposes goes into the open editor as one step; what it would take away can be kept', async ({ page }) => {
  const proposed = song.replace('  kick x...x...x...x...', '  kick xxxxxxxxxxxxxxxx').replace(/\n.*channel hat.*/, '').replace(/\n.*hat \.\.x.*/, '');
  await page.evaluate(async (text) => {
    const { setBackend } = await import('/app/koda-backend.js');
    setBackend({
      explain: async () => ({ kind: 'answer', title: 'x', text: 'y' }),
      run: async () => ({ kind: 'draft', summary: [{ type: 'change', text: 'the kick' }], proposed: text, apply: async () => {}, discard: () => {} }),
    });
  }, proposed);
  await page.locator('#btn-koda').click();
  await expect(page.locator('#koda-layer .bub')).toBeVisible();
  await page.keyboard.press('Escape');
  await page.keyboard.press('Control+k');
  await page.locator('#koda-layer .bub.k-menu').getByRole('button', { name: 'Do this…' }).click();
  await page.locator('#koda-layer .bub.k-choice input').fill('more kick');
  await page.keyboard.press('Enter');
  await expect(page.locator('#koda-layer .bub')).toContainText('channels hat');
  await page.locator('#koda-layer .bub button').first().click();   // keep mine too
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', 'x');
  await expect(cell(page, 'hat', 2)).toHaveAttribute('data-value', 'x');
  await expect(page.locator('#sq-rack .sqchannel')).toHaveCount(2);
  expect((await state(page)).text).toBe(song);   // nothing is written before the person applies it
  await undo(page);
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', '.');
  await expect(page.locator('#sq-undo')).toBeDisabled();
});

test('a pattern on a deck of the Performance panel plays alone: only that pattern, for its own length', async ({ page }) => {
  await page.locator('#sq-apply').click();
  await expect(page.locator('#sq')).toBeHidden();
  const tones = ['sequencer 1', 'channel lead notes wave=square', 'pattern verse bars=1', '  lead 1:0:1:60:96', 'pattern fill bars=2', '  lead 2:0:1:67:96',
    'playlist', '  clip verse track=1 at=1 for=4'];   // no samples, so the server can build it
  const tune = ['composition "band" { ample 3  tempo 120  master-seed 3 }', 'sequencer sq at 1 for 4 {', '  sequence {', ...tones.map((line) => `    ${line}`),
    '  }', '}', ''].join('\n');
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: tune } });
  await expect.poll(async () => (await state(page)).text).toBe(tune);
  const built = page.waitForRequest((request) => request.url().endsWith('/api/build') && request.postDataJSON()?.override?.name === 'sequence');
  await page.evaluate(async () => (await import('/app/performance-view.js')).setPerformanceOn(true));
  await page.locator('[data-t="performance"]').click();
  await page.locator('.perf-decks > summary').click();
  // the panel is drawn again after the build, so the status line of this deck is kept by its element
  const said = (await page.locator('.perf-deck [role="status"]').first().elementHandle())!;
  await page.getByLabel('Deck A: block').selectOption('pattern:sq:fill');
  const sent = (await built).postDataJSON().override.value as string;
  expect(sent.match(/^ {2}clip .*$/gm)).toEqual(['  clip fill track=1 at=1 for=2']);
  await expect.poll(() => said.evaluate((line) => line.textContent)).toBe('Loaded: 8 beats at 120 BPM.');
  expect((await state(page)).text).toBe(tune);   // the song stays as it is
});

/** The toast says why, and the sequence is as it was. */
async function refused(page: Page, why: string) {
  await expect(page.locator('#toast')).toContainText(why);
  await expect(page.locator('#sq-undo')).toBeDisabled();
}

test('a typed number out of range is refused with the reason and the field shows the old one; a decimal level stays as typed', async ({ page }) => {
  const kick = page.locator('#sq-rack .sqchannel[data-channel="kick"]'), level = kick.getByLabel('Level in dB of kick'), pan = kick.getByLabel('Pan of kick');
  await level.fill('20');
  await level.press('Enter');
  await refused(page, 'vol takes a number from -60 to 12, not "20".');
  await expect(level).toHaveValue('-3');
  await pan.fill('-33');
  await pan.press('Enter');
  await refused(page, 'pan takes a number from -32 to 32');
  await expect(pan).toHaveValue('0');
  const bars = page.locator('#sq-pattern-bars');
  await bars.fill('1000');
  await bars.press('Enter');
  await refused(page, 'A pattern has 1 to 999 bars.');
  await expect(bars).toHaveValue('1');
  await bars.fill('1.5');
  await bars.press('Enter');
  await refused(page, 'Bars of the pattern takes a whole number.');
  await expect(bars).toHaveValue('1');
  await level.fill('-3.5');
  await level.press('Enter');
  await expect(page.locator('#sq-undo')).toBeEnabled();
  await expect(level).toHaveValue('-3.5');
});

test('a section, a marker and a loop with a bar that cannot be are refused with the reason, never moved', async ({ page }) => {
  const fill = async (button: string, values: Record<string, string>) => {
    await page.locator(button).click();
    for (const [label, value] of Object.entries(values)) await page.locator('dialog[open]').getByLabel(label, { exact: true }).fill(value);
    await page.locator('dialog[open] button', { hasText: 'OK' }).click();
  };
  await fill('#sq-add-section', { 'First bar': '0' });
  await refused(page, 'The first bar is 1 to 99999.');
  await fill('#sq-add-section', { Bars: '2.5' });
  await refused(page, 'Bars takes a whole number.');
  await fill('#sq-add-marker', { Bar: '' });
  await refused(page, 'Bar takes a whole number.');
  await fill('#sq-loop', { 'First bar of the loop': '100000' });
  await refused(page, 'The first bar is 1 to 99999.');
  await fill('#sq-loop', { 'Bars of the loop': '0' });
  await refused(page, 'The length is 1 to 99999 bars.');
  await expect(page.locator('#sq-playlist .sqsection, #sq-playlist .sqmarker, #sq-playlist .sqloop')).toHaveCount(0);
});

test('a drag or a key past the first bar stops at bar 1', async ({ page }) => {
  const clip = page.locator('#sq-playlist .sqclip').first(), about = (at: number) => `Clip verse: bar ${at} for 4 bars`;
  await clip.focus();
  await page.keyboard.press('ArrowRight');
  await expect(clip).toHaveAttribute('aria-label', about(2));
  const box = (await clip.boundingBox())!;
  await page.mouse.move(box.x + 20, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x - 400, box.y + box.height / 2, { steps: 4 });
  await page.mouse.up();
  await expect(clip).toHaveAttribute('aria-label', about(1));
  await clip.focus();
  const answer = page.waitForResponse('**/api/text/song-edits');
  await page.keyboard.press('ArrowLeft');
  expect((await answer).status()).toBe(200);
  await expect(clip).toHaveAttribute('aria-label', about(1));
});

test('a long name stays whole up to 60 characters, and a longer one is refused', async ({ page }) => {
  const rename = async (from: string, to: string) => {
    await page.locator(`#sq-rack .sqchannel[data-channel="${from}"]`).locator('.sqname').click();
    await page.locator('dialog[open] input').first().fill(to);
    await page.locator('dialog[open] button', { hasText: 'OK' }).click();
  };
  const added = async (name: string) => {
    await page.locator('#sq-pattern-new').click();
    await page.locator('dialog[open] input').first().fill(name);
    await page.locator('dialog[open] button', { hasText: 'OK' }).click();
  };
  await rename('kick', 'k'.repeat(61));
  await refused(page, 'a name has 1 to 60 letters');
  await added('p'.repeat(61));
  await refused(page, 'A name has at most 60 characters.');
  await rename('kick', 'k'.repeat(60));
  await expect(page.locator(`#sq-rack .sqchannel[data-channel="${'k'.repeat(60)}"]`)).toHaveCount(1);
});

test('a sound that is dropped on the rack gives a channel with the name of its file, cut to 60 characters', async ({ page }) => {
  await page.evaluate(async (path) => {
    const { beginFileDrag } = await import('/app/dragfile.js');
    beginFileDrag({ dataTransfer: new DataTransfer() }, { path, isDir: false });
    document.querySelector('#sq-rack')!.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: new DataTransfer() }));
  }, `samples/${'s'.repeat(70)}.wav`);
  await expect(page.locator(`#sq-rack .sqchannel[data-channel="${'s'.repeat(60)}"]`)).toHaveCount(1);
});
