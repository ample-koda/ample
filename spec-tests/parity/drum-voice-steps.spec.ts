import { test, expect } from '@playwright/test';
import { freshServer, node, openApp, state } from '../../web/tests/support';

// NT9: the step row of the drum voice editor (web). Sixteen steps per voice to try the voice in a pattern; a step changes nothing in the song.
const SONG = `composition "steps" { ample 1  tempo 110  master-seed 3 }

drum-voice kit at 1 for 2 {
  voice kick { preset 808-kick }
  pattern kick:x...x...x...x...
}

master master {
  from kit.audio -> audio
}
`;

freshServer({ song: SONG, env: { AMPLE_EXPERIMENTAL: 'sections' } });

test('a voice card has a step row: a step turns on and off, Play pattern plays, and the song text does not change', async ({ page }) => {
  await openApp(page, { reset: false });
  await node(page, 'kit').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  const row = page.locator('#studio[open] .drum-voice-controls').getByRole('group', { name: 'Step row of kick' });
  await expect(row).toBeVisible();
  await expect(row.locator('.drum-voice-step')).toHaveCount(16);
  const before = (await state(page)).text as string;
  const third = row.getByRole('button', { name: 'Step 3 of kick' });
  await expect(third).toHaveAttribute('aria-pressed', 'false');
  await third.click();
  await expect(third).toHaveAttribute('aria-pressed', 'true');
  await row.getByRole('button', { name: 'Play pattern' }).click();
  expect((await state(page)).text).toBe(before);
  // the plot (waveform and spectrum) of the voice can be scrolled into view as a whole, and Embed says why it is off
  const plotOf = page.locator('#studio[open] .drum-voice-card svg.studio-effect-plot').first();
  await plotOf.scrollIntoViewIfNeeded();
  await expect(plotOf.locator('text', { hasText: '1 kHz' })).toHaveCount(1);   // the spectrum has its axis
  await expect(plotOf).toBeInViewport({ ratio: 0.99 });   // 0.9986 measured: the frame of the dialog covers a fraction of a pixel
  await expect(page.locator('#studio[open]').getByText('Embed in the song is off')).toBeVisible();
  await plotOf.scrollIntoViewIfNeeded();
  if (process.env.DRUM_VOICE_SHOTS) await page.locator('#studio[open]').screenshot({ path: `${process.env.DRUM_VOICE_SHOTS}/drum-voice-steps-web.png` });
});
