import { test, expect, type Page } from '@playwright/test';
import { api, freshServerPerTest, openApp, state } from '../../web/tests/support';

// Nectar issue 56: a recording is a clip on the bar it was made for, connected to the mixer, in one step of Undo, and "Record again" does it over on the same bar. With the fake microphone.
freshServerPerTest();
test.use({ permissions: ['microphone'], launchOptions: { args: ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream'] } });
const song = `composition "take" { ample 4  tempo 120  master-seed 3 }

drums beat at 1 for 8 {
  pattern kick:x...x...x...x...
}

mixer console {
  inputs 4
  from beat.audio -> audio1
}

master out {
  from console.audio -> audio
}
`;
const songText = async () => (await api('/api/doc?path=song.amplet')).text as string;

test.beforeEach(async ({ page }) => {
  await openApp(page);
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song } });
  await expect.poll(async () => (await state(page)).text).toBe(song);
});

async function record(page: Page, options: { bar?: number } = {}) {
  await page.evaluate(async (o) => { await (await import('/app/recorder.js')).openRecorder(o); }, options);
  const dialog = page.locator('dialog.recorder');
  await expect(dialog).toBeVisible();
  await dialog.locator('#rec-count').uncheck();
  await dialog.getByRole('button', { name: /Record$/ }).click();
  await expect(dialog.getByText(/Recording\.\.\. [\d.]+ s/)).toBeVisible({ timeout: 15000 });
  await page.waitForTimeout(1000);
  await dialog.getByRole('button', { name: /Stop/ }).click();
  await expect(dialog.locator('.rec-take')).toHaveCount(1, { timeout: 15000 });
  await dialog.getByRole('button', { name: 'Use in project' }).click();
}

test('in Nectar the take is on its bar and connected, and Record again takes it back and opens on the same bar', async ({ page }) => {
  await page.evaluate(async () => (await import('/app/workflow.js')).chooseWorkflow('nectar'));
  await record(page, { bar: 5 });
  await expect(page.locator('dialog.recorder')).toHaveCount(0);   // the only take is used: the window is done
  await expect.poll(songText, { timeout: 15000 }).toMatch(/import-audio recording at 5 for 1 \{/);
  expect(await songText()).toContain('from recording.audio -> audio2');
  await page.locator('#toast').getByRole('button', { name: 'Record again' }).click();
  await expect(page.locator('dialog.recorder #rec-bar')).toHaveValue('5');
  await expect.poll(songText).toBe(song);
});

test('for somebody who never chose a take is a loose block, as it was', async ({ page }) => {
  await record(page);
  await expect.poll(songText, { timeout: 15000 }).toContain('import-audio recording {');
  expect(await songText()).not.toContain('from recording.audio');
  await expect(page.locator('dialog.recorder #rec-bar')).toHaveCount(0);
});
