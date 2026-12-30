import { test, expect } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// The menu bar of the web Studio works like the one of Serendipity: by mouse, by the keyboard, and as one button on a narrow screen.
test.beforeEach(async ({ page }) => { await openApp(page); });

const bar = (page: import('@playwright/test').Page, menu: string) => page.locator(`#menubar [data-menu="${menu}"]`);

test('the menus stand in the order of Serendipity', async ({ page }) => {
  const names = await page.locator('#menubar .mb-item').allTextContents();
  expect(names).toEqual(['File', 'Edit', 'View', 'Play', 'Build', 'Project', 'Tools', 'Options', 'Assistance', 'Help']);
});

test('a click opens a menu, hovering another name switches, Esc closes and the focus comes back', async ({ page }) => {
  await bar(page, 'file').click();
  await expect(page.locator('#menu').getByRole('menuitem', { name: /^Save a copy/ })).toBeVisible();
  await bar(page, 'view').hover();
  await expect(page.locator('#menu').getByRole('menuitem', { name: /^Command palette/ })).toContainText('Ctrl+Shift+P');
  await page.keyboard.press('Escape');
  await expect(page.locator('#menu')).toBeHidden();
  await expect(bar(page, 'view')).toHaveAttribute('aria-expanded', 'false');
});

test('Alt with a letter opens a menu, a letter chooses a row and the arrows walk the bar', async ({ page }) => {
  await page.keyboard.press('Alt+v');
  await expect(bar(page, 'view')).toHaveAttribute('aria-expanded', 'true');
  await page.keyboard.press('ArrowRight');
  await expect(bar(page, 'play')).toHaveAttribute('aria-expanded', 'true');
  await page.keyboard.press('ArrowLeft');
  await expect(bar(page, 'view')).toHaveAttribute('aria-expanded', 'true');
  await page.keyboard.press('s');   // Source
  await expect(page.locator('#vs-source')).toHaveClass(/on/);
  await expect(page.locator('#menu')).toBeHidden();
});

test('a switch shows its state and a row that cannot be chosen says why', async ({ page }) => {
  await bar(page, 'view').click();
  const lights = page.locator('#menu').getByRole('menuitemcheckbox', { name: 'Play lights' });
  const was = await lights.getAttribute('aria-checked');
  await lights.click();
  await bar(page, 'view').click();
  await expect(lights).toHaveAttribute('aria-checked', was === 'true' ? 'false' : 'true');
  const back = page.locator('#menu').getByRole('menuitem', { name: /^Back/ });
  await expect(back).toHaveAttribute('aria-disabled', 'true');
  await expect(back).toHaveAttribute('title', /.+/);
});

test('View > Reset window layout brings a closed panel back', async ({ page }) => {
  await page.locator('#left-title .panel-close').click();
  await expect(page.locator('#left')).toBeHidden();
  await bar(page, 'view').click();
  await page.locator('#menu').getByRole('menuitem', { name: /^Reset window layout/ }).click();
  await expect(page.locator('#left')).toBeVisible();
});

test('on a narrow screen the menu bar is one button with all menus', async ({ page }) => {
  await page.setViewportSize({ width: 800, height: 700 });
  await expect(bar(page, 'file')).toBeHidden();
  await page.locator('#menubar .mb-all').click();
  for (const name of ['File', 'Edit', 'View', 'Help']) await expect(page.locator('#menu').getByRole('menuitem', { name: new RegExp(`^${name}`) })).toBeVisible();
});

test('a list of the server that comes late opens nothing after Escape, and fills an open menu', async ({ page }) => {
  let release = () => {};
  const held = new Promise<void>((resolve) => { release = resolve; });
  await page.route('**/api/projects**', async (route) => { await held; await route.continue(); });
  await bar(page, 'file').click();
  await expect(page.locator('#menu').getByRole('menuitem', { name: /^Save a copy/ })).toBeVisible();   // drawn at once
  await page.keyboard.press('Escape');
  await expect(page.locator('#menu')).toBeHidden();
  release();
  await page.waitForTimeout(500);
  await expect(page.locator('#menu')).toBeHidden();
});

test('one name of the bar takes Tab at every width, and an open menu keeps the keys from the board behind it', async ({ page }) => {
  const tabbable = () => page.evaluate(() => [...document.querySelectorAll<HTMLElement>('#menubar > [role="menuitem"]')]
    .filter((b) => b.tabIndex === 0 && b.offsetParent !== null).length);
  expect(await tabbable()).toBe(1);
  await page.setViewportSize({ width: 800, height: 700 });
  await expect.poll(tabbable).toBe(1);
  await page.setViewportSize({ width: 1400, height: 900 });
  await expect.poll(tabbable).toBe(1);
  await page.evaluate(() => { const w = window as unknown as { heard: string[] }; w.heard = []; addEventListener('keydown', (e) => w.heard.push(e.key)); });
  await bar(page, 'edit').click();
  await page.keyboard.press('Delete');
  await page.keyboard.press('z');
  await page.keyboard.press('Control+z');
  expect(await page.evaluate(() => (window as unknown as { heard: string[] }).heard.filter((k) => k !== 'Control'))).toEqual([]);
});

test('Play > Record knob moves and the box of the keyboard dock show the same state', async ({ page }) => {
  await page.locator('#btn-keys').click();
  await page.locator('#keys-dock').getByRole('button', { name: 'Maximize the keyboard' }).click();
  const box = page.locator('#keys-dock').getByLabel('Record knob moves');
  const was = await box.isChecked();
  await bar(page, 'play').click();
  await page.locator('#menu').getByRole('menuitemcheckbox', { name: 'Record knob moves' }).click();
  await expect(box).toBeChecked({ checked: !was });
});

test('a row whose button is not on the page says so', async ({ page }) => {
  await page.evaluate(() => document.getElementById('z-lights')!.remove());
  await bar(page, 'view').click();
  await page.locator('#menu').getByRole('menuitemcheckbox', { name: 'Play lights' }).click();
  await expect(page.locator('#toast')).toContainText('not on the page');
});

// the list of recent projects, held back until the test lets it go
const heldList = async (page: import('@playwright/test').Page, fail: boolean) => {
  let release = () => {};
  const held = new Promise<void>((resolve) => { release = resolve; });
  await page.route('**/api/projects', async (route) => {
    await held;
    if (fail) await route.fulfill({ status: 500, contentType: 'application/json', body: '{"error":"no"}' });
    // a list of its own: what this machine opened before is not the test's to know
    else await route.fulfill({ contentType: 'application/json', body: JSON.stringify({ projects: [{ name: 'Held song', path: '/held', current: false, reachable: true }] }) });
  });
  return () => release();
};
const recentRow = (page: import('@playwright/test').Page) => page.locator('#menu').getByRole('menuitem', { name: /^Open recent/ });

for (const fail of [false, true]) {
  test(`an open list shows Loading, then ${fail ? 'a row that says it failed' : 'its answer'}, and the arrows go on`, async ({ page }) => {
    const release = await heldList(page, fail);
    await bar(page, 'file').click();
    await recentRow(page).focus();
    await page.keyboard.press('ArrowRight');
    await expect(page.locator('#menu').getByRole('menuitem', { name: 'Loading…' })).toBeVisible();
    release();
    await recentRow(page).focus();
    await page.keyboard.press('ArrowRight');
    await expect(page.locator('#menu').getByRole('menuitem', { name: fail ? 'The list could not be read' : /^Held song/ })).toBeVisible();
    await page.keyboard.press('ArrowLeft');
    await recentRow(page).press('ArrowLeft');
    await expect(bar(page, 'help')).toHaveAttribute('aria-expanded', 'true');   // left of File is the last menu
  });
}

test('a press outside before the list is there leaves the menu closed', async ({ page }) => {
  const release = await heldList(page, false);
  await bar(page, 'file').click();
  await expect(recentRow(page)).toBeVisible();
  await page.mouse.click(700, 500);
  await expect(page.locator('#menu')).toBeHidden();
  release();
  await page.waitForTimeout(500);
  await expect(page.locator('#menu')).toBeHidden();
});

for (const theme of ['metal', 'neon', 'dark']) {
  test(`the name under the mouse and the open menu stand out from the bar in ${theme}`, async ({ page }) => {
    await page.evaluate((t) => localStorage.setItem('ample.theme', t), theme);
    await page.reload();
    await page.waitForSelector('body[data-ready="1"]');
    // the mean colour of the left edge of a name (beside its letters), as it is on the screen
    const colour = async (at: import('@playwright/test').Locator) => {
      const box = (await at.boundingBox())!;
      const shot = await page.screenshot({ clip: { x: box.x + 3, y: box.y + 4, width: 3, height: box.height - 8 }, animations: 'disabled' });
      return page.evaluate(async (data) => {
        const image = await createImageBitmap(await (await fetch(`data:image/png;base64,${data}`)).blob());
        const canvas = new OffscreenCanvas(image.width, image.height), pen = canvas.getContext('2d')!;
        pen.drawImage(image, 0, 0);
        const all = pen.getImageData(0, 0, image.width, image.height).data;
        return [0, 1, 2].map((c) => all.filter((_, i) => i % 4 === c).reduce((sum, v) => sum + v, 0) / (all.length / 4));
      }, shot.toString('base64'));
    };
    const far = (a: number[], b: number[]) => Math.hypot(...a.map((v, i) => v - b[i]));
    const name = bar(page, 'assistance');
    await page.mouse.move(700, 500);
    const rest = await colour(name);
    await name.hover();
    const hover = await colour(name);
    expect(far(rest, hover), 'the name under the mouse').toBeGreaterThan(60);
    await name.click();
    const row = page.locator('#menu [role^="menuitem"]').first();
    const still = await colour(row);
    await row.hover();
    expect(far(rest, await colour(name)), 'the open menu, with the mouse in it').toBeGreaterThan(60);
    expect(far(hover, await colour(name)), 'open is not the same as under the mouse').toBeGreaterThan(20);
    expect(far(still, await colour(row)), 'the row under the mouse').toBeGreaterThan(45);
  });
}

test('all names of a list start on one line, also beside rows that can be on', async ({ page }) => {
  for (const menu of ['view', 'play', 'assistance']) {
    await bar(page, menu).click();
    const starts = await page.locator('#menu').evaluate((list) => [...list.children].filter((row) => row.matches('.menu-item-with-icon')).map((row) => {
      const words = document.createTreeWalker(row, NodeFilter.SHOW_TEXT, (text) => (text.nodeValue ? NodeFilter.FILTER_ACCEPT : NodeFilter.FILTER_SKIP));
      const range = document.createRange();
      range.selectNodeContents(words.nextNode()!);
      return Math.round(range.getBoundingClientRect().left);
    }));
    expect(new Set(starts).size, `${menu}: ${starts}`).toBe(1);
    const ticks = await page.locator('#menu [role="menuitemcheckbox"][aria-checked="true"]').evaluateAll((rows) => rows.map((row) => getComputedStyle(row, '::before').content));
    expect(ticks.every((tick) => tick.includes('✓')), `${menu}: ${ticks}`).toBe(true);
    if (menu !== 'assistance') expect(ticks.length, menu).toBeGreaterThan(0);
    await page.keyboard.press('Escape');
  }
});

test('a list beside a row folds when the mouse goes on to another row', async ({ page }) => {
  await bar(page, 'play').click();
  const mode = page.locator('#menu > .sub').first();
  await mode.hover();
  await expect(mode.locator('.flyout')).toBeVisible();
  await page.locator('#menu').getByRole('menuitem', { name: /^Stop/ }).hover();
  await expect(mode.locator('.flyout')).toBeHidden();
  await expect(mode).toHaveAttribute('aria-expanded', 'false');
});

for (const [menu, inside, row] of [['file', '', /^Go to file/], ['file', 'Import', /^Tracker module/], ['file', 'Import', /^Shared song/]] as const) {
  test(`${menu} > ${inside ? `${inside} > ` : ''}${row.source.slice(1)} opens the list of project files`, async ({ page }) => {
    await bar(page, menu).click();
    if (inside) await page.locator('#menu > .sub', { hasText: inside }).hover();
    await page.locator('#menu').getByRole('menuitem', { name: row }).click();
    await expect(page.getByRole('dialog').filter({ visible: true })).toHaveCount(1);
    await expect(page.locator('#toast')).not.toContainText('is not a function');
  });
}

test('a command without a place on the screen says what it did', async ({ page }) => {
  for (const [row, said] of [[/^All notes off/, 'All notes are off.'], [/^Record knob moves/, 'Record knob moves: ']] as const) {
    await bar(page, 'play').click();
    await page.locator('#menu').getByRole('menuitem', { name: row }).or(page.locator('#menu').getByRole('menuitemcheckbox', { name: row })).click();
    await expect(page.locator('#toast')).toContainText(said);
  }
});
