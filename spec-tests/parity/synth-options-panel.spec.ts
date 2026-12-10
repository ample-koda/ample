import { test, expect } from '@playwright/test';
import { freshServer, node, openApp, state } from '../../web/tests/support';

// #1812: the web synth 2.0 editor offers options the song does not write (an empty box, and the rest in a picker), the mod options the matrix has
// no column for, and a nested section the template knows. Typing a value into an empty box writes it into the section; one Undo takes it back.
const SONG = `composition "synth options" { ample 1  tempo 110  master-seed 3 }

synth lead at 1 for 2 {
  osc 1 { wave saw }
  lfo 1 { shape sine  rate 4 Hz }
  mod 1 { from lfo1  to osc1.pitch  amount 20 % }
}

master master {
  from lead.audio -> audio
}
`;

freshServer({ song: SONG, env: { AMPLE_EXPERIMENTAL: 'sections' } });

test('an option the song does not write can be typed in, and one Undo takes it back', async ({ page }) => {
  await openApp(page, { reset: false });
  await node(page, 'lead').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  const panel = page.locator('#studio[open] .synth-controls');
  await expect(panel).toBeVisible();
  const osc = panel.getByRole('region', { name: 'Section osc1' });
  await expect(osc.getByLabel('level of osc1')).toHaveValue('');
  await expect(osc.getByLabel('Add an option to osc1')).toBeVisible();
  await expect(osc.getByRole('button', { name: 'Add unison to osc1' })).toBeVisible();
  await expect(panel.getByLabel('smooth of mod1')).toBeVisible();

  const before = (await state(page)).text as string;
  await osc.getByLabel('level of osc1').fill('-6 dB');
  await osc.getByLabel('level of osc1').press('Enter');
  await expect.poll(async () => (await state(page)).text).toContain('osc 1 { wave saw  level -6 dB }');

  await page.keyboard.press('Escape');
  await page.keyboard.press('Control+z');
  await expect.poll(async () => (await state(page)).text).toBe(before);
});

// #2018 review: showing, picking and leaving an unwritten option changes nothing; redo puts a typed option back; a nested section is one step
test('an unwritten option changes the song only when a value is typed', async ({ page }) => {
  await openApp(page, { reset: false });
  await node(page, 'lead').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  const panel = page.locator('#studio[open] .synth-controls');
  const osc = panel.getByRole('region', { name: 'Section osc1' });
  await expect(osc).toBeVisible();
  const before = await state(page);

  await osc.getByLabel('Add an option to osc1').selectOption('fine');
  await expect(osc.getByLabel('fine of osc1')).toHaveValue('');
  await osc.getByLabel('fine of osc1').click();
  await osc.getByLabel('fine of osc1').fill('3');
  await osc.getByLabel('fine of osc1').fill('');
  await osc.getByLabel('level of osc1').press('Tab');
  await panel.getByLabel('smooth of mod1').press('Enter');
  await page.waitForTimeout(300);
  expect((await state(page)).text).toBe(before.text);
  expect((await state(page)).version).toBe(before.version);

  await osc.getByLabel('level of osc1').fill('-6 dB');
  await osc.getByLabel('level of osc1').press('Enter');
  await expect.poll(async () => (await state(page)).text).toContain('osc 1 { wave saw  level -6 dB }');
  const written = (await state(page)).text;
  await page.keyboard.press('Escape');
  await page.keyboard.press('Control+z');
  await expect.poll(async () => (await state(page)).text).toBe(before.text);
  await page.keyboard.press('Control+y');
  await expect.poll(async () => (await state(page)).text).toBe(written);
});

test('a nested section is added inside its parent as one step', async ({ page }) => {
  await openApp(page, { reset: false });
  await node(page, 'lead').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  const panel = page.locator('#studio[open] .synth-controls');
  const before = (await state(page)).text;
  await panel.getByRole('button', { name: 'Add unison to osc1' }).click();
  await expect.poll(async () => (await state(page)).text).toContain('unison { }');
  await expect(panel.getByRole('region', { name: 'Section osc1.unison' })).toBeVisible();
  await page.keyboard.press('Escape');
  await page.keyboard.press('Control+z');
  await expect.poll(async () => (await state(page)).text).toBe(before);
});
