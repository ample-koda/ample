import * as fs from 'node:fs';
import * as path from 'node:path';
import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, node, openApp } from '../../web/tests/support';

// Step 9 of the web menus, the other three places of the sections: the strip of a drums block (a section of a pattern timeline), and the bands and markers of the Sequencer.
const wav = (n: number) => {
  const b = Buffer.alloc(44 + n * 2);
  b.write('RIFF', 0); b.writeInt32LE(36 + n * 2, 4); b.write('WAVEfmt ', 8); b.writeInt32LE(16, 16); b.writeInt16LE(1, 20); b.writeInt16LE(1, 22);
  b.writeInt32LE(44100, 24); b.writeInt32LE(88200, 28); b.writeInt16LE(2, 32); b.writeInt16LE(16, 34); b.write('data', 36); b.writeInt32LE(n * 2, 40);
  for (let i = 0; i < n; i++) b.writeInt16LE(Math.round(6000 * Math.exp(-i / 800) * Math.sin(i / 9)), 44 + i * 2);
  return b;
};
const SEQ = 'sequencer 1\nchannel kick drum sample=samples/kick.wav vol=-3\npattern verse bars=2\n  kick x...x...x...x...|x...x...x..xx...\n'
  + 'playlist\n  clip verse track=1 at=1 for=4\n  section Intro at=1 for=2\n  marker Drop at=3\n';
freshServer({
  song: 'composition "band" { ample 1  tempo 100  master-seed 3 }\ndrums kit at 1 for 4 {\n  kit samples/kit\n'
    + '  pattern kick:x...x...x...x... snare:....x.......x...\n}\nsequencer sq at 5 for 4 {\n  file sequences/a.seq\n}\n',
  files: { 'sequences/a.seq': SEQ },
  prepare: (_cli, folder) => {
    for (const v of ['kick', 'snare', 'hat']) {
      for (const dir of ['samples/kit', 'samples']) {
        const p = path.join(folder, dir, v + '.wav');
        fs.mkdirSync(path.dirname(p), { recursive: true });
        fs.writeFileSync(p, wav(2000));
      }
    }
  },
});

const menu = (page: Page) => page.locator('#menu');
// the name of each row: its own text (not its keys, not what is inside a submenu); a row of buttons is the names of its buttons
const rows = (page: Page) => menu(page).evaluate((m) => [...m.children]
  .filter((c) => c.getAttribute('role') === 'menuitem' || c.classList.contains('menu-iconrow'))
  .map((c) => (c.classList.contains('menu-iconrow')
  ? [...c.querySelectorAll('.menu-ibtn')].map((b) => b.getAttribute('aria-label')).join(' ')
  : ([...c.childNodes].find((n) => n.nodeType === 3)?.textContent ?? '').replace(/\s*›$/, '').trim())));
const unplanned = (page: Page) => menu(page).evaluate((m) => (m as HTMLElement).dataset.unplanned!.split(' | ').filter(Boolean).sort());
const param = async (name: string) => (await api('/api/doc?path=song.amplet')).blocks.find((b: { name: string }) => b.name === 'kit').parameters.find((p: { name: string }) => p.name === name)?.value;

test.beforeEach(async ({ page }) => { await api('/api/doc/save', { method: 'POST', body: { path: 'song.amplet' } }); await openApp(page, { reset: false }); });

test('a section of the strip of a drums block has the menu of the plan sections with Delete last, opens by key, and Delete takes it away', async ({ page }) => {
  await node(page, 'kit').locator('.nh .t').click();
  await page.locator('#seq-song .sectl-add').click();
  await page.locator('#menu').getByText('main', { exact: true }).click();
  await expect(page.locator('#seq-song .sectl-block')).toHaveCount(1);
  const block = page.locator('#seq-song .sectl-block').first();
  await block.click({ button: 'right' });
  await expect(menu(page)).toHaveAttribute('data-plan', 'sections');
  expect((await rows(page)).at(-1)).toBe('Delete');
  expect(await unplanned(page)).toEqual([]);
  await page.keyboard.press('Escape');
  await block.focus();
  await page.keyboard.press('Shift+F10');
  await expect(menu(page)).toHaveAttribute('data-plan', 'sections');
  await menu(page).getByText('Delete', { exact: true }).click();
  await expect(page.locator('#seq-song .sectl-block')).toHaveCount(0);
});

test('a band and a marker of the Sequencer have their menus: Rename and Delete, and Delete writes the file', async ({ page }) => {
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await node(page, 'sq').click({ position: { x: 20, y: 36 } });
  await page.locator('#open-sequencer').click();
  await expect(page.locator('#sq')).toBeVisible();
  const text = async () => (await api('/api/file?path=sequences/a.seq')).text as string;
  await page.locator('.sqmarker').first().click({ button: 'right' });
  await expect(menu(page)).toHaveAttribute('data-plan', 'marker');
  expect(await rows(page)).toEqual(['Rename…', 'Delete']);
  await page.keyboard.press('Escape');
  await page.locator('.sqsection').first().click({ button: 'right' });
  await expect(menu(page)).toHaveAttribute('data-plan', 'sections');
  expect(await rows(page)).toEqual(expect.arrayContaining(['Repeat this section', 'Rename…', 'Delete']));
  await page.keyboard.press('Escape');
  await page.locator('.sqmarker').first().click({ button: 'right' });
  await menu(page).getByText('Delete', { exact: true }).click();
  await page.locator('#sq-apply').click();
  await expect.poll(text).not.toContain('marker Drop');
});
