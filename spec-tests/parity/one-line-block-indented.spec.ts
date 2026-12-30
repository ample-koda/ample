import { test, expect } from '@playwright/test';
import { freshServer, node, openApp, state } from '../../web/tests/support';

// A block on one line behind spaces, with a comment after its brace: read as a block, so it is edited as one too, and its comment comes along.
const SONG = `composition "one line" { ample 4  tempo 110  master-seed 3 }

midi-clip a at 1 for 2 { notes 1:0:1:60:100 }
  synth lead at 1 for 2 { osc 1 { wave saw }  release 200 ms; from a.notes -> notes }  # the pad
master out { from lead.audio -> audio }
`;

freshServer({ song: SONG });

test('a synth behind spaces with a comment after it: a rename and a value keep the other blocks on their line', async ({ page }) => {
  await openApp(page, { reset: false });
  await expect.poll(async () => (await state(page)).text).toBe(SONG);
  await page.evaluate(async () => { const s = await import('/app/store.js'); await s.edit([{ type: 'rename', block: 'lead', newName: 'pad' }]); });
  // a new name is written in the block and in the one that reads it; the clip is not touched
  const clip = 'midi-clip a at 1 for 2 { notes 1:0:1:60:100 }\n', out = 'master out {\n  from pad.audio -> audio\n}\n';
  const pad = (osc: string) => `  synth pad at 1 for 2 {\n    # the pad\n    osc 1 { ${osc} }\n    release 200 ms\n    from a.notes -> notes\n  }\n`;
  const head = SONG.slice(0, SONG.indexOf(clip));
  await expect.poll(async () => (await state(page)).text).toBe(head + clip + pad('wave saw') + out);
  await node(page, 'pad').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  const level = page.locator('#studio[open] .synth-controls').getByLabel('level of osc1');
  await level.fill('-6 dB');
  await level.press('Enter');
  await expect.poll(async () => (await state(page)).text).toBe(head + clip + pad('wave saw  level -6 dB') + out);
});
