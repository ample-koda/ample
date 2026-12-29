import * as fs from 'node:fs';
import * as path from 'node:path';
import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp, ownServer, state } from '../../web/tests/support';

// Nectar issue 24: what is done in the sequencer is in the song a moment later, and a reload, however fast, loses nothing. With two windows nothing is written over unseen.
const SEQUENCE = ['# the band', 'sequencer 1', 'channel kick drum sample=samples/kick.wav', 'channel hat drum sample=samples/hat.wav', 'pattern verse bars=1',
  '  kick x...x...x...x...', '  hat ..x...x...x...x.', 'playlist', '  clip verse track=1 at=1 for=4'];
const song = ['composition "band" { ample 4  tempo 120  master-seed 3 }', 'sequencer sq at 1 for 4 {', '  sequence {', ...SEQUENCE.map((line) => `    ${line}`), '  }', '}', ''].join('\n');
const fileSong = 'composition "band" { ample 4  tempo 120  master-seed 3 }\nsequencer sq at 1 for 4 {\n  file sequences/a.seq\n}\n';
/** One second of silence: 44.1 kHz, 16 bit, mono. */
function wav() {
  const b = Buffer.alloc(44 + 88200);
  b.write('RIFF', 0); b.writeUInt32LE(36 + 88200, 4); b.write('WAVEfmt ', 8); b.writeUInt32LE(16, 16); b.writeUInt16LE(1, 20); b.writeUInt16LE(1, 22);
  b.writeUInt32LE(44100, 24); b.writeUInt32LE(88200, 28); b.writeUInt16LE(2, 32); b.writeUInt16LE(16, 34); b.write('data', 36); b.writeUInt32LE(88200, 40);
  return b;
}
freshServer({ song, files: { 'sequences/a.seq': `${SEQUENCE.join('\n')}\n` }, prepare: (_cli, folder) => {
  fs.mkdirSync(path.join(folder, 'samples'), { recursive: true });
  fs.writeFileSync(path.join(folder, 'samples', 'kick.wav'), wav());
} });

const put = async (text: string) => { const doc = await api('/api/doc?path=song.amplet'); await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text } }); };
const songText = async () => (await api('/api/doc?path=song.amplet')).text as string;
const cell = (page: Page, voice: string, step: number) => page.locator(`#sq-patterns .sqgridrow[data-voice="${voice}"] .seqc[data-bar="0"][data-step="${step}"]`);
const open = async (page: Page) => {
  await page.evaluate(async () => (await import('/app/sequencer.js')).openSequencer('sq'));
  await expect(page.locator('#sq-rack .sqchannel')).toHaveCount(2);
};

test.beforeEach(async ({ page }) => {
  await put(song);
  await api('/api/file', { method: 'PUT', body: { path: 'sequences/a.seq', text: `${SEQUENCE.join('\n')}\n` } });
  await openApp(page, { reset: false });
  await expect.poll(async () => (await state(page)).text).toBe(song);
});

test('a step is in the song a moment later, with the comments, and the sequencer opens again after a reload', async ({ page }) => {
  expect(ownServer()).not.toBeNull();
  await open(page);
  await expect(page.locator('#sq-saved')).toHaveAttribute('data-state', /saved|kept/);
  await cell(page, 'kick', 1).click();
  await expect.poll(songText).toContain('      kick xx..x...x...x...');
  expect(await songText()).toContain('    # the band');
  await page.reload();
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', 'x');
});

test('a reload right after five quick clicks keeps all five', async ({ page }) => {
  await open(page);
  // the answers are late, so the clicks are still on their way when the page goes
  await page.route('**/api/text/song-edits', async (route) => { await new Promise((done) => setTimeout(done, 400)); await route.continue().catch(() => {}); });
  for (const step of [1, 2, 3, 5, 6]) await cell(page, 'kick', step).click();
  await page.unroute('**/api/text/song-edits');
  await page.reload();
  for (const step of [1, 2, 3, 5, 6]) await expect(cell(page, 'kick', step)).toHaveAttribute('data-value', 'x');
  await expect.poll(songText).toContain('kick xxxxxxx.x...x...');
});

test('ten quick clicks are ten steps of Undo, the last one first', async ({ page }) => {
  await open(page);
  const steps = [1, 2, 3, 5, 6, 7, 9, 10, 11, 13], row = page.locator('#sq-patterns .sqgridrow[data-voice="kick"] .seqc');
  const on = async () => (await row.evaluateAll((cells) => cells.map((c) => ((c as HTMLElement).dataset.value === '.' ? '.' : 'x')).join(''))).slice(0, 16);
  for (const step of steps) await cell(page, 'kick', step).click();
  await expect.poll(on).toBe('xxxxxxxxxxxxxx..');
  await page.locator('#sq-undo').click();
  await expect.poll(on).toBe('xxxxxxxxxxxxx...');
  for (let i = 1; i < steps.length; i++) await page.locator('#sq-undo').click();
  await expect.poll(on).toBe('x...x...x...x...');
});

test('the draft of a sequence file comes back, and the file is written on the way out', async ({ page }) => {
  await put(fileSong);
  await expect.poll(async () => (await state(page)).text).toBe(fileSong);
  await open(page);
  await cell(page, 'hat', 0).click();
  await expect(cell(page, 'hat', 0)).toHaveAttribute('data-value', 'x');
  await expect(page.locator('#sq-saved')).toHaveAttribute('data-state', 'draft');
  await expect(page.locator('#sq-saved')).toBeVisible();
  await expect(page.locator('#sq-saved')).toContainText('Not in the file yet: Save writes it.');
  expect((await api('/api/file?path=sequences/a.seq')).text).toContain('  hat ..x...x...x...x.');   // true: the file has the old steps
  await page.reload();
  await expect(page.locator('#sq-saved')).toContainText('Not in the file yet');
  await expect(cell(page, 'hat', 0)).toHaveAttribute('data-value', 'x');
  await page.locator('#sq-apply').click();
  await expect(page.locator('#sq')).toBeHidden();
  const text = (await api('/api/file?path=sequences/a.seq')).text;
  expect(text).toContain('  hat x.x...x...x...x.');
  expect(text).toContain('# the band');
});

test('two windows: the change of the other one is never written over without a question', async ({ page, context }) => {
  await open(page);
  // the first window cannot reach the song for a while
  await page.route('**/api/doc/song-edits', (route) => route.abort());
  await cell(page, 'kick', 1).click();
  await expect(page.locator('#sq-saved')).toHaveAttribute('data-state', /error|writing/);
  const other = await context.newPage();
  await openApp(other, { reset: false });
  // the draft of the first window is offered here, and opening waits for the answer
  const opened = open(other);
  await other.locator('#dlg-btns button', { hasText: 'Decide later' }).click();
  await opened;
  await cell(other, 'hat', 0).click();
  await expect.poll(songText).toContain('hat x.x...x...x...x.');
  await page.unroute('**/api/doc/song-edits');
  await expect(page.locator('#sq-saved')).toHaveAttribute('data-state', 'conflict');
  expect(await songText()).toContain('hat x.x...x...x...x.');
  await page.locator('#sq-conflict-theirs').click();
  await expect(cell(page, 'hat', 0)).toHaveAttribute('data-value', 'x');
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', '.');
  await page.locator('#sq-undo').click();   // what was given up is one step back
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', 'x');
});

test('a proposal of the assistant that is open when the page is read again is not in the song, and the own steps are', async ({ page }) => {
  await open(page);
  await cell(page, 'kick', 1).click();
  await expect.poll(songText).toContain('kick xx..x...x...x...');
  const mine = await songText();
  const proposed = `${SEQUENCE.join('\n').replace('hat ..x...x...x...x.', 'hat xxxxxxxxxxxxxxxx')}\n`;
  await page.evaluate(async (text) => { await (await import('/app/sequencer.js')).stageSequence(text, true); }, proposed);
  await expect(page.locator('#sq-saved')).toHaveAttribute('data-state', 'proposal');
  await expect(cell(page, 'hat', 1)).toHaveAttribute('data-value', 'x');
  await page.waitForTimeout(600);   // longer than a write takes to begin
  expect(await songText()).toBe(mine);
  await page.reload();
  await expect(cell(page, 'kick', 1)).toHaveAttribute('data-value', 'x');
  expect(await songText()).toBe(mine);   // only the person decides about a proposal
});

test('a clip goes to another track with the mouse, one edit and one step of Undo', async ({ page }) => {
  await open(page);
  const clip = page.locator('#sq-playlist .sqclip').first(), track = page.locator('#sq-playlist .sqtrack[data-track="3"]');
  const from = await clip.boundingBox(), to = await track.boundingBox();
  await page.mouse.move(from!.x + 20, from!.y + from!.height / 2);
  await page.mouse.down();
  await page.mouse.move(from!.x + 22, to!.y + to!.height / 2, { steps: 5 });
  await page.mouse.up();
  await expect.poll(songText).toContain('clip verse track=3 at=1 for=4');
  await page.locator('#sq-undo').click();
  await expect.poll(songText).toContain('clip verse track=1 at=1 for=4');
});

test('Escape in a drag of a clip writes nothing, and the arrow keys move the clip and keep it in focus', async ({ page }) => {
  await open(page);
  const clip = page.locator('#sq-playlist .sqclip').first(), track = page.locator('#sq-playlist .sqtrack[data-track="3"]');
  const from = await clip.boundingBox(), to = await track.boundingBox(), before = await songText();
  await page.mouse.move(from!.x + 20, from!.y + from!.height / 2);
  await page.mouse.down();
  await page.mouse.move(from!.x + 80, to!.y + to!.height / 2, { steps: 5 });
  await page.keyboard.press('Escape');
  await page.mouse.up();
  await page.waitForTimeout(600);   // longer than a write takes to begin
  expect(await songText()).toBe(before);
  await clip.focus();
  await page.keyboard.press('ArrowRight');
  await expect.poll(songText).toContain('clip verse track=1 at=2 for=4');
  await expect(page.locator('#sq-playlist .sqclip').first()).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect.poll(songText).toContain('clip verse track=2 at=2 for=4');
});

test('the menu of a channel fills, duplicates and deletes; a fill is one request', async ({ page }) => {
  await page.evaluate(async () => (await import('/app/workflow.js')).chooseWorkflow('nectar'));
  await open(page);
  const writes: string[] = [];
  page.on('request', (r) => { if (r.url().includes('/api/text/song-edits')) writes.push(r.url()); });
  const name = page.locator('#sq-rack .sqchannel[data-channel="hat"] .sqname');
  await name.click({ button: 'right' });
  await page.locator('#menu').getByRole('menuitem', { name: 'Every 4 steps' }).click();   // a button of the row Fill steps
  await expect.poll(songText).toContain('      hat x...x...x...x...');
  expect(writes).toHaveLength(1);
  await name.click({ button: 'right' });
  await page.locator('#menu').getByText('Duplicate').click();
  await expect(page.locator('#sq-rack .sqchannel')).toHaveCount(3);
  await page.locator('#sq-rack .sqchannel').nth(2).locator('.sqname').click({ button: 'right' });
  await page.locator('#menu').getByText('Delete').click();
  await expect(page.locator('#sq-rack .sqchannel')).toHaveCount(2);
});

test('a sound goes on track 3 at bar 5, and a text file changes nothing', async ({ page }) => {
  await open(page);
  const drop = (sound: string) => page.evaluate(async (file) => {
    const { beginFileDrag } = await import('/app/dragfile.js'), lane = document.querySelector('#sq-playlist .sqtrack[data-track="3"]') as HTMLElement;
    const data = new DataTransfer(), at = lane.getBoundingClientRect(), bar = parseFloat(getComputedStyle(lane).getPropertyValue('--bar'));
    const event = (type: string) => new DragEvent(type, { bubbles: true, cancelable: true, dataTransfer: data, clientX: at.left + 4.5 * bar, clientY: at.top + 4 });
    beginFileDrag(event('dragstart') as DragEvent & { currentTarget: HTMLElement }, { path: file, name: file, isDir: false });
    lane.dispatchEvent(event('dragover')); lane.dispatchEvent(event('drop'));
  }, sound);
  const before = await songText();
  await drop('notes.txt');
  await expect(page.locator('#toast')).toContainText('notes.txt is no sound that a channel can play');
  await page.waitForTimeout(600);
  expect(await songText()).toBe(before);
  await drop('samples/kick.wav');
  await expect.poll(songText).toMatch(/clip \S+ track=3 at=5 for=\d+/);
});

test('a WAV of the computer that is dropped on track 2 comes into the project and is a clip at bar 3; a text file of the computer is refused', async ({ page }) => {
  await open(page);
  const drop = (name: string) => page.evaluate(async (file) => {
    const lane = document.querySelector('#sq-playlist .sqtrack[data-track="2"]') as HTMLElement, data = new DataTransfer(), bytes = new Uint8Array(44 + 88200), view = new DataView(bytes.buffer);
    const word = (at: number, text: string) => [...text].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
    // one second of silence: 44.1 kHz, 16 bit, mono
    word(0, 'RIFF'); view.setUint32(4, 36 + 88200, true); word(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
    view.setUint32(24, 44100, true); view.setUint32(28, 88200, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); word(36, 'data'); view.setUint32(40, 88200, true);
    data.items.add(new File([file.endsWith('.wav') ? bytes : 'hello'], file, { type: file.endsWith('.wav') ? 'audio/wav' : 'text/plain' }));
    const at = lane.getBoundingClientRect(), bar = parseFloat(getComputedStyle(lane).getPropertyValue('--bar'));
    const event = (type: string) => new DragEvent(type, { bubbles: true, cancelable: true, dataTransfer: data, clientX: at.left + 2.5 * bar, clientY: at.top + 4 });
    lane.dispatchEvent(event('dragover')); lane.dispatchEvent(event('drop'));
  }, name);
  const before = await songText();
  await drop('words.txt');
  await page.waitForTimeout(1000);
  expect(await songText()).toBe(before);
  await drop('outside.wav');
  await expect.poll(songText).toMatch(/channel \S+ .*=samples\/outside\.wav/);
  await expect.poll(songText).toMatch(/clip \S+ track=2 at=3 for=1/);
  await page.locator('#sq-undo').click();   // the channel, the pattern and the clip are one step
  await expect.poll(songText).toBe(before);
});

test('F7 opens AMPLE Jam on the chosen channel, a note that is moved is in the row of that channel, and F7 closes it (issue 58)', async ({ page }) => {
  const rolls = song.replace('channel hat drum sample=samples/hat.wav', 'channel lead notes wave=square').replace('hat ..x...x...x...x.', 'lead 1:0:1:60:96');
  await put(rolls);
  await expect.poll(async () => (await state(page)).text).toBe(rolls);
  await open(page);
  const panel = page.locator('dialog.mls-panel');
  await page.locator('#sq-rack .sqchannel[data-channel="lead"]').locator('.sqname').focus();   // the channel that has the focus is the chosen one
  await page.keyboard.press('F7');
  await expect(panel).toHaveAttribute('aria-label', 'AMPLE Jam of lead · verse');
  await expect.poll(() => panel.evaluate((d: any) => d.mlsDebug.rows().length)).toBe(1);
  await panel.locator('canvas.mls-grid').focus();
  await page.keyboard.press('Control+a');
  await page.keyboard.press('Control+ArrowUp');   // an octave up
  await expect.poll(songText).toContain('      lead 1:0:1:72:96');
  await page.keyboard.press('F7');
  await expect(panel).toHaveCount(0);
  // a channel with steps has no roll, and it says so
  await page.locator('#sq-rack .sqchannel[data-channel="kick"]').locator('.sqname').focus();
  await page.keyboard.press('F7');
  await expect(page.locator('#toast')).toContainText('kick plays steps, not notes');
  await expect(panel).toHaveCount(0);
});

test('a sweep of the right button in the playlist of the sequencer takes its clips in one step, and Escape takes none', async ({ page }) => {
  const many = song.replace('clip verse track=1 at=1 for=4', 'clip verse track=1 at=1 for=1\n      clip verse track=1 at=3 for=1\n      clip verse track=1 at=5 for=1');
  await put(many);
  await expect.poll(async () => (await state(page)).text).toBe(many);
  await page.evaluate(async () => (await import('/app/workflow.js')).chooseWorkflow('nectar'));
  await open(page);
  const clips = page.locator('#sq-playlist .sqclip');
  await expect(clips).toHaveCount(3);
  const sweep = async (escape: boolean) => {
    const [a, b] = [await clips.nth(1).boundingBox(), await clips.nth(2).boundingBox()];
    await page.mouse.move(a!.x - 4, a!.y + a!.height / 2);   // it begins on the empty track, beside the clip
    await page.mouse.down({ button: 'right' });
    await page.mouse.move(b!.x + b!.width / 2, b!.y + b!.height / 2, { steps: 3 });
    if (escape) await page.keyboard.press('Escape');
    await page.mouse.up({ button: 'right' });
  };
  await sweep(true);
  await page.waitForTimeout(600);
  expect(await songText()).toBe(many);
  await sweep(false);
  await expect(clips).toHaveCount(1);
  await page.locator('#sq-undo').click();
  await expect(clips).toHaveCount(3);
});

test('a click on a channel shows its sound in Nectar and asks for a name without a choice; F2 renames on the button', async ({ page }) => {
  await open(page);
  const name = page.locator('#sq-rack .sqchannel[data-channel="kick"] .sqname');
  await name.click();
  await expect(page.locator('#dlg')).toHaveJSProperty('open', true);   // AMPLE as it was
  await page.locator('#dlg-btns button', { hasText: 'Cancel' }).click();
  await page.evaluate(async () => { await (await import('/app/workflow.js')).setBehaviour('mouse.scheme', 'nectar'); });
  await page.evaluate(async () => (await import('/app/sequencer.js')).openSequencer('sq'));
  await name.click();
  await expect(page.locator('.sqsound')).toContainText('kick');
  await expect(page.locator('#dlg')).toHaveJSProperty('open', false);
  await page.keyboard.press('Escape');
  await name.focus();
  await page.keyboard.press('F2');
  await page.keyboard.type('boom');
  await page.keyboard.press('Enter');
  await expect.poll(songText).toContain('channel boom drum');
  expect(await songText()).toContain('      boom x...x...x...x...');
});

test('painting: in the Nectar scheme a drag sets steps and the right button clears them, one edit each; without a choice a drag does nothing', async ({ page }) => {
  await open(page);
  const sent: string[] = [];
  page.on('request', (request) => { if (request.url().endsWith('/api/text/song-edits')) sent.push(...JSON.parse(request.postData() ?? '{}').ops.map((op: { type: string }) => op.type)); });
  const drag = async (from: number, to: number, button: 'left' | 'right') => {
    const [a, b] = [await cell(page, 'hat', from).boundingBox(), await cell(page, 'hat', to).boundingBox()];
    await page.mouse.move(a!.x + a!.width / 2, a!.y + a!.height / 2);
    await page.mouse.down({ button });
    await page.mouse.move(b!.x + b!.width / 2, b!.y + b!.height / 2, { steps: 4 });
    await page.mouse.up({ button });
  };
  await drag(8, 12, 'left');
  expect(sent).toEqual([]);   // nobody chose: AMPLE as it was
  await page.evaluate(async () => (await import('/app/workflow.js')).setBehaviour('mouse.scheme', 'nectar'));
  await drag(0, 5, 'left');
  for (const step of [0, 1, 2, 3, 4, 5]) await expect(cell(page, 'hat', step)).toHaveAttribute('data-value', 'x');
  await drag(0, 3, 'right');
  for (const step of [0, 1, 2, 3]) await expect(cell(page, 'hat', step)).toHaveAttribute('data-value', '.');
  expect(sent).toEqual(['seq.row-paint', 'seq.row-paint']);
  await page.locator('#sq-undo').click();
  await expect(cell(page, 'hat', 0)).toHaveAttribute('data-value', 'x');
  // Escape writes nothing
  const box = await cell(page, 'hat', 0).boundingBox();
  await page.mouse.move(box!.x + 4, box!.y + 4);
  await page.mouse.down({ button: 'right' });
  await page.mouse.move(box!.x + 90, box!.y + 4, { steps: 3 });
  await page.keyboard.press('Escape');
  await page.mouse.up({ button: 'right' });
  await expect(cell(page, 'hat', 0)).toHaveAttribute('data-value', 'x');
});
