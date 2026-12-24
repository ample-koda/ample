import { test, expect, type Page } from '@playwright/test';
import { addTemplateBlock, api, freshServerPerTest, node, openApp } from '../../web/tests/support';

// A take that is played with the letters of the computer keyboard (issue 40): Record of the transport bar and that of the keyboard are one, what is kept is one step of Undo, and the metronome
// and the count-in of the bar are those of the take.
freshServerPerTest();

type Block = { name: string; parameters: { name: string; value: string }[] };
const song = async () => api('/api/doc?path=song.amplet') as Promise<{ text: string; blocks: Block[] }>;
const notesOf = async (block: string) => (await song()).blocks.find((b) => b.name === block)?.parameters.find((p) => p.name === 'notes')?.value ?? '';
const choose = async (page: Page, id: string) => {
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await node(page, id).locator('.nh .t').click();
};

test.beforeEach(async ({ page }) => {
  // Nectar with the board in view: the clips of these tests are chosen on it
  await page.addInitScript(() => {
    localStorage.setItem('ample.workflow', JSON.stringify('nectar'));
    localStorage.setItem('ample.workflow.own', JSON.stringify({ layout: 'ample' }));
  });
  await openApp(page);
});

test('Record of the bar opens the keyboard, a letter is recorded, and what is kept goes out with one Undo', async ({ page }) => {
  await addTemplateBlock(page, 'midi-clip', 'tune');
  const before = await notesOf('tune');
  await choose(page, 'tune');
  await page.evaluate(async () => { (await import('/app/typing-keys.js')).startTypingKeys(); });
  const bar = page.locator('#tb-record'), dock = page.locator('#keys-dock');
  await bar.click();
  await expect(dock.locator('.keys-record')).toHaveAttribute('data-state', 'waiting');
  await expect(bar).toHaveAttribute('data-state', 'armed');
  await expect(dock.locator('.keys-typing')).toHaveText('Keys: on');
  await page.keyboard.press('z', { delay: 250 });
  await expect(bar).toHaveAttribute('data-state', 'recording');
  await bar.click();
  await expect(bar).toHaveAttribute('data-state', 'off');
  await expect(dock.locator('.mls-review')).toBeVisible();
  await dock.locator('.mls-review-keep').click();
  await expect.poll(async () => (await song()).text).toContain(':48:');
  await page.evaluate(async () => { await (await import('/app/store.js')).undo(); });
  await expect.poll(async () => (await song()).text).not.toContain(':48:');
  expect(await notesOf('tune')).toBe(before);
});

test('the metronome and the count-in of the bar and of the keyboard are one', async ({ page }) => {
  await page.locator('#btn-keys').click();
  await page.locator('#keys-dock').getByRole('button', { name: 'Maximize the keyboard' }).click();
  const box = page.locator('#keys-dock').getByLabel('Metronome', { exact: true }), bars = page.locator('#keys-dock').getByLabel('Count-in', { exact: true }), click = page.locator('#tb-click');
  await expect(box).toBeChecked();   // nobody used the switch yet: a take clicks, a song does not
  await expect(click).toHaveAttribute('aria-pressed', 'false');
  await click.click();
  await expect(click).toHaveAttribute('aria-pressed', 'true');
  await box.uncheck();
  await expect(click).toHaveAttribute('aria-pressed', 'false');
  const countIn = () => page.evaluate(async () => { (await import('/app/transport-bar.js')).toggleCountIn(); });
  await bars.selectOption('2');
  await countIn();
  await expect(bars).toHaveValue('0');
  await countIn();
  await expect(bars).toHaveValue('2');
});

test('what a take writes is one choice, and choosing a workflow does not change it', async ({ page }) => {
  await page.locator('#btn-keys').click();
  await page.locator('#keys-dock').getByRole('button', { name: 'Maximize the keyboard' }).click();
  const writes = page.locator('#keys-dock').getByLabel('Keep writes', { exact: true });
  await expect(writes).toHaveValue('auto');
  await writes.selectOption('off');
  const now = (call: string) => page.evaluate(async (to) => { const m = await import('/app/workflow.js'); if (to) m.chooseWorkflow(to); return m.behaviour('take.connect'); }, call);
  expect(await now('')).toBe('off');
  expect(await now('ample')).toBe('off');
  await page.evaluate(async () => { (await import('/app/workflow.js')).setBehaviour('take.connect', 'ask'); });
  await expect(writes).toHaveValue('ask');
});
