import { test, expect } from '@playwright/test';
import { freshServer, node, openApp, state } from '../../web/tests/support';

// #3570: a block on one line has its panel as any other; the first change writes that block over several lines, one Undo takes it back, and the others stay.
const SONG = `composition "one line" { ample 4  tempo 110  master-seed 3 }

midi-clip a at 1 for 2 { notes 1:0:1:60:100 }
synth lead at 1 for 2 { osc 1 { wave saw }  release 200 ms; from a.notes -> notes }
master out { from lead.audio -> audio }
`;

freshServer({ song: SONG });

test('a synth on one line opens in its panel, and a change writes only that block over several lines', async ({ page }) => {
  await openApp(page, { reset: false });
  for (const name of ['a', 'lead', 'out']) await expect(node(page, name)).toBeVisible();
  await node(page, 'lead').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  const level = page.locator('#studio[open] .synth-controls').getByLabel('level of osc1');
  await expect(level).toHaveValue('');
  expect((await state(page)).text).toBe(SONG);
  await level.fill('-6 dB');
  await level.press('Enter');
  const written = SONG.replace('{ osc 1 { wave saw }  release 200 ms; from a.notes -> notes }',
    '{\n  osc 1 { wave saw  level -6 dB }\n  release 200 ms\n  from a.notes -> notes\n}');
  await expect.poll(async () => (await state(page)).text).toBe(written);
  await page.keyboard.press('Escape');
  await page.keyboard.press('Control+z');
  await expect.poll(async () => (await state(page)).text).toBe(SONG);
});
