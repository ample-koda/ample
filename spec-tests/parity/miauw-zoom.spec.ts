import { test, expect } from '@playwright/test';
import { freshServer, node, openApp } from '../../web/tests/support';

// The web cat (miauw): its panel with the cat, the pad and the pages, the linked cat on the board; and the Board zoom settings (20 % to 200 % by default).
const SONG = `composition "demo" { ample 1  tempo 120  master-seed 1 }
midi-clip line at 1 for 2 {
  bars 2
  notes 1:0:2:72:100 1:2:2:69:100 2:0:4:72:100
}
miauw cat {
  voice Milo
  from line.notes -> notes
}
master master {
  from cat.audio -> audio
}
`;
freshServer({ song: SONG });
const shots = process.env.AMPLE_SHOT_DIR;

test('the cat block has its panel and its linked cat, and Board zoom holds 20 % to 200 %', async ({ page }) => {
  await openApp(page, { reset: false });
  await page.waitForSelector('body[data-ready="1"]');
  await expect(node(page, 'cat').locator('.studio-cat-node')).toBeVisible();
  await node(page, 'cat').locator('.studio-cat-node').click();
  if (shots) await page.screenshot({ path: `${shots}/web-cat-board.png` });

  await node(page, 'cat').getByRole('button', { name: 'Advanced', exact: true }).evaluate((b: HTMLElement) => b.click());
  await expect(page.locator('#studio[open] .studio-miauw-panel .miauw-canvas')).toBeVisible();
  await expect(page.locator('#studio[open] .miauw-pad')).toBeVisible();
  await expect(page.locator('#studio[open] .miauw-tabs [role="tab"]')).toHaveCount(3);
  if (shots) await page.locator('#studio[open]').screenshot({ path: `${shots}/web-cat-panel.png` });
  await page.keyboard.press('Escape');

  await page.locator('#btn-help').click();
  await page.getByRole('menuitem', { name: 'Board zoom…' }).click();
  const dialog = page.locator('#board-zoom-dialog');
  await expect(dialog).toBeVisible();
  await expect(dialog.getByText('Board zoom out to (%)')).toBeVisible();
  await expect(dialog.locator('input').first()).toHaveValue('20');
  await expect(dialog.locator('input').nth(1)).toHaveValue('200');
  if (shots) await dialog.screenshot({ path: `${shots}/web-board-zoom.png` });
});
