// The sound of an opl block, and the options of synth and sampler for a new note, a held loop, a fade and a tuning, in their panels (W-UI-64; FN-11). The native pair is
// VoiceOptionUiTests.
import { expect, Locator, Page, test } from '@playwright/test';
import { node } from '../../web/tests/support';
import { songText, startSong, trackerServer } from './tracker-support';

trackerServer();

const songOf = (block: string) => ['composition "voices" { ample 4  tempo 125  master-seed 1 }', '', 'midi-clip m at 1 for 1 {', '  notes "1:0:1:60:100"', '}', '',
  ...block.split('\n'), '', 'master out {', '  from fx.audio -> audio', '}', ''].join('\n');

async function open(page: Page, block: string, panel: string): Promise<Locator> {
  await startSong(page, songOf(block));
  await node(page, 'fx').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  const found = page.locator(`#studio[open] ${panel}`);
  await expect(found).toBeVisible();
  return found;
}

// every text the song had, from the first: as many times Undo gives them back in turn
async function undoAll(page: Page, texts: string[]) {
  await page.keyboard.press('Escape');
  await expect(page.locator('#studio[open]')).toHaveCount(0);
  for (let i = texts.length - 2; i >= 0; i--) {
    await page.locator('#btn-undo').click();
    await expect.poll(songText, { message: `after ${texts.length - 1 - i} times Undo` }).toBe(texts[i]);
  }
}

async function changed(texts: string[], wanted: string) {
  await expect.poll(songText).toContain(wanted);
  const text = await songText();
  expect(text).not.toBe(texts.at(-1));
  texts.push(text);
}

const VOICE: [string, string][] = [['new-note', 'fade'], ['duplicate', 'note'], ['duplicate-action', 'off'], ['fade-out', '250 ms'], ['tuning', 'scales/19.scl'], ['tuning-root', '69']];
const HELD: [string, string][] = [['mode', 'ping-pong'], ['start', '10 ms'], ['end', '40 ms']];

for (const [type, block, sections] of [
  ['synth', 'synth fx {\n  osc 1 { wave saw }\n  from m.notes -> notes\n}', { voice: VOICE }],
  ['sampler', 'sampler fx {\n  file hit.wav\n  play { start 0 ms }\n  from m.notes -> notes\n}', { voice: VOICE, 'sustain-loop': HELD }],
] as [string, string, Record<string, [string, string][]>][]) {
  test(`W-UI-64 every new option of a ${type} is one change and one step of Undo`, async ({ page }) => {
    const panel = await open(page, block, '.synth-controls'), texts = [await songText()];
    for (const [kind, options] of Object.entries(sections)) {
      await panel.getByLabel('Kind of section').selectOption(kind);
      await panel.getByRole('button', { name: 'Add section', exact: true }).click();
      await changed(texts, `  ${kind} {`);
      const card = panel.getByRole('region', { name: `Section ${kind}`, exact: true });
      for (const [option, value] of options) {
        const box = card.getByLabel(`${option} of ${kind}`, { exact: true });
        await expect(card).toBeVisible();
        if (!(await box.count())) await card.getByLabel(`Add an option to ${kind}`).selectOption(option);
        await box.fill(value);
        await box.press('Enter');
        await changed(texts, `${option} ${value}`);
        await expect(box).toHaveValue(value);
      }
    }
    expect(texts).toHaveLength(1 + Object.values(sections).reduce((sum, options) => sum + 1 + options.length, 0));
    await undoAll(page, texts);
  });
}

test('W-UI-64 the sound of an opl block is one change and one step of Undo', async ({ page }) => {
  const panel = await open(page, 'opl fx {\n  preset glass-bells\n  from m.notes -> notes\n}', '.opl-controls'), texts = [await songText()];
  const preset = panel.getByRole('combobox', { name: 'Preset', exact: true });
  await expect(preset).toHaveValue('glass-bells');
  await preset.selectOption('reed');
  await changed(texts, 'preset reed');
  const joined = panel.getByRole('combobox', { name: 'Connection', exact: true });
  await expect(joined).toBeEnabled();
  const other = await joined.evaluate((s: HTMLSelectElement) => [...s.options].map((o) => o.value).find((v) => v !== s.value)!);
  await joined.selectOption(other);
  await changed(texts, `connection ${other}`);
  const wave = panel.getByRole('radiogroup').first().getByRole('radio', { checked: false }).first();
  await wave.click();
  await changed(texts, 'wave ');
  await undoAll(page, texts);
});
