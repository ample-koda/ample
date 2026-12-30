import { expect, test, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// Every window of the native Studio that a browser can have is reachable from the menus (B4): each row opens its window, view or panel.
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

async function choose(page: Page, path: string[]) {
  await page.locator('#menubar').getByRole('menuitem', { name: path[0], exact: true }).click();
  for (const name of path.slice(1)) await page.locator('#menu').getByRole('menuitem', { name: new RegExp(`^${name}`) }).last().click();
}

const WINDOWS: string[][] = [
  ['File', 'New song…'], ['File', 'New song from template…'], ['File', 'New project…'], ['File', 'Open project…'], ['File', 'Project chooser…'],
  ['File', 'Go to file…'], ['File', 'Save as…'], ['File', 'Save a copy…'], ['File', 'Import', 'Song from another program…'],
  ['File', 'Export', 'Song audio…'], ['File', 'Export', 'Shared song'],
  ['Edit', 'History of this file'], ['View', 'Command palette…'],
  ['Project', 'Project settings…'], ['Project', 'Project storage…'], ['Project', 'Backups…'], ['Project', 'New folder…'],
  ['Tools', 'Hum to notes…'], ['Tools', 'Separate audio and transcribe…'], ['Tools', 'Sound check…'], ['Tools', 'Analyse the master…'],
  ['Tools', 'Get sound packs…'], ['Tools', 'Choose a sample…'], ['Tools', 'Linked folders and bundles…'],
  ['Build', 'Clear the takes of this song…'],
  ['Options', 'Settings…'], ['Options', 'Keyboard shortcuts…'], ['Options', 'Audio setup…'],
  ['Assistance', 'Assistant permissions…'], ['Assistance', 'Doctor…'], ['Assistance', 'About'],
];

// what is no dialog: the views and panels these open in; a browser without a microphone answers Hum with a message
const ELSEWHERE: Record<string, string> = {
  'New project…': '#pm', 'Open project…': '#pm', 'Project chooser…': '#pm', 'Project settings…': '#pm', 'Project storage…': '#pm', 'Backups…': '#pm',
  'History of this file': '#b-hist.on', 'Command palette…': '#cmdk', 'Linked folders and bundles…': '#lb', 'Hum to notes…': '#toast:not(:empty), dialog[open]',
  'Clear the takes of this song…': '#toast:not(:empty), dialog[open]',
};

for (const path of WINDOWS) {
  test(`${path.join(' > ')} opens its window`, async ({ page }) => {
    await choose(page, path);
    await expect(page.locator(ELSEWHERE[path.at(-1)!] ?? 'dialog[open], #keysheet').filter({ visible: true }).first()).toBeVisible();
  });
}
