// A setting without a value and without a default (curve-calls, #3209): the fields show nothing chosen, never the word null, and never write it.
import { expect, Page, test } from '@playwright/test';
import { addTemplateBlock, api, freshServer, node, openApp } from '../../web/tests/support';

freshServer();
const LEGACY = 'ample-legacy-v0.3.0';
const song = async () => (await api('/api/doc?path=song.amplet')).text as string;

async function start(page: Page, type: string, name: string) {
  await page.setViewportSize({ width: 1500, height: 950 });
  await openApp(page, { reset: false });
  await addTemplateBlock(page, type, name);
}

/** The word can be chosen and taken away again; what is not set is an empty choice. */
async function chooseAndClear(select: ReturnType<Page['locator']>) {
  await expect(select).toHaveValue('');
  expect(await select.locator('option').allTextContents()).toEqual(['(not set)', LEGACY]);
  await select.selectOption(LEGACY);
  await expect.poll(song).toContain(`curve-calls ${LEGACY}`);
  await expect(select).toHaveValue(LEGACY);
  await select.selectOption('');
  await expect.poll(song).not.toContain('curve-calls');
  await expect(select).toHaveValue('');
  expect(await song()).not.toMatch(/\bnull\b/);
}

for (const type of ['synth', 'delay']) {
  test(`the properties of a ${type} show Curve calls as not set`, async ({ page }) => {
    await start(page, type, `u-${type}`);
    await node(page, `u-${type}`).click();
    const panel = page.locator('#props');
    await expect(panel).toContainText('Curve calls');
    await expect(panel).not.toContainText('null');
    await chooseAndClear(panel.locator(`select:has(option[value="${LEGACY}"]):not(:has(option[value=follow]))`));
  });
}

test('the window of a synth shows Curve calls as not set', async ({ page }) => {
  await start(page, 'synth', 'w-synth');
  await node(page, 'w-synth').click();
  await page.locator('#props .studio-advanced-props').click();
  const panel = page.locator('dialog[open]');
  await expect(panel).toBeVisible();
  const more = panel.locator('.studio-group-more');
  if (await more.getAttribute('aria-expanded') === 'false') await more.click();
  await chooseAndClear(panel.getByLabel('Curve calls', { exact: true }));
});

test('no kind of field shows or writes null for a value that is not there', async ({ page }) => {
  await openApp(page, { reset: false });
  const shown = await page.evaluate(async () => {
    const { fieldFor } = await import('/app/fields.js' as string);
    const kinds = ['choice', 'combo', 'number', 'seed', 'file', 'sampleset', 'engine', 'voicemap'];
    return kinds.flatMap((kind) => [null, undefined].map((value) => {
      const field = fieldFor('x', { kind, options: ['a', 'b'] }, value, { disabled: false, title: '', params: {}, save: () => {} }) as HTMLElement | null;
      const boxes = field ? [field, ...field.querySelectorAll('input,select')] as HTMLInputElement[] : [];
      return `${kind}: ${field?.textContent ?? ''} ${boxes.map((box) => box.value ?? '').join(' ')}`;
    }));
  });
  expect(shown.filter((text) => /null|undefined/.test(text))).toEqual([]);
});
