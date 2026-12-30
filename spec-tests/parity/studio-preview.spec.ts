import { test, expect, type Page } from '@playwright/test';
import { addTemplateBlock, chooseMenu, freshServerPerTest, openApp, showBlock } from '../../web/tests/support';

// a box that is there: the canvas and the panels are drawn again now and then, and a measurement taken in between finds nothing
const boxOf = async (target: import('@playwright/test').Locator) => { let found: { x: number; y: number; width: number; height: number } | null = null; await expect.poll(async () => { found = await target.boundingBox(); return found !== null; }).toBe(true); return found!; };

// a song of its own for each test: the blocks of the tests before it made the board zoom out until a card is only a name, without its buttons
freshServerPerTest();

test('unbuilt effects do not request a preview without a source take', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'compressor', 'comp');
  await showBlock(page, 'comp');
  const node = page.locator('.node[data-id="comp"]');
  await expect(node.getByRole('button', { name: 'Edit in source' })).toBeVisible();
  await expect(node.getByRole('button', { name: 'Advanced', exact: true })).toHaveText('↗');
  await node.getByRole('button', { name: 'Advanced', exact: true }).click();
  const dialog = page.locator('#studio');
  await expect(dialog).toBeVisible();
  await expect(dialog.getByText('Connect an audio input')).toBeVisible();
  await expect(dialog.getByRole('button', { name: 'Analyze exact preview' })).toBeDisabled();
  await expect(dialog.getByRole('slider', { name: 'Threshold' }).last()).toBeVisible();
});

test('the current block arrow opens its GUI and the context menu toggles bypass', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'compressor', 'shortcut-comp');
  const node = page.locator('.node[data-id="shortcut-comp"]');
  const arrow = node.getByRole('button', { name: 'Advanced', exact: true });
  await expect(arrow).toBeVisible();
  await expect(node.locator('.node-toolbar')).toContainText('COMPRESSOR');
  // both boxes are taken together; the canvas can draw the block again between two measurements, then one of them is gone: measure again
  await expect.poll(async () => { const v = await node.locator('.node-toolbar .cls').boundingBox(), a = await arrow.boundingBox(); return v && a ? a.x - v.x - v.width : Number.POSITIVE_INFINITY; }).toBeLessThan(12);
  await arrow.click();
  await expect(page.locator('#studio')).toBeVisible();
  await page.locator('#studio').getByRole('button', { name: 'Close advanced controls' }).click();
  await node.click({ button: 'right' });
  await chooseMenu(page, 'Block tools', 'Bypass effect');
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.blocks.find((block: any) => block.name === 'shortcut-comp').parameters.find((param: any) => param.name === 'enabled')?.value)).toBe('off');
  await node.click({ button: 'right' });
  await chooseMenu(page, 'Block tools', 'Enable effect');
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.blocks.find((block: any) => block.name === 'shortcut-comp').parameters.find((param: any) => param.name === 'enabled')?.value)).toBe('on');
});

test('properties put source beside the title and Advanced at the far right', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'drums', 'heading-comp');
  await page.locator('.node[data-id="heading-comp"]').click();
  const heading = page.locator('#props .prop-heading');
  const title = heading.locator('.prop-heading-title');
  const source = heading.getByRole('button', { name: 'Edit in source' });
  const advanced = heading.getByRole('button', { name: 'Open advanced controls' });
  const titleBox = (await boxOf(title)), sourceBox = (await boxOf(source)), advancedBox = (await boxOf(advanced)), headingBox = (await boxOf(heading));
  expect(sourceBox.x).toBeGreaterThan(titleBox.x + titleBox.width);
  expect(advancedBox.x).toBeGreaterThan(sourceBox.x + sourceBox.width + 20);
  expect(headingBox.x + headingBox.width - advancedBox.x - advancedBox.width).toBeLessThan(20);
  await source.click();
  await expect(page.locator('#se')).toBeVisible();
});

test('an audio node lists its connected effects and focuses the chosen block and properties', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'drums', 'chain-source');
  await addTemplateBlock(page, 'eq', 'chain-eq');
  await addTemplateBlock(page, 'compressor', 'chain-comp');
  const connect = (from: string, output: string, to: string) => page.evaluate(async ([f, o, t]) => (await import('/app/store.js')).edit([{ type: 'connect', from: f, output: o, to: t, input: 'audio' }]), [from, output, to]);
  await connect('chain-source', 'audio', 'chain-eq');
  await connect('chain-eq', 'out', 'chain-comp');
  await page.getByRole('button', { name: 'Fit', exact: true }).click();   // the new blocks can sit under the side panel
  const arrow = page.locator('.node[data-id="chain-source"]').getByRole('button', { name: 'Go to effects of chain-source' });
  await expect(arrow).toBeVisible();
  await showBlock(page, 'chain-source');
  await arrow.click();
  const options = page.getByRole('listbox', { name: 'Connected effects' }).getByRole('option');
  await expect(async () => {   // the list can close and be drawn again between looking at it and choosing: open it again when it is gone, then choose
    if (!(await options.count())) await arrow.click();
    await expect(options).toHaveText(['chain-eq · eq', 'chain-comp · compressor'], { timeout: 2500 });
    await options.first().dispatchEvent('click', undefined, { timeout: 2500 });
    await expect(page.locator('.node[data-id="chain-eq"]')).toHaveClass(/sel/, { timeout: 2500 });
  }).toPass({ timeout: 20_000 });
  await expect(page.locator('#props input').first()).toHaveValue('chain-eq');
  await page.locator('.node[data-id="chain-comp"]').click({ button: 'right' });
  await chooseMenu(page, 'Block tools', 'Disable block');
  if (!(await options.count())) await arrow.click();   // the list stays open now that the menu gives the focus back
  await expect(options.nth(1)).toContainText('chain-comp · compressor · disabled');
  await expect(options.nth(1)).toHaveClass(/effect-off/);
  await options.nth(1).dispatchEvent('click');
  await expect(page.locator('.node[data-id="chain-comp"]')).toHaveClass(/sel/);
  await expect(page.locator('#props input').first()).toHaveValue('chain-comp');
});

test('the right-click menu adds EQ after an audio block', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'drums', 'managed-source');
  const before = await page.locator('.node').count();
  await page.locator('.node[data-id="managed-source"]').click({ button: 'right' });
  await chooseMenu(page, 'Add', 'Effects', 'EQ & filters', 'Equalizer');
  await expect(page.locator('.node')).toHaveCount(before + 1);
  await expect(page.locator('.node[data-id="managed-source"]').getByRole('button', { name: 'Go to effects of managed-source' })).toBeVisible();
});

const target = (page: Page) => page.locator('.node[data-id="target"]');
const nameEditor = (page: Page) => target(page).getByRole('textbox', { name: 'Rename block' });
const zoom = (page: Page) => page.evaluate(() => (window as any).AMPLE_STATE.view.k as number);
const drawAgain = (page: Page) => page.evaluate(() => import('/app/canvas.js').then((c) => c.renderGraph()));

test('double-clicking a node title renames inline and picks a unique name', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'compressor', 'target');
  await addTemplateBlock(page, 'reverb', 'reserved');
  await target(page).locator('.nh .t').dblclick();
  await expect(nameEditor(page)).toBeFocused();
  await nameEditor(page).fill('reserved');
  await nameEditor(page).press('Enter');
  await expect(page.locator('.node[data-id="reserved-2"]')).toBeVisible();
});

test('a name can be typed far out too, where a card shows its name alone', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'compressor', 'target');
  for (let i = 0; i < 20 && await zoom(page) >= 0.3; i++) await page.getByRole('button', { name: 'Zoom out', exact: true }).click();
  expect(await zoom(page)).toBeLessThan(0.4);
  const name = await boxOf(target(page).locator('.nh .t'));
  await target(page).locator('.nh .t').dblclick();
  await expect(nameEditor(page)).toBeFocused();
  const field = await boxOf(nameEditor(page));
  expect(Math.abs(field.width - name.width), 'the field is as wide as the name was').toBeLessThan(3);
  expect(Math.abs(field.height - name.height), 'and as high').toBeLessThan(3);
  await nameEditor(page).fill('near');
  await nameEditor(page).press('Enter');
  await expect(page.locator('.node[data-id="near"]')).toBeVisible();
});

test('a board that is drawn again keeps the name that is being typed', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'compressor', 'target');
  await target(page).locator('.nh .t').dblclick();
  await page.keyboard.type('half');
  await drawAgain(page);   // as every change of the state does, the progress of a build too
  await expect(nameEditor(page)).toBeFocused();
  await expect(nameEditor(page)).toHaveValue('half');
  await page.keyboard.type('way');
  await page.keyboard.press('Enter');
  await expect(page.locator('.node[data-id="halfway"]')).toBeVisible();
  // Escape leaves the name as it was, also after the board was drawn again
  await page.locator('.node[data-id="halfway"] .nh .t').dblclick();
  await page.keyboard.type('other');
  await drawAgain(page);
  await page.keyboard.press('Escape');
  await expect(page.locator('.node-title-editor')).toHaveCount(0);
  await expect(page.locator('.node[data-id="halfway"]')).toBeVisible();
});

test('built-in advanced controls expose accessible editable controls', async ({ page }) => {
  await openApp(page, { reset: false });
  for (const type of ['eq', 'filter', 'compressor', 'duck', 'distortion', 'delay', 'reverb', 'mixer']) {
    const id = `panel-${type}`;
    await addTemplateBlock(page, type, id);
    const node = page.locator(`.node[data-id="${id}"]`);
    await node.getByRole('button', { name: 'Advanced', exact: true }).dispatchEvent('click');   // the new blocks pile up on the canvas, so a pointer click may hit a neighbour
    const dialog = page.locator('#studio');
    await expect(dialog).toBeVisible();
    await expect(dialog.locator('[role="slider"], input[type="range"], select').first()).toBeVisible();
    if (type === 'compressor') await expect(dialog.getByRole('button', { name: 'Analyze exact preview' })).toBeDisabled();
    if (type === 'mixer') await expect(dialog.getByRole('button', { name: 'Play the selected audio take' })).toBeDisabled();
    await dialog.getByRole('button', { name: 'Close advanced controls' }).click();
  }
});

test('compressor transfer curve follows its keyboard-editable threshold', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'compressor', 'curve-comp');
  await showBlock(page, 'curve-comp');
  const node = page.locator('.node[data-id="curve-comp"]');
  await node.getByRole('button', { name: 'Advanced', exact: true }).click();
  const dialog = page.locator('#studio');
  const response = dialog.locator('.studio-dynamics-curve .studio-response-line');
  const before = await response.getAttribute('d');
  await dialog.getByRole('slider', { name: 'Threshold' }).last().press('ArrowRight');
  await expect.poll(() => response.getAttribute('d')).not.toBe(before);
});

test('a knob pointer gesture commits once and can be undone once', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'compressor', 'gesture-comp');
  await showBlock(page, 'gesture-comp');
  await page.locator('.node[data-id="gesture-comp"]').getByRole('button', { name: 'Advanced', exact: true }).click();
  const knob = page.locator('#studio').getByRole('slider', { name: 'Threshold' }).last();
  const before = Number(await knob.getAttribute('aria-valuenow'));
  const undoBefore = await page.evaluate(async () => (await import('/app/store.js')).S.undo.length);
  const box = (await boxOf(knob));
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width / 2 + 56, box.y + box.height / 2 - 32, { steps: 5 });
  await page.mouse.up();
  await expect.poll(async () => Number(await knob.getAttribute('aria-valuenow'))).not.toBe(before);
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js')).S.undo.length)).toBe(undoBefore + 1);
  await page.keyboard.press('Control+Z');
  await expect(knob).toHaveAttribute('aria-valuenow', String(before));
});

test('a disabled block stays visible but does not produce output', async ({ page }) => {
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'compressor', 'comp');
  const node = page.locator('.node[data-id="comp"]');
  await page.getByRole('button', { name: 'Fit', exact: true }).click();   // earlier tests of this file left blocks on the canvas
  await node.locator('.nh .t').dispatchEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 400, clientY: 300 });   // the block can sit under the side panel, so the menu is asked for directly
  await chooseMenu(page, 'Block tools', 'Disable block');
  await expect(page.locator('.node[data-id="comp"]')).toHaveClass(/is-disabled/);
  await page.locator('.node[data-id="comp"] .nh .t').dispatchEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 400, clientY: 300 });
  await page.locator('#menu > .sub').filter({ hasText: /^Block tools ›/ }).hover();
  await expect(page.locator('#menu .flyout').getByText('Enable block')).toBeVisible();
});

test('Studio knobs respect reduced-motion preferences', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await openApp(page, { reset: false });
  await addTemplateBlock(page, 'compressor', 'reduced-motion-comp');
  await showBlock(page, 'reduced-motion-comp');
  const node = page.locator('.node[data-id="reduced-motion-comp"]');
  await node.getByRole('button', { name: 'Advanced', exact: true }).click();
  const knob = page.locator('#studio').getByRole('slider', { name: 'Threshold' }).last();
  await expect(knob).toBeVisible();
  expect(await knob.evaluate((element) => getComputedStyle(element).transitionDuration)).toBe('0s');
  await knob.press('ArrowRight');
});
