import { test, expect, type Page } from '@playwright/test';
import { addTemplateBlock, api, freshServerPerTest, node, openApp } from '../../web/tests/support';

// The piano roll of Nectar with a real mouse and keyboard: S and K without a selection (25), F7 (58), the keys of the two sets (59), the names of the notes (69),
// the snap box (80), a note over the bar line (10), and drawing, wiping and duplicating as they were (84). Both workflows; a person who never chose is the first of them.
freshServerPerTest();

const paramsOf = async (block: string) => (await api('/api/doc?path=song.amplet')).blocks.find((b: { name: string }) => b.name === block)?.parameters as { name: string; value: string }[];
const notesOf = async (block: string) => (await paramsOf(block))?.find((p) => p.name === 'notes')?.value.replace(/^"|"$/g, '') ?? '';
const edit = (page: Page, ops: unknown[]) => page.evaluate(async (list) => { const s = await import('/app/store.js'); await s.edit(list); }, ops as never);
// Nectar with the board in view: the clips of these tests are chosen on it
const nectar = (page: Page) => page.addInitScript(() => {
  localStorage.setItem('ample.workflow', JSON.stringify('nectar'));
  localStorage.setItem('ample.workflow.own', JSON.stringify({ layout: 'ample' }));
});

async function clip(page: Page, name: string, param: string, value: string) {
  await addTemplateBlock(page, 'midi-clip', name);
  await edit(page, [{ type: 'setParameter', block: name, name: param, value: `"${value}"` }]);
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await node(page, name).locator('.nh .t').click();
}
async function openJam(page: Page, name: string, notes: string) {
  await clip(page, name, 'notes', notes);
  await page.getByRole('button', { name: /AMPLE Jam/ }).first().click();
  const panel = page.locator('dialog.mls-panel');
  await expect(panel).toBeVisible();
  await expect.poll(() => panel.locator('canvas.mls-grid').evaluate((c: HTMLCanvasElement) => c.clientWidth)).toBeGreaterThan(300);
  await panel.locator('canvas.mls-grid').focus();
  return panel;
}

test('for a person who never chose S and K without a selection work on every note', async ({ page }) => {
  await openApp(page);
  const panel = await openJam(page, 'ask', '1:0:2:60:96');
  await panel.locator('select.mls-snap').selectOption('1/4');
  await panel.locator('canvas.mls-grid').focus();
  await page.keyboard.press('Control+d');
  await page.keyboard.press('s');
  await expect.poll(() => notesOf('ask')).toBe('1:0:1:60:96 1:1:1:60:96');
  await page.keyboard.press('Control+d');
  await page.keyboard.press('k');
  await expect.poll(() => notesOf('ask')).toBe('1:0:1:60:96:9:0:0 1:1:1:60:96:9:0:0');
});

test('S and K without a selection change nothing and say why when letters need a selection', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.workflow.own', JSON.stringify({ 'roll.letters': 'selection' })));
  await openApp(page);
  const panel = await openJam(page, 'nsk', '1:0:2:60:96 1:2:2:64:96'), before = await notesOf('nsk');
  await page.keyboard.press('Control+d');
  await page.keyboard.press('s');
  await expect(panel.locator('.mls-status')).toContainText('S splits the selected notes. Nothing is selected: Ctrl+A selects all.');
  await page.keyboard.press('k');
  await expect(panel.locator('.mls-status')).toContainText('K turns the selected notes into drum notes.');
  expect(await notesOf('nsk')).toBe(before);
  await panel.locator('select.mls-snap').selectOption('1/4');
  await panel.locator('canvas.mls-grid').focus();
  await page.keyboard.press('Control+a');
  await page.keyboard.press('s');
  await expect.poll(() => notesOf('nsk')).toBe('1:0:1:60:96 1:1:1:60:96 1:2:1:64:96 1:3:1:64:96');
  await page.keyboard.press('Control+z');
  await expect.poll(() => notesOf('nsk')).toBe(before);   // one step
});

test('the snap box shows the snap that holds from the start', async ({ page }) => {
  await openApp(page);
  const panel = await openJam(page, 'nsb', '1:0:1:60:96'), snap = panel.locator('select.mls-snap');
  await expect(snap).toHaveValue('auto');   // before the first key
  await page.keyboard.down('Alt');
  await expect(snap).toHaveValue('free');
  await page.keyboard.up('Alt');
  await expect(snap).toHaveValue('auto');
});

test('F7 opens AMPLE Jam on a melody without touching the line, Write out is one step', async ({ page }) => {
  await openApp(page);
  await clip(page, 'tune', 'melody', 'a2:1 a2:1 e3:2');
  const before = await paramsOf('tune');
  await page.keyboard.press('F7');
  const panel = page.locator('dialog.mls-panel');
  await expect(panel).toHaveAttribute('aria-label', /AMPLE Jam/);
  await expect(panel.locator('.mls-written')).toContainText('These notes come from the melody line.');
  await expect.poll(() => panel.evaluate((d: any) => d.mlsDebug.rows().length)).toBe(3);
  await page.keyboard.press('F7');   // open already: it closes
  await expect(panel).toHaveCount(0);
  expect(await paramsOf('tune')).toEqual(before);
  await page.keyboard.press('F7');
  await page.getByRole('button', { name: 'Write out' }).click();
  await expect.poll(() => notesOf('tune')).toMatch(/^1:0:1:45:/);
  await expect(page.locator('.mls-written')).toHaveCount(0);
  await page.keyboard.press('Control+z');
  await expect.poll(async () => (await paramsOf('tune')).some((p) => p.name === 'melody')).toBe(true);
  expect(await notesOf('tune')).toBe('');
});

test('a person who never chose: Alt+A selects a chord and Alt+S does nothing', async ({ page }) => {
  await openApp(page);
  const panel = await openJam(page, 'nka', '1:0:1:60:96 1:0:1:64:96 1:2:1:67:96');
  await panel.evaluate((d: any) => { d.mlsDebug.state.selected = new Set([0]); });
  await page.keyboard.press('Alt+a');
  expect(await panel.evaluate((d: any) => d.mlsDebug.state.selected.size)).toBe(2);
  await page.keyboard.press('Alt+s');
  await expect(panel.locator('.mls-form')).toHaveCount(0);
});

test('Nectar: Alt+S opens Strum, Ctrl+L makes legato over the bar line, the menu shows the same keys', async ({ page }) => {
  await nectar(page);
  await openApp(page);
  const panel = await openJam(page, 'nkn', '1:0:1:60:96 1:3:0.5:62:96 2:1:1:64:96');
  await page.keyboard.press('Control+l');
  await expect.poll(() => notesOf('nkn')).toBe('1:0:3:60:96 1:3:1:62:96;tie=0 2:0:1:62:96;tie=0 2:1:1:64:96');
  await expect(panel.locator('.mls-status')).toContainText('2 notes made legato.');
  await page.keyboard.press('Control+a');
  await page.keyboard.press('Alt+s');
  await expect(panel.locator('.mls-form-title')).toHaveText('Strum');
  await page.keyboard.press('Escape');
  await panel.getByRole('button', { name: 'Menu' }).click();
  await panel.getByRole('button', { name: 'On the selected notes' }).click();
  await expect(panel.getByRole('menuitem', { name: /Strum/ })).toContainText('Alt+S');
  await expect(panel.getByRole('menuitem', { name: /Split selected notes into steps/ })).toContainText('Ctrl+U');
});

test('Nectar shows C5 for middle C and the song text stays the same', async ({ page }) => {
  await nectar(page);
  await openApp(page);
  const panel = await openJam(page, 'nnn', '1:0:1:60:96');
  await page.keyboard.press('Control+t');
  await expect(panel.locator('.mls-octave')).toHaveText('C5');   // Z plays 60
  expect(await notesOf('nnn')).toBe('1:0:1:60:96');
});

test('drawing, a note over the bar line, duplicating and wiping with the right button', async ({ page }) => {
  await openApp(page);
  const panel = await openJam(page, 'nod', '1:3:1:60:96 2:3:1:64:96');   // the second note makes the clip two bars long: a note ends where its clip ends
  await panel.locator('select.mls-snap').selectOption('1/4');
  const place = async (beat: number, pitch: number) => {
    const box = (await panel.locator('canvas.mls-grid').boundingBox())!;
    const v = await panel.evaluate((d: any) => { const s = d.mlsDebug.state; return { x: s.scrollX, y: s.scrollY, w: s.pxBeat, h: s.rowH }; });
    return { x: box.x + beat * v.w - v.x, y: box.y + (127 - pitch) * v.h - v.y + v.h / 2 };
  };
  const edge = await place(3.97, 60), to = await place(5, 60);
  await page.mouse.move(edge.x, edge.y);
  await page.mouse.down();
  await page.mouse.move(to.x, to.y, { steps: 6 });
  await page.mouse.up();
  await expect.poll(() => notesOf('nod')).toBe('1:3:1:60:96;tie=0 2:0:1:60:96;tie=0 2:3:1:64:96');
  const other = await place(7.5, 64);
  await page.mouse.click(other.x, other.y, { button: 'right' });
  await expect.poll(() => notesOf('nod')).toBe('1:3:1:60:96;tie=0 2:0:1:60:96;tie=0');
  expect(await panel.evaluate((d: any) => d.mlsDebug.rows().length)).toBe(1);   // one note on the screen
  await page.keyboard.press('Control+a');
  await page.keyboard.press('Control+b');
  await expect.poll(() => panel.evaluate((d: any) => d.mlsDebug.rows().length)).toBe(2);
  const from = await place(3.5, 60), end = await place(6.5, 60);
  await page.mouse.move(from.x, from.y);
  await page.mouse.down({ button: 'right' });
  await page.mouse.move(end.x, end.y, { steps: 12 });
  await page.mouse.up({ button: 'right' });
  await expect.poll(() => notesOf('nod')).toBe('');
});
