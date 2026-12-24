import { test, expect, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// Nectar issue 58: F7 in the sequencer opens AMPLE Jam on the channel that was used last, without a choice on the first channel that has notes, and says why when a channel has no notes.
const SEQUENCE = ['sequencer 1', 'channel kick drum sample=samples/kick.wav', 'channel empty notes wave=sine', 'channel lead notes wave=square', 'channel bass notes wave=saw',
  'pattern verse bars=1', '  kick x...x...x...x...', '  lead 1:0:1:60:96 1:1:1:64:96', '  bass 1:0:2:36:90', 'playlist', '  clip verse track=1 at=1 for=4'];
freshServer({ song: ['composition "band" { ample 4  tempo 120  master-seed 3 }', 'sequencer sq at 1 for 4 {', '  sequence {', ...SEQUENCE.map((line) => `    ${line}`), '  }', '}', ''].join('\n') });

const notes = (page: Page) => page.locator('dialog.mls-panel').evaluate((d: any) => d.mlsDebug.rows().length);

test.beforeEach(async ({ page }) => {
  await openApp(page, { reset: false });
  await page.evaluate(async () => (await import('/app/sequencer.js')).openSequencer('sq'));
  await expect(page.locator('#sq-rack .sqchannel')).toHaveCount(4);
});

test('F7 without a chosen channel opens the first channel that has notes', async ({ page }) => {
  await page.keyboard.press('F7');
  await expect(page.locator('dialog.mls-panel')).toBeVisible();
  await expect.poll(() => notes(page)).toBe(2);   // lead: the drums have steps and "empty" has nothing
});

test('F7 opens the channel that was used last', async ({ page }) => {
  await page.locator('#sq-rack .sqchannel[data-channel="bass"]').click({ position: { x: 4, y: 4 } });
  await page.keyboard.press('F7');
  await expect(page.locator('dialog.mls-panel')).toBeVisible();
  await expect.poll(() => notes(page)).toBe(1);
});

test('F7 on a channel of steps says why there is no piano roll', async ({ page }) => {
  await page.locator('#sq-patterns .sqgridrow[data-voice="kick"] .seqc').first().click();
  await page.keyboard.press('F7');
  await expect(page.getByText('kick plays steps, not notes: it has no piano roll.')).toBeVisible();
  await expect(page.locator('dialog.mls-panel')).toHaveCount(0);
});
