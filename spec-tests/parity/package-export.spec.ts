import { createHash } from 'node:crypto';
import * as fs from 'node:fs';
import * as path from 'node:path';
import { test, expect } from '@playwright/test';
import { freshServer, openApp, ownServer } from '../../web/tests/support';

// The .ampletx export, viewer and import dialogs. The demo song is saved, so a Full package can be made and read back.
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page); });

const openExport = async (page) => {
  await page.locator('.savemore').first().click();
  await page.locator('#menu div', { hasText: 'Export package' }).first().click();
  await expect(page.locator('#tx-export')).toBeVisible();
};

test('the export dialog shows what goes in and writes a Full package that is never overwritten', async ({ page }) => {
  await openExport(page);
  await expect(page.locator('#tx-preview .tx-tiles')).toBeVisible({ timeout: 90000 });
  await expect(page.locator('#tx-do-export')).toBeEnabled();
  await page.locator('#tx-name').fill('spec-full');
  await page.click('#tx-do-export');
  await expect(page.locator('#tx-done')).toBeVisible({ timeout: 90000 });
  const file = path.join(ownServer()!.folder, 'exports', 'spec-full.ampletx');
  expect(fs.statSync(file).size).toBeGreaterThan(1000);
  expect(fs.readFileSync(file, 'utf8').startsWith('#AMPLETX 1')).toBe(true);
  // the same name again is refused, nothing is overwritten
  await page.click('#tx-do-export');
  await expect(page.locator('#tx-result .tx-error')).toContainText('AMP5435');
});

test('a song that plays plugins of this computer is offered as Derived first, and the choice of the person stays', async ({ page }) => {
  // no plugin is installed here, so the answer of the server gets the field that TrackerPackageTests checks on the real one
  await page.route('**/api/tx/export/preview?**', async (route) => {
    const answer = await route.fetch();
    await route.fulfill({ response: answer, json: { ...(await answer.json()), suggestedMode: 'derived' } });
  });
  await openExport(page);
  await expect(page.locator('#tx-preview .tx-tiles')).toBeVisible({ timeout: 90000 });
  await expect(page.locator('input[name="tx-mode"][value="derived"]')).toBeChecked();
  await page.locator('input[name="tx-mode"][value="full"]').check();
  await expect(page.locator('#tx-do-export')).toBeEnabled({ timeout: 90000 });
  await expect(page.locator('input[name="tx-mode"][value="full"]')).toBeChecked();
});

test('the FLAC option only exists for Derived and asks for a listening test before it writes', async ({ page }) => {
  await openExport(page);
  await expect(page.locator('#tx-opt-flac')).toBeHidden();
  await page.locator('input[name="tx-mode"][value="derived"]').check();
  await expect(page.locator('#tx-opt-flac')).toBeVisible();
  await expect(page.locator('#tx-export small', { hasText: 'NO guarantee' })).toBeVisible();
  await page.locator('input[name="tx-mode"][value="full"]').check();
  await expect(page.locator('#tx-opt-flac')).toBeHidden();
});

test('an earlier listening test that ends late does not take the place of the newer one', async ({ page }) => {
  let asked = 0, release = () => {};
  const held = new Promise<void>((resolve) => { release = resolve; });
  const lateDone = page.waitForResponse((r) => r.url().includes('/api/tx/flac/preview') && r.status() === 409);
  await page.route('**/api/tx/flac/preview', async (route) => {
    if (++asked === 1) {
      await held;
      await route.fulfill({ status: 409, contentType: 'application/json', body: JSON.stringify({ code: 'AMP5460', detail: 'late' }) });
    } else await route.fulfill({ json: { id: 'second', mastersIdentical: true, stems: [] } });
  });
  await openExport(page);
  await page.locator('input[name="tx-mode"][value="derived"]').check();
  await expect(page.locator('#tx-do-export')).toBeEnabled({ timeout: 90000 });
  await page.locator('#tx-opt-flac').check();
  await expect(page.locator('#tx-do-export')).toBeEnabled({ timeout: 90000 });
  await page.click('#tx-do-export');
  await expect.poll(() => asked).toBe(1);
  await page.locator('#tx-opt-whole').click();   // another choice: the test that is made is not for it
  await expect(page.locator('#tx-do-export')).toBeEnabled({ timeout: 90000 });
  await page.click('#tx-do-export');
  await expect(page.locator('#tx-flac-test')).toBeVisible();
  release();
  await lateDone;
  await page.evaluate(() => new Promise((done) => { requestAnimationFrame(() => requestAnimationFrame(done)); }));
  await expect(page.locator('#tx-flac-test')).toBeVisible();
  await expect(page.locator('#tx-result .tx-error')).toHaveCount(0);
});

test('the viewer opens a package read-only and the import plan lists the files before anything is written', async ({ page }) => {
  await openExport(page);
  await expect(page.locator('#tx-preview .tx-tiles')).toBeVisible({ timeout: 90000 });
  await page.locator('#tx-name').fill('spec-view');
  await page.click('#tx-do-export');
  await expect(page.locator('#tx-done')).toBeVisible({ timeout: 90000 });
  await page.getByRole('button', { name: 'Open it read-only' }).click();
  await expect(page.locator('#tx-viewer')).toBeVisible();
  await expect(page.locator('#tx-import')).toBeVisible();
  await page.click('#tx-import');
  await expect(page.locator('#tx-plan')).toBeVisible({ timeout: 60000 });
  await expect(page.locator('#tx-plan')).not.toContainText('Comparing the package');
});

test('the import asks where the samples go, shows the lines that change, and uses a sample that is there already', async ({ page }) => {
  const root = ownServer()!.folder;
  const wav = (step: number) => {
    const sound = Buffer.alloc(44 + 8820);
    sound.write('RIFF', 0); sound.writeUInt32LE(36 + 8820, 4); sound.write('WAVEfmt ', 8); sound.writeUInt32LE(16, 16); sound.writeUInt16LE(1, 20); sound.writeUInt16LE(1, 22);
    sound.writeUInt32LE(44100, 24); sound.writeUInt32LE(88200, 28); sound.writeUInt16LE(2, 32); sound.writeUInt16LE(16, 34); sound.write('data', 36); sound.writeUInt32LE(8820, 40);
    for (let i = 0; i < 4410; i++) sound.writeInt16LE(Math.round(8000 * Math.sin(i * step)), 44 + i * 2);
    return sound;
  };
  fs.mkdirSync(path.join(root, 'takes'), { recursive: true });
  for (const [name, step] of [['one', 0.05], ['two', 0.09]] as const) fs.writeFileSync(path.join(root, 'takes', `${name}.wav`), wav(step));
  const block = (name: string) => `import-audio ${name} at 1 for 1 {\n  file takes/${name}.wav\n}\n`;
  fs.writeFileSync(path.join(root, 'sampled.amplet'), `composition "s" { ample 4  tempo 120  master-seed 1 }\n${block('one')}${block('two')}mixer mix {\n  from one.audio -> audio1\n`
    + '  from two.audio -> audio2\n}\nmaster out {\n  from mix.audio -> audio\n}\n');
  await page.evaluate(async () => {
    const { api } = await import('/app/api.js');
    await api.post('/api/tx/export', { song: 'sampled.amplet', path: 'sampled.amplet', mode: 'full', name: 'sampled', includeMaster: false });
  });
  // one sample is somewhere else in the project now, the other is gone
  fs.mkdirSync(path.join(root, 'mine'));
  fs.renameSync(path.join(root, 'takes', 'one.wav'), path.join(root, 'mine', 'first.wav'));
  fs.rmSync(path.join(root, 'takes', 'two.wav'));
  fs.rmSync(path.join(root, 'sampled.amplet'));
  await page.evaluate(() => import('/app/package.js').then((m) => { m.openImportDialog('exports/sampled.ampletx'); }));
  await expect(page.locator('#tx-samples')).toContainText('The package has 2 samples');
  await expect(page.locator('input[name="tx-samples"][value="package"]')).toBeChecked();
  await page.locator('input[name="tx-samples"][value="folder"]').check();
  await expect(page.locator('#tx-changes ins')).toHaveText(['file mine/first.wav', 'file samples/sampled/two.wav']);
  await expect(page.locator('#tx-changes del')).toHaveText(['file takes/one.wav', 'file takes/two.wav']);
  await expect(page.locator('#tx-anyway')).toBeDisabled();
  if (process.env.AMPLE_SHOTS) await page.screenshot({ path: path.join(process.env.AMPLE_SHOTS, 'import-samples.png') });
  // a folder that cannot be says why, and the question stays to give another
  await page.locator('#tx-samples-folder').fill('../elsewhere');
  await page.locator('#tx-samples-folder').press('Tab');
  await expect(page.locator('#tx-plan .tx-error')).toContainText('The samples cannot go there');
  await expect(page.locator('#tx-convert')).toBeDisabled();
  await page.locator('#tx-samples-folder').fill('music/new');
  await page.locator('#tx-samples-folder').press('Tab');
  await expect(page.locator('#tx-changes ins').nth(1)).toHaveText('file music/new/two.wav');
  await page.click('#tx-convert');
  await expect(page.locator('#tx-imported')).toBeVisible();
  expect(fs.existsSync(path.join(root, 'music', 'new', 'two.wav'))).toBe(true);
  expect(fs.existsSync(path.join(root, 'music', 'new', 'one.wav'))).toBe(false);
  expect(fs.readFileSync(path.join(root, 'sampled.amplet'), 'utf8')).toContain('file mine/first.wav');
});

test('a new project shows its own plan first, what changed since is shown again, and one click is one import', async ({ page }) => {
  const root = ownServer()!.folder, fresh = `${root}-fresh`, file = path.join(root, 'one.ampletx');
  const sha = (text: string) => createHash('sha256').update(text).digest('hex');
  const write = (note: string, manifest = '{}') => {
    const entry = (name: string, role: string, text: string) => `#entry ${JSON.stringify({ path: name, role, encoding: 'text', sha256: sha(text), size: text.length, mediaType: 'text/plain',
      originalName: name, originalPath: name, trailingNewline: true, bodyBytes: text.length + 1 })}\n|${text}#end\n`;
    const song = entry('in.amplet', 'song', 'composition "x" { ample 4  tempo 100  master-seed 1 }\n');
    fs.writeFileSync(file, `#AMPLETX 1\n#kind full\n#manifest ${manifest}\n${song}${entry('notes/a.txt', 'source', note)}#endpackage\n`);
  };
  const applied: string[] = [];
  page.on('request', (r) => { if (r.url().includes('/api/tx/import/apply')) applied.push(r.postData() ?? ''); });
  const open = () => page.evaluate(() => import('/app/package.js').then((m) => { m.openImportDialog('one.ampletx'); }));
  fs.mkdirSync(path.join(root, 'notes'), { recursive: true });
  fs.writeFileSync(path.join(root, 'notes', 'a.txt'), 'one\n');
  try {
    write('one\n');
    await open();
    await expect(page.locator('#tx-plan')).toContainText('identical file already there');
    await page.locator('#tx-new-folder').fill(fresh);
    await page.click('#tx-new');
    await expect(page.locator('#tx-new-plan')).toContainText(fresh);
    await expect(page.locator('#tx-plan')).not.toContainText('identical file already there');   // nothing is there yet
    expect(applied).toHaveLength(0);
    await page.click('#tx-back');
    await expect(page.locator('#tx-plan')).toContainText('identical file already there');
    await page.click('#tx-new');
    await expect(page.locator('#tx-proceed')).toBeEnabled();
    write('two\n');   // the package changes after its plan was shown
    await page.click('#tx-proceed');
    await expect(page.locator('#tx-import-result .tx-error')).toContainText('AMP5447');
    await expect(page.locator('#tx-proceed')).toBeEnabled();   // the new plan is there
    expect(fs.existsSync(fresh)).toBe(false);
    await page.evaluate(() => { const b = document.querySelector<HTMLButtonElement>('#tx-proceed')!; b.click(); b.click(); });
    await expect(page.locator('#tx-imported')).toBeVisible();
    expect(applied).toHaveLength(2);
    expect(fs.readFileSync(path.join(fresh, 'notes', 'a.txt'), 'utf8')).toBe('two\n');
    await page.locator('#tx-import-dialog').getByRole('button', { name: 'Close', exact: true }).last().click();
    write('two\n', '{"dependencies":{"blocks":[{"type":"no-such-block","name":"x"}]}}');
    await open();
    for (const way of ['#tx-new', '#tx-anyway', '#tx-convert']) await expect(page.locator(way)).toBeDisabled();
    await expect(page.locator('#tx-import-buttons')).toContainText('cannot be imported with this AMPLE');
  } finally { fs.rmSync(fresh, { recursive: true, force: true }); }
});

test('an import that stopped halfway is offered at the start, and finished or taken back', async ({ page }) => {
  // what AMPLE leaves when it stops after the first of two files: the journal, one file in place and the song still in the stage
  const root = ownServer()!.folder;
  const sha = (text: string) => createHash('sha256').update(text).digest('hex');
  const song = 'composition "x" { ample 4  tempo 100  master-seed 1 }\n';
  const stop = (id: string, name: string) => {
    const stage = path.join(root, '.ample', 'tmp', `import-${id}`);
    fs.mkdirSync(stage, { recursive: true });
    fs.mkdirSync(path.join(root, '.ample', 'imports'), { recursive: true });
    fs.mkdirSync(path.join(root, name), { recursive: true });
    fs.writeFileSync(path.join(root, name, 'a.txt'), 'a\n');
    fs.writeFileSync(path.join(stage, '00001'), song);
    fs.writeFileSync(path.join(root, '.ample', 'imports', `${id}.pending.json`), JSON.stringify({
      id, song: `${name}.amplet`, package: `${name}.ampletx`, recordFile: `.ample/imports/${id}-${name}.json`, record: { song: `${name}.amplet` },
      files: [{ place: `${name}/a.txt`, staged: '00000', sha256: sha('a\n') }, { place: `${name}.amplet`, staged: '00001', sha256: sha(song) }],
    }));
  };
  stop('20261227-000000-aaaaaa', 'kept');
  stop('20261227-000001-bbbbbb', 'gone');
  await page.goto('about:blank');   // the address differs only after the #, which is no new start
  await openApp(page, { reset: false });
  const dialog = page.locator('#tx-stopped-dialog');
  await expect(dialog.locator('[data-import]')).toHaveCount(2);
  await dialog.locator('[data-import$="aaaaaa"]').getByRole('button', { name: 'Finish the import' }).click();
  await expect(dialog).toContainText('kept.amplet is imported.');
  await dialog.locator('[data-import$="bbbbbb"]').getByRole('button', { name: 'Take it back' }).click();
  await expect(dialog).toContainText('The import of gone.amplet was taken back.');
  expect(fs.readFileSync(path.join(root, 'kept.amplet'), 'utf8')).toBe(song);
  expect(fs.existsSync(path.join(root, 'gone'))).toBe(false);
  expect(fs.readdirSync(path.join(root, '.ample', 'imports')).filter((f) => f.endsWith('.pending.json'))).toEqual([]);
});
