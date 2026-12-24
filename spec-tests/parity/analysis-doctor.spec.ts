import fs from 'node:fs';
import path from 'node:path';
import { test, expect, Page } from '@playwright/test';
import { api, freshServer, openApp, ownServer } from '../../web/tests/support';

// The analysis of the master and the Doctor of the song: from the button to the result, the way a person does it.
const SONG = `composition "demo" { ample 3 tempo 120 master-seed 1 }

midi-clip clip at 1 for 2 {
  chords Am F
}

synth lead at 1 for 2 {
  from clip.notes -> notes
}

import-audio gone {
  file "audio/gone.wav"
}

master master {
  from lead.audio -> audio
}
`;
const GOOD = SONG.replace(/import-audio gone \{[^}]*\}\n\n/, '');
freshServer({ song: SONG });

/** Puts a song in place before the page opens: a page that is open keeps its own copy and would put that back. */
const write = async (text: string) => {
  const now = await api('/api/doc?path=song.amplet');
  const put = await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text, baseVersion: now.version } });
  expect(put.detail, 'the song of the test is in place').toBeUndefined();
  expect((await api('/api/doc?path=song.amplet')).text).toBe(text);
};
const build = async () => {
  await write(GOOD);
  await api('/api/build', { method: 'POST', body: { path: 'song.amplet' } });
};
const analysis = async (page: Page) => {
  await page.getByRole('button', { name: 'Analyse', exact: true }).click();
  const dialog = page.locator('dialog.analysis');
  await expect(dialog.locator('.analysis-status')).toContainText('Reads at most');
  return dialog;
};
/** Makes the state of a job say "running" for as long as the test wants, with the real job behind it. */
const heldJob = { job: 'a'.repeat(32), state: 'running', running: true, kinds: ['tempo', 'key'], kind: 'key', fraction: 0.5, results: [], stale: false };

test('the master is analysed and shown as a table and a spectrum', async ({ page }) => {
  await build();
  await openApp(page, { reset: false });
  const dialog = await analysis(page);
  await expect(dialog.getByRole('checkbox', { name: 'Melody' })).not.toBeChecked();
  await dialog.getByRole('button', { name: 'Analyse', exact: true }).click();
  await expect(dialog.locator('.analysis-status')).toHaveText('Done.', { timeout: 30000 });
  await expect(dialog.getByRole('row', { name: /^Key/ })).toBeVisible();
  await expect(dialog.getByRole('row', { name: /^Tempo .*BPM|^Tempo not found/ })).toBeVisible();
  await expect(dialog.getByRole('row', { name: /^Loudness -?\d+\.\d LUFS/ })).toBeVisible();
  if (process.env.AMPLE_LOOK) await page.screenshot({ path: `${process.env.AMPLE_LOOK}/analysis.png` });
  const plot = dialog.locator('.analysis-spectrum svg');
  const box = (await plot.boundingBox())!;
  await plot.hover({ position: { x: box.width / 2, y: box.height / 2 } });
  await expect(dialog.locator('.analysis-readout')).toHaveText(/Hz: -?\d+\.\d dB/);
  await plot.focus();
  const before = await dialog.locator('.analysis-readout').textContent();
  await page.keyboard.press('ArrowRight');
  await expect(dialog.locator('.analysis-readout')).not.toHaveText(before!);
  expect((await api('/api/doc?path=song.amplet')).text).toBe(GOOD);

  // one block instead of the master
  await dialog.getByLabel('What to analyse').selectOption({ label: 'Block lead' });
  for (const name of ['Tempo', 'Key', 'Spectrum']) await dialog.getByRole('checkbox', { name }).uncheck();
  await dialog.getByRole('button', { name: 'Analyse', exact: true }).click();
  await expect(dialog.locator('.analysis-status')).toHaveText('Done.', { timeout: 30000 });
  await expect(dialog.getByRole('row')).toHaveCount(5);
});

test('a song that was not built says so, and a refusal of the server is shown', async ({ page }) => {
  await write(SONG);
  await openApp(page, { reset: false });
  await page.route('**/api/analysis/master', (route) => (route.request().method() === 'POST'
    ? route.fulfill({ status: 409, json: { code: 'AMP5345', detail: 'An analysis of this project is still running.' } }) : route.continue()));
  const dialog = await analysis(page);
  await dialog.getByRole('button', { name: 'Analyse', exact: true }).click();
  await expect(dialog.locator('.analysis-status')).toHaveText('An analysis of this project is still running.');
  await expect(dialog.getByRole('button', { name: 'Analyse', exact: true })).toBeEnabled();
  await expect(dialog.getByRole('progressbar')).toBeHidden();
});

test('Stop asks the server to stop, and closing the dialog does so too', async ({ page }) => {
  await openApp(page, { reset: false });
  const stopped: string[] = [];
  let state = heldJob;
  await page.route('**/api/analysis/master*', (route) => {
    const asked = route.request().method() === 'POST' || route.request().url().includes('job=');
    return route.fulfill({ json: asked || stopped.length ? state : { state: 'none', running: false } });
  });
  await page.route('**/api/analysis/cancel', (route) => {
    stopped.push(route.request().postDataJSON().job);
    state = { ...heldJob, state: 'cancelled', running: false };
    return route.fulfill({ json: state });
  });
  let dialog = await analysis(page);
  await dialog.getByRole('button', { name: 'Analyse', exact: true }).click();
  await expect(dialog.locator('.analysis-status')).toHaveText('Key...');
  await expect(dialog.getByRole('progressbar')).toHaveJSProperty('value', 0.5);
  await dialog.getByRole('button', { name: 'Stop' }).click();
  await expect(dialog.locator('.analysis-status')).toHaveText('Stopped.');
  expect(stopped).toEqual([heldJob.job]);

  state = heldJob;
  await dialog.getByRole('button', { name: 'Analyse', exact: true }).click();
  await expect(dialog.locator('.analysis-status')).toHaveText('Key...');
  await dialog.getByRole('button', { name: 'Close' }).click();
  await expect.poll(() => stopped.length).toBe(2);
  dialog = page.locator('dialog.analysis');
  await expect(dialog).toHaveCount(0);
});

test('an installed plugin has to be allowed first', async ({ page }) => {
  await build();
  await openApp(page, { reset: false });
  const dialog = await analysis(page);
  await dialog.getByLabel('Analyser').selectOption('analysis-fake');
  const start = dialog.getByRole('button', { name: 'Analyse', exact: true });
  await expect(start).toBeDisabled();
  await expect(dialog.locator('.analysis-consent')).toContainText('network: no');
  await dialog.getByRole('button', { name: 'Allow for this project' }).click();
  await expect(start).toBeEnabled();
  await dialog.getByRole('checkbox', { name: 'Key' }).uncheck();   // the test plugin gives a wrong answer for the key on purpose
  await start.click();
  await expect(dialog.getByRole('row', { name: /^Tempo 120\.0 BPM/ })).toBeVisible({ timeout: 30000 });
});

test('the Doctor names the missing file and goes to its line', async ({ page }) => {
  await write(SONG);
  await openApp(page, { reset: false });
  await page.getByRole('button', { name: 'Doctor', exact: true }).click();
  const dialog = page.locator('dialog.doctor');
  const item = dialog.locator('.doctor-items li', { hasText: 'audio/gone.wav' });
  await expect(item).toBeVisible({ timeout: 15000 });
  await expect(dialog.locator('.doctor-check', { hasText: 'Backup' })).toBeVisible();
  if (process.env.AMPLE_LOOK) await page.screenshot({ path: `${process.env.AMPLE_LOOK}/doctor.png` });
  const text = (await dialog.textContent())!;
  expect(text).not.toContain(ownServer()!.folder);
  expect(text).not.toContain(ownServer()!.home);
  await item.getByRole('button', { name: 'Line 12' }).click();
  await expect(dialog).toHaveCount(0);
  // the cursor stands on the line that names the file
  await expect.poll(() => page.evaluate(() => {
    const editor = document.querySelector('#se-ta') as HTMLTextAreaElement | null;
    return editor ? editor.value.slice(editor.selectionStart).split('\n')[0] : '';
  })).toContain('audio/gone.wav');
  expect(fs.readFileSync(path.join(ownServer()!.folder, 'song.amplet'), 'utf8')).toContain('composition');
});

test('the Doctor opens from the help menu and checks again', async ({ page }) => {
  await openApp(page, { reset: false });
  await page.locator('#btn-help').click();
  await page.getByRole('menuitem', { name: 'Doctor…' }).click();
  const dialog = page.locator('dialog.doctor');
  await expect(dialog.locator('.doctor-check').first()).toBeVisible({ timeout: 15000 });
  await dialog.getByRole('button', { name: 'Check again' }).click();
  await expect(dialog.locator('.doctor-check').first()).toBeVisible({ timeout: 15000 });
});
