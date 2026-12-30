import { expect, test, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// On a phone a view command goes where the button of the bar or rail goes: one view at a time, its button lit, Back goes to the view before, and a panel
// that lay over the work is gone when a view opens. Run with --project=phone.
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

const TALL = { width: 390, height: 844 }, LOW = { width: 844, height: 390 }, TABLET = { width: 820, height: 1180 };
const lit = (page: Page) => page.locator('#phone-nav [aria-current="page"]');
const part = (page: Page, name: string) => page.locator(`#nectar-${name}-part`);
const run = (page: Page, id: string) => page.evaluate(async (c) => { await (await import('/app/keymap.js')).runCommand(c); }, id);
const workflow = (page: Page, id: string) => page.evaluate(async (w) => (await import('/app/workflow.js')).chooseWorkflow(w), id);
const touch = (page: Page) => page.locator('#phone-nav [data-place="playlist"]').tap();

async function menu(page: Page, item: RegExp) {
  await page.locator('#btn-more').tap();
  await page.locator('#more-popup').getByRole('menuitem', { name: 'File…' }).tap();
  await page.locator('#menu').getByRole('menuitem', { name: /^View/ }).first().tap();
  await page.locator('#menu').getByRole('menuitem', { name: item }).last().tap();
}

const VIEWS = [
  { command: 'view.sequencer', key: 'F6', row: /^Channel rack/, place: 'rack' },
  { command: 'view.playlist', key: 'F5', row: /^Playlist/, place: 'playlist' },
  { command: 'view.mixer', key: 'F9', row: /^Mixer/, place: 'mixer' },
];

for (const flow of ['ample', 'nectar']) {
  for (const [way, size] of [['portrait', TALL], ['landscape', LOW]] as const) {
    test(`a view command goes to the place of its button (${flow}, ${way})`, async ({ page }) => {
      await page.setViewportSize(size);
      await workflow(page, flow);
      await touch(page);
      for (const how of ['command', 'key', 'menu']) {
        for (const view of VIEWS) {
          if (how === 'command') await run(page, view.command);
          else if (how === 'key') await page.keyboard.press(view.key);
          else await menu(page, view.row);
          await expect(part(page, view.place), `${how} ${view.place}`).toBeVisible();
          await expect(lit(page)).toHaveAttribute('data-place', view.place);
          await expect(page.locator('#rack-window')).toHaveCount(0);
          for (const other of VIEWS) if (other !== view) await expect(part(page, other.place)).toBeHidden();
        }
      }
    });
  }
}

test('a mixer block opens the Mixer of the bar, not a sheet', async ({ page }) => {
  await page.evaluate(async () => {
    const { flat } = await import('/app/store.js'), { openBlockEditor } = await import('/app/open-block.js');
    await openBlockEditor(flat().nodes.find((n) => n.tpl === 'mixer')!.id);
  });
  await expect(part(page, 'mixer')).toBeVisible();
  await expect(lit(page)).toHaveAttribute('data-place', 'mixer');
});

test('Back goes to the view before', async ({ page }) => {
  await page.setViewportSize(LOW);
  await page.locator('#phone-nav [data-place="rack"]').tap();
  await page.locator('#phone-nav [data-place="mixer"]').tap();
  await run(page, 'view.playlist');
  await expect(lit(page)).toHaveAttribute('data-place', 'playlist');
  await page.goBack();
  await expect(lit(page)).toHaveAttribute('data-place', 'mixer');
  await expect(part(page, 'mixer')).toBeVisible();
  await page.goBack();
  await expect(lit(page)).toHaveAttribute('data-place', 'rack');
});

for (const [name, size] of [['landscape', LOW], ['tablet', TABLET]] as const) {
  test(`a panel over the work closes when a view opens (${name})`, async ({ page }) => {
    await page.setViewportSize(size);
    await page.evaluate(async () => {   // the roll opens for the chosen clip
      const { flat, select } = await import('/app/store.js');
      select(flat().nodes.find((n) => n.tpl === 'midi-clip')!.id);
    });
    for (const command of ['view.playlist', 'view.jam']) {
      await page.locator('#lip-left').tap();
      await expect(page.locator('#work.dr-L')).toHaveCount(1);
      await run(page, command);
      if (command === 'view.jam') await expect(page.locator('dialog.mls-panel[open]')).toBeVisible();
      await expect(page.locator('#work.dr-L'), command).toHaveCount(0);
    }
  });
}

for (const [name, size] of [['standing', { width: 768, height: 1024 }], ['lying', { width: 1024, height: 768 }]] as const) {
  for (const how of ['view.playlist', 'view.mixer', 'mixer tab', 'view.jam']) {
    test(`on a tablet the floating rack closes for ${how} (${name})`, async ({ page }) => {
      await page.setViewportSize(size);
      await page.evaluate(async () => {
        const { flat, select } = await import('/app/store.js');
        select(flat().nodes.find((n) => n.tpl === 'midi-clip')!.id);
        (await import('/app/rack.js')).toggleRackWindow();
      });
      await expect(page.locator('#rack-window')).toHaveCount(1);
      if (how === 'mixer tab') await page.locator('#btabs button[data-t="mixer"]').evaluate((b) => (b as HTMLElement).click());
      else await run(page, how);
      await expect(page.locator('#rack-window')).toHaveCount(0);
    });
  }
}
