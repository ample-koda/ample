import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, node, openApp, state } from '../../web/tests/support';

// The drum voice editor of the web (NT9 c): one card per voice, a control patches the text of the block, one Undo takes it back. The feature is behind the
// experimental switch (sections), so this server is started with it. Pictures: DRUM_VOICE_SHOTS=<folder> writes them (the owner gets every screenshot).
const SONG = `composition "voices" { ample 1  tempo 110  master-seed 3 }

drum-voice kit at 1 for 2 {
  voice kick { preset 808-kick  decay 600ms }
  voice snare { preset 909-snare }
  pattern kick:x...x...x...x... snare:....x.......x...
}

master master {
  from kit.audio -> audio
}
`;

freshServer({ song: SONG, env: { AMPLE_EXPERIMENTAL: 'sections' } });

let page_: any = null;
const text = async () => ((await state(page_)).text as string);
const shot = async (page, name: string, target = '#studio[open]') => {
  const folder = process.env.DRUM_VOICE_SHOTS;
  if (!folder) return;
  fs.mkdirSync(folder, { recursive: true });
  await page.locator(target).screenshot({ path: path.join(folder, name + '.png') });
};

test('the voices of a drum-voice block are cards, a control patches the text and one Undo takes it back', async ({ page }) => {
  page_ = page;
  await openApp(page, { reset: false });
  await node(page, 'kit').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  const panel = page.locator('#studio[open] .drum-voice-controls');
  await expect(panel).toBeVisible();
  await expect(panel.locator('.drum-voice-card')).toHaveCount(2);
  await expect(panel.getByRole('region', { name: 'Voice kick' })).toBeVisible();
  await shot(page, 'drum-voice-web-open');

  const before = await text();
  expect(before).toContain('voice kick { preset 808-kick  decay 600ms }');
  await panel.getByLabel('Preset of kick').selectOption('909-kick');
  await expect.poll(text).toContain('preset 909-kick');
  expect(await text()).not.toContain('preset 808-kick');
  expect(await text()).toContain('voice snare { preset 909-snare }');   // the other voice is as it was
  await shot(page, 'drum-voice-web-changed');

  await page.keyboard.press('Escape');
  await page.keyboard.press('Control+z');   // one Undo
  await expect.poll(async () => (await state(page)).text).toBe(before);
});
