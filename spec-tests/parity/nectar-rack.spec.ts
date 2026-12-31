import { test, expect, type Locator, type Page } from '@playwright/test';
import { api, freshServer, openApp, openTab, state } from '../../web/tests/support';

// Nectar issues 5, 6, 9, 23, 35 and 56: the channel rack of the whole song, new sounds that are connected in one step, and clips that sound when they are drawn again. With a real mouse and
// keyboard, for somebody who chose Nectar and for somebody who never chose.
const song = `composition "band" { ample 4  tempo 120  master-seed 3 }

midi-clip riff at 1 for 4 {
  notes 1:0:1:45:96 2:0:1:41:96 3:0:1:48:96 4:0:1:43:96
}

synth bass at 1 for 4 {
  from riff.notes -> notes
}

drums beat at 1 for 4 {
  pattern kick:x...x...x...x... snare:....x.......x...
}

mixer console {
  inputs 4
  from bass.audio -> audio1
  from beat.audio -> audio2
}

master out {
  from console.audio -> audio
}
`;
const SEQ = '# the band\nsequencer 1\nchannel lead notes wave=square\nchannel clap drum sample=samples/clap.wav\n'
  + 'pattern a bars=1\n  lead 1:0:1:60:96\n  clap ....x.......x...\nplaylist\n  clip a track=1 at=1 for=4\n';
freshServer({ song, files: { 'sequences/a.ampleseq': SEQ } });

const songText = async () => (await api('/api/doc?path=song.amplet')).text as string;
const choose = (page: Page) => page.evaluate(async () => (await import('/app/workflow.js')).chooseWorkflow('nectar'));
const undo = (page: Page) => page.evaluate(async () => (await import('/app/store.js')).undo());

/** Where something is on the screen, once it is there: a rack and a Playlist are drawn again after an edit, and between two drawings there is nothing to measure. */
async function boxOf(what: Locator) {
  let box: Awaited<ReturnType<Locator['boundingBox']>> = null, last = '';
  await expect.poll(async () => {
    box = await what.boundingBox();
    const now = JSON.stringify(box), still = box !== null && now === last;   // and it does not move any more
    last = now;
    return still;
  }).toBe(true);
  return box!;
}

test.beforeEach(async ({ page }) => {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song } });
  await openApp(page, { reset: false });
  await expect.poll(async () => (await state(page)).text).toBe(song);
});

/** What of a row lies under something else, or out of its line: nothing should. */
const covered = (page: Page, row: string) => page.locator(row).evaluate((node) => [...node.querySelectorAll('button, svg[role="slider"], select, input')].filter((x) => {
  const box = x.getBoundingClientRect(), at = document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2);
  return box.width > 0 && at !== null && box.left + box.width / 2 < node.parentElement!.parentElement!.getBoundingClientRect().right && !x.contains(at) && !at.contains(x);
}).map((x) => x.className || x.getAttribute('aria-label')));

async function rack(page: Page) {
  await page.evaluate(async () => {
    const { mountRack } = await import('/app/rack.js');
    const host = document.createElement('div');
    host.id = 'test-rack';
    host.style.cssText = 'position:fixed;inset:60px 40px auto 40px;height:320px;z-index:900;display:flex;background:#222';
    document.body.append(host);
    mountRack(host);
  });
  return page.locator('#test-rack');
}

test('the rack shows every instrument; a step, a strip and a level are written in the song', async ({ page }) => {
  await choose(page);
  const box = await rack(page);
  await expect(box.locator('.rack-row')).toHaveCount(4);   // bass, the head of beat, kick and snare
  for (const row of ['bass/bass', 'beat/beat', 'beat/kick', 'beat/snare']) expect(await covered(page, `#test-rack [data-row="${row}"]`), row).toEqual([]);
  await box.locator('.rack-row[data-row="beat/kick"] .seqc[data-step="2"]').click();
  await expect.poll(songText).toContain('kick:x.x.x...x...x...');
  await undo(page);
  await expect.poll(songText).toBe(song);
  // the strip: a drag up is one edit, and what stood there changes places
  const mix = await boxOf(box.locator('.rack-row[data-row="bass/bass"] .rack-mix'));
  await page.mouse.move(mix!.x + 6, mix!.y + 6);
  await page.mouse.down();
  await page.mouse.move(mix!.x + 6, mix!.y - 6, { steps: 3 });
  await page.mouse.up();
  await expect.poll(songText).toContain('from bass.audio -> audio2');
  expect(await songText()).toContain('from beat.audio -> audio1');
});

test('one sound on the mixer has its strip: the level is written in the song and nothing asks to connect it', async ({ page }) => {
  const one = song.replace(/drums beat[^}]*\}\n\n/, '').replace('  from beat.audio -> audio2\n', '');
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: one } });
  await expect.poll(async () => (await state(page)).text).toBe(one);
  await choose(page);
  const row = (await rack(page)).locator('.rack-row[data-row="bass/bass"]');
  await expect(row.locator('.rack-mix')).toHaveText('1');
  await expect(row.locator('.rack-connect')).toHaveCount(0);
  await row.getByRole('slider', { name: /level/i }).focus();
  await page.keyboard.press('ArrowDown');
  await expect.poll(songText).toMatch(/gains "?-/);
});

test('a sound that goes straight to the master is on no strip, and the tip of connect does not say that it is silent', async ({ page }) => {
  const straight = 'composition "one" { ample 3  tempo 120  master-seed 1 }\n\nsynth lead at 1 for 4 {\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n';
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: straight } });
  await expect.poll(async () => (await state(page)).text).toBe(straight);
  const connect = (await rack(page)).locator('.rack-row[data-row="lead/lead"] .rack-connect');
  await expect(connect).toHaveAttribute('title', 'This sound has no strip in the mixer. Click to connect it if nothing plays it yet.');
  await connect.click();
  await expect(page.locator('#toast')).toContainText('lead plays into out already.');
  expect(await songText()).toBe(straight);
});

test('a step in the file of a sequence and a step in the song are two steps of the same Undo', async ({ page }) => {
  await choose(page);
  const filed = song.replace('mixer console {', 'sequencer sq at 1 for 4 {\n  file sequences/a.ampleseq\n}\n\nmixer console {').replace('-> audio2\n', '-> audio2\n  from sq.audio -> audio3\n');
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: filed } });
  await expect.poll(async () => (await state(page)).text).toBe(filed);
  const fileText = async () => (await api('/api/file?path=sequences/a.ampleseq')).text as string;
  const box = await rack(page);
  await box.locator('.rack-row[data-row="beat/kick"] .seqc[data-step="2"]').click();
  await expect.poll(songText).toContain('kick:x.x.x...x...x...');
  await box.locator('.rack-row[data-row="sq/clap"] .seqc[data-step="0"]').click();
  await expect.poll(fileText).toContain('  clap x...x.......x...');
  expect(await fileText()).toContain('# the band');
  await undo(page);
  await expect.poll(fileText).toBe(SEQ);
  expect(await songText()).toContain('kick:x.x.x...x...x...');
  await undo(page);
  await expect.poll(songText).toBe(filed);
  await page.evaluate(async () => (await import('/app/store.js')).redo());
  await page.evaluate(async () => (await import('/app/store.js')).redo());
  await expect.poll(fileText).toContain('  clap x...x.......x...');
});

test('the rack works with the keys alone', async ({ page }) => {
  await choose(page);
  const box = await rack(page);
  await box.locator('.rack-row[data-row="beat/snare"] .rack-name').focus();
  await page.keyboard.press('ArrowUp');
  await expect(box.locator('.rack-row[data-row="beat/kick"] .rack-name')).toBeFocused();
  await box.locator('.rack-row[data-row="beat/kick"] .seqc[data-step="1"]').focus();
  await page.keyboard.press('Enter');
  await expect.poll(songText).toContain('kick:xx..x...x...x...');
});

test('a new instrument plays into the mixer in Nectar, stays loose with Alt, and stays loose for somebody who never chose', async ({ page }) => {
  const add = (alone: boolean) => page.evaluate(async (a) => (await import('/app/canvas.js')).addBlock('synth', 600, 40, undefined, { alone: a }), alone);
  await add(false);
  await expect.poll(songText).toMatch(/^synth (?!bass)/m);
  expect(await songText()).not.toMatch(/from synth\S*\.audio -> audio3/);
  await undo(page);
  await expect.poll(songText).toBe(song);
  await choose(page);
  await add(false);
  await expect.poll(songText).toMatch(/from synth\S*\.audio -> audio3/);
  await undo(page);   // the block and its cable are one step
  await expect.poll(songText).toBe(song);
  await add(true);
  await expect.poll(songText).toMatch(/^synth (?!bass)/m);
  expect(await songText()).not.toMatch(/from synth\S*\.audio -> audio3/);
});

test('a song with two mixers asks where a new sound plays', async ({ page }) => {
  await choose(page);
  const two = song.replace('mixer console {', 'mixer band {\n  inputs 2\n}\n\nmixer console {').replace('  from beat.audio -> audio2\n', '  from beat.audio -> audio2\n  from band.audio -> audio3\n');
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: two } });
  await expect.poll(async () => (await state(page)).text).toBe(two);
  const added = page.evaluate(async () => (await import('/app/new-sound.js')).addSound({ type: 'synth', name: 'lead' }));
  await expect(page.locator('#dlg')).toHaveJSProperty('open', true);
  expect(await songText()).toBe(two);   // nothing is chosen behind the back of the person
  await page.locator('#dlg-btns button', { hasText: 'band' }).click();
  await added;
  await expect.poll(songText).toMatch(/mixer band \{\n {2}inputs 2\n {2}from lead\.audio -> audio1/);
});

test('a clip that is drawn again has notes in Nectar; the other way of the text stays in the menu', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  const line = page.locator('#b-playlist .pl-line', { hasText: 'bass' }).locator('.pl-track');
  const at = await boxOf(line);
  await page.mouse.click(at!.x + 24 * 8 + 4, at!.y + 10);   // one click on bar 9
  await expect.poll(songText).toMatch(/synth bass at 1 for 4, 9 for 4/);
  expect(await songText()).toMatch(/midi-clip riff at 1 for 4, 9 for 4 \{\n  notes [^\n]+\n  placements restart\n/);   // the word, no copied notes
  expect((await api('/api/doc?path=song.amplet')).diagnostics.filter((d: { code: string }) => d.code === 'L015')).toEqual([]);
  await expect(page.locator('#b-playlist .pl-clip.silent')).toHaveCount(0);
  await undo(page);
  await expect.poll(songText).toBe(song);
});

test('a sound of the list that is dropped on the rack makes a channel, and on a drum voice it is what the voice plays', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/rack.js')).toggleRackWindow());
  const rack = page.locator('#rack-window .rack');
  const drop = (target: string, path: string) => page.evaluate(async ([where, file]) => {
    const { beginFileDrag } = await import('/app/dragfile.js'), data = new DataTransfer(), on = document.querySelector(where)!;
    const event = (type: string) => new DragEvent(type, { bubbles: true, cancelable: true, dataTransfer: data });
    beginFileDrag(event('dragstart') as DragEvent & { currentTarget: HTMLElement }, { path: file, name: file.split('/').pop(), isDir: false });
    on.dispatchEvent(event('dragover')); on.dispatchEvent(event('drop'));
  }, [target, path]);
  await drop('#rack-window [data-row="beat/kick"]', 'samples/clap.wav');
  await expect.poll(songText).toContain('map kick:samples/clap');
  await drop('#rack-window .rack-foot', 'samples/clap.wav');
  await expect.poll(songText).toMatch(/channel clap drum .*sample=samples\/clap\.wav/);
  expect((await songText()).match(/^sequencer /gm)).toHaveLength(1);
  await expect(rack.locator('.rack-row.channel')).toHaveCount(1);
  await drop('#rack-window .rack-foot', 'notes.txt');
  await expect(page.locator('#toast')).toContainText('no channel plays this kind of file');
});

test('the head of a drums block makes a new pattern, sets the swing and clears', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/rack.js')).toggleRackWindow());
  const head = page.locator('#rack-window [data-row="beat/beat"]');
  await head.getByRole('button', { name: 'New pattern of beat' }).click();
  await page.locator('#dlg').getByRole('textbox').fill('fill');
  await page.locator('#dlg-btns button', { hasText: 'Make it' }).click();
  await expect.poll(songText).toMatch(/patterns fill=kick:\.{16}/);
  await expect(head.locator('select').first()).toHaveValue('fill');
  await page.locator('#rack-window [data-row="beat/kick"] .seqc').nth(3).click();
  await expect.poll(songText).toMatch(/patterns fill=kick:\.\.\.x\.{12}/);
  expect(await songText()).toContain('pattern kick:');   // the main pattern is as it was
  await head.locator('.rack-swing').fill('30');
  await head.locator('.rack-swing').press('Enter');
  await expect.poll(songText).toContain('swing 30%');
  await head.getByRole('button', { name: 'Clear the pattern of beat' }).click();
  await expect.poll(songText).toMatch(/patterns fill=kick:\.{16}/);
});

test('the head says how many steps the pattern has, and another length is one step of Undo', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/rack.js')).toggleRackWindow());
  const length = page.locator('#rack-window [data-row="beat/beat"] .rack-length');
  await expect(length.locator('option:checked')).toHaveText('16 steps');
  await length.selectOption({ label: '32 steps' });
  await expect.poll(songText).toMatch(/pattern kick:x\.{3}x\.{3}x\.{3}x\.{19} /);
  await expect(length.locator('option:checked')).toHaveText('32 steps');
  await length.selectOption({ label: '16 steps' });
  await expect.poll(songText).toMatch(/pattern kick:x\.{3}x\.{3}x\.{3}x\.{3} /);
});

test('a voice has a swing of its own with the knob of its row, and that of the block again', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/rack.js')).toggleRackWindow());
  const knob = page.locator('#rack-window [data-row="beat/snare"] .rack-swing-knob').getByRole('slider');
  await knob.focus();
  await page.keyboard.press('ArrowUp');
  await expect.poll(songText).toMatch(/snare:[.x]{16}@s\d+/);
  await expect(page.locator('#rack-window [data-row="beat/snare"] .rack-swing-knob')).toHaveClass(/own/);
  await page.locator('#rack-window [data-row="beat/snare"] .rack-swing-knob').getByRole('slider').click({ modifiers: ['Alt'] });   // Alt+click: that of the block again
  await expect.poll(songText).not.toContain('@s');
});

test('a click on the name of a drum voice opens its sound beside it and the lanes stay in front; its settings are written in the row of the voice', async ({ page }) => {
  await choose(page);
  const mode = () => page.evaluate(async () => (await import('/app/views.js')).V.mode), rackPart = page.locator('#nectar-rack'), box = page.locator('.sqsound');
  await expect(page.locator('#nectar-work')).toBeVisible();
  await rackPart.locator('[data-row="beat/snare"] .rack-name').click();
  await expect(box).toHaveAttribute('aria-label', 'Sound of snare');
  expect(await mode()).toBe('nectar');
  // the block has no kit with files, so there is no place and no pitch to set, as in the step grid
  await expect(box.getByLabel('Pan of snare')).toBeDisabled();
  await box.getByLabel('Level in dB of snare').fill('-6');
  await box.getByLabel('Level in dB of snare').press('Enter');
  await expect.poll(songText).toContain('snare:....x.......x...@l-6');
  await box.getByLabel('Swing in percent of snare').fill('20');
  await box.getByLabel('Swing in percent of snare').press('Enter');
  await expect.poll(songText).toContain('snare:....x.......x...@l-6,s20');
  await box.getByLabel('Swing in percent of snare').fill('');
  await box.getByLabel('Swing in percent of snare').press('Enter');
  await expect.poll(songText).toMatch(/snare:\.{4}x\.{7}x\.{3}@l-6$/m);
  await page.keyboard.press('Escape');
  await expect(box).toHaveCount(0);
  await expect(page.locator('#nectar-work')).toBeVisible();
  await undo(page); await undo(page); await undo(page);   // one step for each setting
  await expect.poll(songText).toBe(song);
  // the view with all voices is one click further, and it goes back to the lanes
  await rackPart.locator('[data-row="beat/snare"] .rack-name').click();
  await box.getByRole('button', { name: 'Patterns view' }).click();
  await expect.poll(mode).toBe('pat');
  await page.locator('#pt-back').click();
  await expect.poll(mode).toBe('nectar');
});

test('for somebody who never chose a click on the name of a drum voice opens the patterns view, and back is the board', async ({ page }) => {
  const mode = () => page.evaluate(async () => (await import('/app/views.js')).V.mode);
  await page.evaluate(async () => (await import('/app/rack.js')).toggleRackWindow());
  await page.locator('#rack-window [data-row="beat/snare"] .rack-name').click();
  await expect.poll(mode).toBe('pat');
  await expect(page.locator('.sqsound')).toHaveCount(0);
  await expect(page.locator('#pt-back')).toHaveText('← Back to the blocks');
  await page.evaluate(() => document.querySelector<HTMLElement>('#pt-back')!.click());   // the window of the rack can lie over it
  await expect.poll(mode).toBe('blocks');
});

test('Shift and a drag gives two clips, Ctrl+B one more, and nothing is built', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  const built: string[] = [];
  page.on('request', (r) => { if (r.method() === 'POST' && /\/api\/build\b/.test(r.url())) built.push(r.url()); });
  const clips = page.locator('#b-playlist .pl-clip[data-key^="bass:"]'), box = await boxOf(clips.first());
  await page.keyboard.down('Shift');
  await page.mouse.move(box!.x + 20, box!.y + box!.height / 2);
  await page.mouse.down();
  await page.mouse.move(box!.x + 20 + box!.width, box!.y + box!.height / 2, { steps: 6 });
  await page.mouse.up();
  await page.keyboard.up('Shift');
  await expect(clips).toHaveCount(2);
  await expect.poll(songText).toContain('synth bass at 1 for 4, 5 for 4 {');
  await page.keyboard.press('Control+b');
  await expect(clips).toHaveCount(3);
  await expect.poll(songText).toContain('synth bass at 1 for 4, 5 for 4, 9 for 4 {');
  expect(built).toEqual([]);
});

test('Shift, Alt and a drag put a copy inside a bar, a drag with Alt back on the bar, and Escape leaves the clip where it is', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  const clips = page.locator('#b-playlist .pl-clip[data-key^="bass:"]'), box = await boxOf(clips.first()), y = box.y + box.height / 2;
  const bar = box.width / 4, before = await songText();
  const drag = async (keys: string[], by: number, escape = false) => {
    for (const key of keys) await page.keyboard.down(key);
    await page.mouse.move(box.x + 20, y);
    await page.mouse.down();
    await page.mouse.move(box.x + 20 + by, y, { steps: 6 });
    if (escape) await page.keyboard.press('Escape');
    await page.mouse.up();
    for (const key of [...keys].reverse()) await page.keyboard.up(key);
  };
  await drag(['Shift'], 5 * bar, true);
  await page.waitForTimeout(600);
  expect(await songText()).toBe(before);
  await expect(clips).toHaveCount(1);
  await drag(['Shift', 'Alt'], 4.5 * bar);   // two beats into bar 5
  await expect.poll(songText).toMatch(/shift\(4bars, of=clip\) \|> shift\(2beats, of=clip\)/);
  await expect(page.locator('#b-playlist .pl-line', { has: page.locator('.pl-name', { hasText: /^bass$/ }) }).locator('.pl-clip')).toHaveCount(2);
  await undo(page);   // the copy and what it needed in the notes are one step
  await expect.poll(songText).toBe(before);
});

test('a sound that is dropped under the lines gets a line of its own', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  await page.evaluate(async () => {
    const { beginFileDrag } = await import('/app/dragfile.js'), scroller = document.querySelector('#b-playlist .pl-scroll') as HTMLElement, data = new DataTransfer();
    const event = (type: string) => { const at = (scroller.querySelector('.pl-track.pl-empty') as HTMLElement).getBoundingClientRect();
      return new DragEvent(type, { bubbles: true, cancelable: true, dataTransfer: data, clientX: at.left + 2, clientY: at.bottom + 40 }); };
    beginFileDrag(event('dragstart') as DragEvent & { currentTarget: HTMLElement }, { path: 'samples/clap.wav', name: 'clap.wav', isDir: false });
    scroller.dispatchEvent(event('dragover')); scroller.dispatchEvent(event('drop'));
  });
  await expect.poll(songText).toMatch(/import-audio clap at 1 for 1 \{[^}]*\n {2}file samples\/clap\.wav/);
  expect(await songText()).toContain('from clap.audio -> audio3');
});

test('Properties has the mixer track of a sound: another one, the first free one, and none', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => { const { select, notify } = await import('/app/store.js'); select('beat'); notify(); });
  const panel = page.locator('#tg-right');
  if (await panel.getAttribute('aria-pressed') === 'false') await panel.click();   // the lanes begin without the properties
  await openTab(page, 'parameters');
  const track = page.locator('#props').getByLabel('Mixer track');
  await expect(track).toHaveValue('1');
  await track.selectOption('0');   // the bass changes places with it
  await expect.poll(songText).toContain('from beat.audio -> audio1');
  expect(await songText()).toContain('from bass.audio -> audio2');
  await track.selectOption('new');
  await expect.poll(songText).toContain('from beat.audio -> audio3');
  await expect(track.locator('option').first()).toHaveText('not connected');
  await track.selectOption('');
  await expect.poll(songText).not.toContain('from beat.audio');
  // a sound on the master itself is heard: it has a text of its own (issue 3228)
  const doc = await api('/api/doc?path=song.amplet');
  const direct = song.replace(/mixer console \{[^}]*\}\n\n/, '').replace('from console.audio -> audio', 'from beat.audio -> audio');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: direct } });
  await openApp(page, { reset: false });
  await expect.poll(async () => (await state(page)).text).toBe(direct);
  await page.evaluate(async () => { const { select, notify } = await import('/app/store.js'); select('beat'); notify(); });
  if (await panel.getAttribute('aria-pressed') === 'false') await panel.click();
  await openTab(page, 'parameters');
  await expect(track.locator('option').first()).toHaveText('straight to the master');
  await expect(track).toHaveValue('');
});

test('a clip goes to a place inside a bar with the grid on a beat, and back', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  await page.locator('#b-playlist select[aria-label="Snap to bars"]').selectOption('beat');
  const clip = page.locator('#b-playlist .pl-clip[data-key="bass:0"]');
  await clip.focus();
  await page.keyboard.press('ArrowRight');
  await expect.poll(songText).toContain('notes riff.notes |> bars(1..=4) |> shift(0bars, of=clip) |> shift(1beats, of=clip)');
  expect(await songText()).toContain('synth bass at 1 for 5 {');
  await expect(clip).toHaveAttribute('aria-label', /bar 1, beat 2, 4 bars long/);
  await clip.focus();
  await page.keyboard.press('ArrowLeft');
  await expect.poll(songText).not.toContain('riff-clips');
  expect(await songText()).toContain('synth bass at 1 for 4 {\n  from riff.notes -> notes');
});

test('a clip that is moved with the arrows keeps them: two presses are two beats, and a redraw takes the keyboard from nobody else', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  const snap = page.locator('#b-playlist select[aria-label="Snap to bars"]'), clip = page.locator('#b-playlist .pl-clip[data-key="bass:0"]');
  await snap.selectOption('beat');
  await clip.focus();
  await page.keyboard.press('ArrowRight');
  await expect.poll(songText).toContain('shift(1beats, of=clip)');
  await expect(clip).toHaveAttribute('aria-label', /bar 1, beat 2, 4 bars long/);   // drawn again
  await expect(clip).toBeFocused();
  await page.keyboard.press('ArrowRight');
  await expect.poll(songText).toContain('shift(2beats, of=clip)');
  await expect(clip).toHaveAttribute('aria-label', /bar 1, beat 3, 4 bars long/);
  await expect(clip).toBeFocused();
  const redraw = () => page.evaluate(async () => (await import('/app/playlist.js')).renderPlaylist());
  const elsewhere = page.locator('#rack-focus-test');
  await page.evaluate(() => { const b = document.createElement('button'); b.id = 'rack-focus-test'; b.textContent = 'x'; document.body.append(b); b.focus(); });
  await redraw();
  await expect(elsewhere).toBeFocused();
});

test('a clip that is clicked takes the arrows and leaves Space to the song', async ({ page }) => {
  await choose(page);
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  const clip = page.locator('#b-playlist .pl-clip[data-key="bass:0"]');
  await boxOf(clip);
  await clip.click();
  await expect(clip).toHaveClass(/picked/);
  await expect(clip).toBeFocused();
  expect(await page.evaluate(async () => (await import('/app/keep-focus.js')).leavesSpace(document.activeElement))).toBe(true);
  await page.keyboard.press('ArrowRight');
  await expect.poll(songText).toContain('synth bass at 2 for 4 {');
});

test('a sweep with the right button takes several clips away in one step, and Escape takes none', async ({ page }) => {
  await choose(page);
  const many = song.replace('drums beat at 1 for 4 {', 'drums beat at 1 for 2, 3 for 2, 5 for 2, 7 for 2 {');
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: many } });
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  const clips = page.locator('#b-playlist .pl-clip[data-key^="beat:"]');
  await expect(clips).toHaveCount(4);
  const sweep = async (escape: boolean) => {
    const [a, b] = [await boxOf(clips.nth(1)), await boxOf(clips.nth(3))];
    await page.mouse.move(a!.x + a!.width - 4, a!.y + a!.height / 2);
    await page.mouse.down({ button: 'right' });
    await page.mouse.move(b!.x + b!.width / 2, b!.y + b!.height / 2, { steps: 3 });
    if (escape) await page.keyboard.press('Escape');
    await page.mouse.up({ button: 'right' });
  };
  await sweep(true);
  expect(await songText()).toBe(many);
  await sweep(false);
  await expect.poll(songText).toContain('drums beat at 1 for 2 {');
  await undo(page);
  await expect.poll(songText).toBe(many);
});

test('a clip that is moved takes its notes along, and one that is made unique has notes of its own', async ({ page }) => {
  await choose(page);
  const again = song.replace('midi-clip riff at 1 for 4 {', 'midi-clip riff at 1 for 4, 9 for 4 {').replace('4:0:1:43:96\n',
    '4:0:1:43:96\n  placements restart\n').replace('synth bass at 1 for 4 {', 'synth bass at 1 for 4, 9 for 4 {');
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: again } });
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  const clip = page.locator('#b-playlist .pl-clip[data-key="bass:1"]');
  await clip.focus();
  await page.keyboard.press('ArrowRight');
  await expect.poll(songText).toContain('synth bass at 1 for 4, 10 for 4 {');
  expect(await songText()).toContain('midi-clip riff at 1 for 4, 10 for 4 {');
  await expect(page.locator('#b-playlist .pl-clip.silent')).toHaveCount(0);
  const box = await boxOf(clip);
  await page.mouse.click(box!.x + 6, box!.y + 6, { button: 'right' });   // on its name: the menu
  await page.locator('#menu').getByText('Make the notes unique').click();
  await expect.poll(songText).toContain('midi-clip riff-own at 10 for 4 {');
  expect(await songText()).toContain('synth bass-own at 10 for 4 {');
});

// the fault: with ONE clip the split wrote two plain parts, and with `placements restart` the second part played the notes of bars 1 and 2 again
test('a split of the only clip of notes that begin again goes on where the first part stops', async ({ page }) => {
  await choose(page);
  const again = song.replace('4:0:1:43:96\n', '4:0:1:43:96\n  placements restart\n');
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: again } });
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  await expect(page.locator('#b-playlist .pl-clip[data-key="bass:0"]')).toBeVisible();
  const done = await page.evaluate(async () => (await import('/app/playlist-actions.js')).splitClip({ block: 'bass', index: 0, at: 1, length: 4 }, 3, 4));
  expect(done).toBe(true);
  const text = await songText();
  expect(text).toContain('synth bass at 1 for 2, 3 for 2 {');
  // the second clip plays bars 3 and 4 of the notes, not bars 1 and 2 again: what is heard is what was heard before the split
  expect(text).toContain('riff.notes |> bars(1..=2) |> shift(0bars, of=clip) |> merge(riff.notes |> bars(3..=4) |> shift(2bars, of=clip))');
  expect(text).not.toContain('placements restart');
});

test('the curve of a block that begins at bar 9 is drawn from bar 9', async ({ page }) => {
  await choose(page);
  const curved = song.replace('drums beat at 1 for 4 {', 'volume swell {\n  gain auto(1:-24, 3:0)\n  from beat.audio -> audio\n}\n\ndrums beat at 9 for 4 {').replace('from beat.audio -> audio2',
    'from swell.audio -> audio2');
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: curved } });
  await page.evaluate(async () => (await import('/app/playlist.js')).openPlaylist());
  await page.locator('#b-playlist .pl-line', { hasText: 'beat' }).locator('.pl-fold').click();
  const path = await page.locator('#b-playlist .pl-auto[data-block="swell"] .pl-curve-line').getAttribute('d');
  const xs = [...path!.matchAll(/L([\d.]+),/g)].map((m) => Number(m[1]));
  const bar = await page.evaluate(() => document.querySelector('#b-playlist .pl-clip[data-key^="beat:"]')!.getBoundingClientRect().left
    - document.querySelector('#b-playlist .pl-line .pl-track')!.getBoundingClientRect().left);
  expect(Math.abs(xs[0] - bar)).toBeLessThan(4);
});

test('a second part that is written in the text keeps its meaning, and the clip says that it is silent', async ({ page }) => {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song.replace('synth bass at 1 for 4 {', 'synth bass at 1 for 4, 15 for 4 {') } });
  await page.evaluate(async () => { const m = await import('/app/playlist.js'); m.setPlaylistEnabled(true); await m.openPlaylist(); });
  const silent = page.locator('#b-playlist .pl-clip.silent');
  await expect(silent).toHaveCount(1);
  await silent.click({ button: 'right' });
  await page.locator('#menu').getByText('Repeat the notes here').click();
  await expect(silent).toHaveCount(0);
  expect(await songText()).toContain('synth bass at 1 for 4, 15 for 4 {');
  expect(await songText()).toContain('  placements restart\n');
});

test('somebody who never chose has the left column and the Playlist as they were', async ({ page }) => {
  await expect(page.locator('#ltabs [data-l="sounds"]')).toHaveCount(0);
  await expect(page.locator('#btabs button[data-t="playlist"]')).toHaveCount(0);
  await choose(page);
  await expect(page.locator('#nectar-browser .sounds')).toBeVisible();   // the sounds are a part of the lanes there; the left column is closed
});

/** What of the heads of the rack lies outside the pane, over something else, or has a word that is cut off. */
const headFaults = (page: Page) => page.locator('#nectar-rack .rack-list').evaluate((list) => {
  const pane = list.getBoundingClientRect(), right = pane.left + list.clientWidth, faults: string[] = [];
  for (const row of list.querySelectorAll('.rack-row.block')) {
    let before = 0;
    for (const x of row.querySelectorAll<HTMLElement>('.rack-light, .rack-knob, .rack-mix, .rack-name, .rack-pattern select, .rack-pattern button, .rack-swing-label')) {
      const box = x.getBoundingClientRect(), what = x.className || x.tagName;
      if (!box.width) continue;   // it gave way
      if (box.left < pane.left - 0.5 || box.right > right + 0.5) faults.push(`${what} lies outside: ${Math.round(box.right)} of ${Math.round(right)}`);
      if (box.left < before - 0.5) faults.push(`${what} lies over what is before it`);
      before = box.right;
      if (x.tagName === 'BUTTON' && !x.matches('.rack-name') && x.scrollWidth > x.clientWidth + 1) faults.push(`${what} is cut off`);
      if (x instanceof HTMLSelectElement && x.selectedOptions[0] && x.selectedOptions[0].value.length < 20) {
        // as wide as the list would be with only the chosen word in it
        const alone = x.cloneNode(false) as HTMLSelectElement;
        alone.append(new Option(x.selectedOptions[0].text));
        alone.style.cssText = 'position:absolute;visibility:hidden;min-width:0;max-width:none;width:auto';
        x.parentElement!.append(alone);
        const wanted = alone.getBoundingClientRect().width;
        alone.remove();
        if (box.width < wanted - 0.5) faults.push(`${what} cuts "${x.selectedOptions[0].text}" off: ${Math.round(box.width)} of ${Math.round(wanted)}`);
      }
    }
  }
  return faults;
});

for (const width of [1280, 1600]) {
  test(`the head of a block lies inside the rack at ${width} wide, with every word whole, and the pattern, its length and Loop always there`, async ({ page }, info) => {
    await page.setViewportSize({ width, height: 800 });
    await choose(page);
    const head = page.locator('#nectar-rack .rack-row.block');
    await expect(head).toBeVisible();
    const look = async (name: string) => {
      for (const theme of ['studio-dark', 'light']) {
        await page.evaluate(async (t) => (await import('/app/ui.js')).setTheme(t), theme);
        await expect.poll(() => headFaults(page), `${name}, ${theme}`).toEqual([]);
        for (const what of ['.rack-pick', '.rack-length', '.rack-loop']) await expect(head.locator(what)).toBeVisible();
        await info.attach(`${name}-${theme}`, { body: await page.locator('#nectar-rack').screenshot({ path: info.outputPath(`${name}-${theme}.png`) }), contentType: 'image/png' });
      }
    };
    await look('main');
    // a long name gives way itself and pushes nothing out
    const doc = await api('/api/doc?path=song.amplet'), long = 'a-very-long-name-for-the-pattern-of-the-second-chorus';
    const text = song.replace('snare:....x.......x...\n', `snare:....x.......x...\n  patterns ${long}=kick:x...............\n`);
    await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text } });
    await head.locator('.rack-pick').selectOption(long);
    await expect(head.locator('.rack-pick')).toHaveAttribute('title', `Pattern: ${long}`);
    await look('long');
    // the steps scroll to the side; the head stays
    await page.locator('#nectar-rack .rack-list').evaluate((list) => { list.scrollLeft = 200; });
    await look('scrolled');
    // what gave way is in the menu of the name
    await head.locator('.rack-name').click({ button: 'right' });
    for (const item of ['Pattern', 'Length: 16 steps', 'Swing: 0%']) await expect(page.locator('#menu')).toContainText(item);
    await page.locator('#menu .sub', { hasText: /^Pattern/ }).hover();
    for (const item of ['New…', 'Clear']) await expect(page.locator('#menu')).toContainText(item);
  });
}

test('a loose block shows its name whole, and the reason as far as there is room', async ({ page }, info) => {
  await choose(page);
  const doc = await api('/api/doc?path=song.amplet');
  const text = song.replace('synth bass at', 'midi-clip verse-idea at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\nsynth bass at');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text } });
  const label = page.locator('#nectar-playlist .pl-loose[data-block="verse-idea"] .pl-label');
  await boxOf(label);   // the list is drawn again after an edit
  await label.scrollIntoViewIfNeeded();
  const name = label.locator('.pl-name');
  await expect(name).toHaveText('verse-idea');
  // whole: as wide as its text, and inside the label
  expect(await name.evaluate((x) => {
    const range = document.createRange();
    range.selectNodeContents(x);
    const words = range.getBoundingClientRect(), box = x.getBoundingClientRect(), all = x.parentElement!.getBoundingClientRect();
    return { whole: words.width > 0 && words.width <= box.width + 0.5, inside: box.right <= all.right };
  })).toEqual({ whole: true, inside: true });
  await expect(label.locator('.pl-reason')).toBeVisible();
  await expect(label).toHaveAttribute('title', /^verse-idea: it is not connected/);
  await expect(label).toHaveAttribute('aria-label', /Loose: it is not connected/);
  await page.locator('#nectar-playlist').screenshot({ path: info.outputPath('loose.png') });
});

test('the word that says how notes are written stands beside their picture and not over it', async ({ page }, info) => {
  await choose(page);
  const doc = await api('/api/doc?path=song.amplet');
  const text = song.replace('synth bass at 1 for 4 {\n  from riff.notes', 'midi-clip high at 1 for 4 {\n  notes riff.notes |> transpose(12)\n}\n\nsynth bass at 1 for 4 {\n  from high.notes');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text } });
  const box = page.locator('#nectar-rack [data-row="bass/bass"] .rack-notes'), how = box.locator('.rack-how');
  await expect(how).toHaveText('formula');
  const word = await boxOf(how), picture = await boxOf(box.locator('svg')), all = await boxOf(box);
  expect(word.x + word.width).toBeLessThanOrEqual(picture.x + 0.5);
  expect(word.x).toBeGreaterThanOrEqual(all.x);
  expect(picture.width).toBeGreaterThan(200);
  await page.locator('#nectar-rack').screenshot({ path: info.outputPath('formula.png') });
  await page.setViewportSize({ width: 420, height: 860 });   // the same word on a phone
  await expect(page.locator('body[data-frame]')).toBeVisible();
  await expect(page.locator('.rack-how:visible').first()).toHaveText('formula');
});
