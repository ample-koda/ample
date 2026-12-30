import { test, expect, type Page } from '@playwright/test';
import { addTemplateBlock, api, dialog, freshServer, node, openApp, showBlock, srcText } from '../../web/tests/support';

// The lanes of Nectar are the first view there; the cards stand in Blocks.
async function openCard(page: Page, id: string) {
  await page.locator('#vs-blocks').click();
  await showBlock(page, id);   // the blocks of the tests before it stand on the board too: far out a double click on the name changes the name
  await node(page, id).dblclick();
}

// A knob: its menu, a new curve that changes no sound, and the wheel (issues 1, 15, 30, 31, 79, 83).
freshServer();
const value = async (block: string, name: string) => ((await api('/api/doc?path=song.amplet')).blocks as { name: string; parameters: { name: string; value: string }[] }[])
  .find((b) => b.name === block)?.parameters.find((p) => p.name === name)?.value;

test('Create automation clip makes a flat curve at the value that holds, and Remove takes it away', async ({ page }) => {
  await page.setViewportSize({ width: 1500, height: 950 });
  await page.addInitScript(() => localStorage.setItem('ample.workflow', JSON.stringify('nectar')));
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'filter', 'k-filter');
  const before = Number.parseFloat(String((await value('k-filter', 'cutoff')) ?? Number.NaN));
  await openCard(page, 'k-filter');
  const knob = page.locator('dialog.studio-floating[open]').getByRole('slider', { name: 'Cutoff' });
  await expect(knob).toBeVisible();
  await knob.click({ button: 'right' });
  await page.locator('#menu').getByText('Create automation clip').click();
  await expect.poll(async () => String(await value('k-filter', 'cutoff'))).toMatch(/^"?auto\(/);
  const numbers = [...String(await value('k-filter', 'cutoff')).matchAll(/:(-?\d+(?:\.\d+)?)/g)].map((m) => Number(m[1]));
  expect(new Set(numbers).size).toBe(1);   // flat
  if (Number.isFinite(before)) expect(numbers[0]).toBe(before);
});

test('a turn of the wheel over a knob is one step of Undo', async ({ page }) => {
  await page.setViewportSize({ width: 1500, height: 950 });
  await page.addInitScript(() => localStorage.setItem('ample.workflow', JSON.stringify('nectar')));
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'delay', 'w-delay');
  await openCard(page, 'w-delay');
  const knob = page.locator('dialog.studio-floating[open]').getByRole('slider', { name: 'Time' });
  const steps = () => page.evaluate(() => import('/app/store.js' as string).then((s) => s.S.undo.length)), before = await steps();
  await knob.hover();
  for (let i = 0; i < 4; i++) await page.mouse.wheel(0, -100);
  await expect.poll(steps).toBe(before + 1);
});

test('AMPLE: the wheel over a knob that was not clicked turns nothing', async ({ page }) => {
  await page.setViewportSize({ width: 1500, height: 950 });
  await page.addInitScript(() => localStorage.setItem('ample.workflow', JSON.stringify('ample')));
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'delay', 'a-delay');
  await node(page, 'a-delay').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  const knob = page.locator('dialog.studio-floating[open]').getByRole('slider', { name: 'Time' });
  const now = await knob.getAttribute('aria-valuenow');
  await knob.hover();
  await page.mouse.wheel(0, -100);
  await expect(knob).toHaveAttribute('aria-valuenow', String(now));
});

const floating = (page: Page) => page.locator('dialog.studio-floating[open]');
const workflow = (page: Page, id: string) => page.addInitScript((w) => localStorage.setItem('ample.workflow', JSON.stringify(w)), id);

test('a scroll of the page that began beside a knob turns no knob that comes under the mouse', async ({ page }) => {
  await page.setViewportSize({ width: 1500, height: 950 });
  await workflow(page, 'nectar');
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'synth', 's-scroll');
  await openCard(page, 's-scroll');
  const knob = floating(page).getByRole('slider', { name: 'Release' }), now = await knob.getAttribute('aria-valuenow'), heading = floating(page).locator('.studio-group-head').first();
  // on a busy machine a turn can come more than 300 ms after the one before it, and then it is a new turn by the rule: that try says nothing, so it is done again
  await page.evaluate(() => {
    (window as any).__turns = [];
    addEventListener('wheel', (event) => (window as any).__turns.push(event.timeStamp), true);
  });
  await expect(async () => {
    await page.waitForTimeout(500);
    await page.evaluate(() => { (window as any).__turns = []; });
    const at = (await knob.boundingBox())!;
    await heading.hover();
    await page.mouse.wheel(0, 40);
    await page.mouse.move(at.x + at.width / 2, at.y + at.height / 2);
    await page.mouse.wheel(0, 40);   // the same scroll goes on
    await page.waitForTimeout(100);
    await page.mouse.wheel(0, 40);   // and on, over the knob
    await expect.poll(() => page.evaluate(() => (window as any).__turns.length)).toBe(3);
    const turns: number[] = await page.evaluate(() => (window as any).__turns);
    if (Math.max(turns[1] - turns[0], turns[2] - turns[1]) < 290) return;
    // the knob may have moved, as it should after a rest: back to where it was
    await page.waitForTimeout(600);
    if (await knob.getAttribute('aria-valuenow') !== now) await page.locator('#btn-undo').evaluate((b: HTMLElement) => b.click());
    await expect(knob).toHaveAttribute('aria-valuenow', String(now));
    throw new Error(`the turns came too far apart: ${turns.join(', ')}`);
  }).toPass({ timeout: 60000 });
  await page.waitForTimeout(600);   // longer than the rest after which a turn is written
  await expect(knob).toHaveAttribute('aria-valuenow', String(now));
  await page.mouse.wheel(0, 40);   // a new turn after a rest is one of the knob: so the lines above prove something
  await expect(knob).not.toHaveAttribute('aria-valuenow', String(now));
});

test('Nectar: a double click on a synth opens its window once and the canvas stays; the </> goes to the source', async ({ page }) => {
  await page.setViewportSize({ width: 1500, height: 950 });
  await workflow(page, 'nectar');
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'synth', 'o-synth');
  await openCard(page, 'o-synth');
  await expect(floating(page)).toHaveCount(1);
  await expect(node(page, 'o-synth')).toBeVisible();
  await node(page, 'o-synth').dblclick({ force: true });
  await expect(floating(page)).toHaveCount(1);
  await node(page, 'o-synth').getByRole('button', { name: 'Edit in source' }).evaluate((b: HTMLElement) => b.click());
  await expect.poll(() => srcText(page)).toContain('synth o-synth');
});

test('AMPLE: the same double click goes to the source and opens no window', async ({ page }) => {
  await page.setViewportSize({ width: 1500, height: 950 });
  await workflow(page, 'ample');
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'synth', 'q-synth');
  await openCard(page, 'q-synth');
  await expect.poll(() => srcText(page)).toContain('synth q-synth');
  await expect(floating(page)).toHaveCount(0);
});

test('the window of a plain synth: groups, a sound in one step, Advanced with what is set, and the button to sections', async ({ page }) => {
  await page.setViewportSize({ width: 1500, height: 950 });
  await workflow(page, 'nectar');
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'synth', 'g-synth');
  await openCard(page, 'g-synth');
  const panel = floating(page), steps = () => page.evaluate(() => import('/app/store.js' as string).then((s) => s.S.undo.length));
  await expect(panel.locator('.studio-group-head')).toHaveText(['SOUND', 'ENVELOPE']);
  const names = await panel.getByRole('slider').evaluateAll((all) => all.map((e) => String(e.getAttribute('aria-label')).toLowerCase()));
  expect(names.filter((n) => ['attack', 'decay', 'sustain', 'release'].includes(n))).toEqual(['attack', 'decay', 'sustain', 'release']);
  const before = await steps();
  await panel.getByLabel('Preset', { exact: true }).selectOption('Warm pad');
  await expect.poll(() => value('g-synth', 'attack')).toBe('300 ms');
  await expect.poll(steps).toBe(before + 1);
  await page.locator('#btn-undo').evaluate((b: HTMLElement) => b.click());
  await expect.poll(async () => (await value('g-synth', 'attack')) ?? 'default').not.toBe('300 ms');
  // a technical value that the song has is counted on the closed group
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc/edit', { method: 'POST', body: { path: 'song.amplet', baseVersion: doc.version, op: { type: 'setParameter', block: 'g-synth', name: 'math', value: 'ample-legacy-v0.2.2' } } });
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
  await openCard(page, 'g-synth');
  // what the song writes of these, the new line among them: a block in a song of ample 1 can hold more of them
  const made = (await api('/api/doc?path=song.amplet')).blocks.find((b: { name: string }) => b.name === 'g-synth').parameters as { name: string }[];
  const technical = made.map((p) => p.name).filter((n) => ['channels', 'math', 'ties', 'curve-calls'].includes(n));
  expect(technical).toContain('math');
  await expect(floating(page).locator('.studio-group-more')).toContainText(`· ${technical.length} set`);
  // the big synth: asked first, then one step
  await floating(page).getByRole('button', { name: 'Make it a synth with sections…' }).click();
  await expect(page.locator('#dlg')).toContainText('can change a little');
  await dialog(page, 'Cancel');
  expect((await api('/api/doc?path=song.amplet')).text).not.toContain('osc 1');
  await floating(page).getByRole('button', { name: 'Make it a synth with sections…' }).click();
  await dialog(page, 'Make it');
  await expect.poll(async () => (await api('/api/doc?path=song.amplet')).text).toContain('osc 1 { wave saw');
  await expect(floating(page).getByLabel('Synth', { exact: true })).toBeVisible();
  await page.locator('#btn-undo').evaluate((b: HTMLElement) => b.click());
  await expect.poll(async () => (await api('/api/doc?path=song.amplet')).text).not.toContain('osc 1');
});
