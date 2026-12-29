import { expect, Page, test } from '@playwright/test';
import { bottomTab, chooseMenu, dialog, freshServer } from '../../web/tests/support';
import { songText, startSong } from './tracker-support';

// The tempo lane, the meter flags and the tempo box of the web Studio (T-21 to T-25): every change is one edit of the text and one Undo, and the bars
// of the rulers are as wide as their meter.
freshServer({ song: 'composition "empty" { ample 4  tempo 120  master-seed 1 }\n' });

const SONG = [
  'composition "changes" { ample 4  tempo 120  tempo 90 at 5  meter 3/4 at 9  master-seed 1 }', '',   // one line: the language takes no other
  'midi-clip line at 1 for 24 {', '  notes "1:0:4:69:100"', '}', '',
  'synth tone at 1 for 24 {', '  from line.notes -> notes', '}', '', 'master out {', '  from tone.audio -> audio', '}', '',
].join('\n');

const lane = (page: Page) => page.locator('#tempo-lane');
const chip = (page: Page, kind: string, bar: number) => page.locator(`#tempo-lane-${kind}-${bar}`);
const undo = async (page: Page) => { await page.locator('#cv').focus(); await page.keyboard.press('Control+z'); };
const barLeft = (page: Page, view: string, bar: number) => page.evaluate(([where, at]) => {
  const span = document.querySelector(`${where} :is(.ruler, .pl-ruler) > [data-bar="${at}"]`) as HTMLElement;
  return Number.parseFloat(span.style.left);
}, [view, bar] as const);

async function start(page: Page) {
  await startSong(page, SONG);
  await bottomTab(page, 'arr');
  await expect(chip(page, 'tempo', 5)).toBeVisible();
}

test('T-21 a tempo is added in the lane on the line of the song, and one Undo takes it away', async ({ page }) => {
  await start(page);
  await page.locator('#tempo-lane-add').click();
  await chooseMenu(page, 'Tempo from bar 1...');
  await dialog(page, 'Add', ['140', '17', '4']);
  await expect.poll(songText).toMatch(/^composition .* tempo 140 at 17 over 4 .*\}$/m);
  await expect(chip(page, 'tempo', 17)).toHaveText('140');
  await undo(page);
  await expect.poll(songText).toBe(SONG);
  await expect(chip(page, 'tempo', 17)).toHaveCount(0);
});

test('T-21 a chip is dragged to another bar, moved by the arrow keys and deleted, each with one Undo', async ({ page }) => {
  await start(page);
  const from = await barLeft(page, '#b-arr', 5), to = await barLeft(page, '#b-arr', 9), box = (await chip(page, 'tempo', 5).boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width / 2 + (to - from) / 2, box.y + box.height / 2);
  await page.mouse.move(box.x + box.width / 2 + to - from, box.y + box.height / 2);
  await page.mouse.up();
  await expect.poll(songText).toBe(SONG.replace('tempo 90 at 5', 'tempo 90 at 9'));
  await expect(page.locator('#dlg')).toHaveJSProperty('open', false);   // the click that ends a drag opens nothing
  await undo(page);
  await expect.poll(songText).toBe(SONG);
  await chip(page, 'tempo', 5).focus();
  await page.keyboard.press('ArrowRight');
  await expect.poll(songText).toBe(SONG.replace('tempo 90 at 5', 'tempo 90 at 6'));
  await expect(chip(page, 'tempo', 6)).toBeFocused();
  await page.keyboard.press('Delete');
  await expect.poll(songText).not.toMatch(/tempo 90/);
  await expect(chip(page, 'tempo', 6)).toHaveCount(0);
  await undo(page);
  await expect.poll(songText).toBe(SONG.replace('tempo 90 at 5', 'tempo 90 at 6'));
});

test('T-21 a tempo the song cannot have is refused with the reason and the song stays', async ({ page }) => {
  await start(page);
  await chip(page, 'tempo', 5).click();
  await dialog(page, 'Change', ['900']);
  await expect(page.locator('#toast')).toContainText('The tempo must be between');
  expect(await songText()).toBe(SONG);
});

test('T-22 the tempo box changes the tempo in force at the chosen bar and says which @quarantine', async ({ page }) => {
  await start(page);
  const box = page.locator('#tempo-box');
  await expect(box).toHaveAttribute('data-entry', 'start');
  await page.evaluate(async () => {
    const [store, box] = await Promise.all([import('/app/store.js' as string), import('/app/tempo-lane.js' as string)]);
    store.S.range = { firstBar: 20, bars: 1 };
    box.updateTempoBox(null);
  });
  await expect(box).toHaveAttribute('data-bar', '20');
  const input = box.locator('input[type="number"]');
  await expect(input).toHaveAttribute('title', /this changes "tempo 90 at 5"/);
  await expect(input).toHaveValue('90');
  await input.fill('95');
  await input.press('Enter');
  await expect.poll(songText).toBe(SONG.replace('tempo 90 at 5', 'tempo 95 at 5'));
  await undo(page);
  await expect.poll(songText).toBe(SONG);
});

test('T-23 a meter flag gives the bars after it another width, in the arrangement and in the playlist', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.playlist.on', '1'));   // the tab is there only while its setting is on
  await start(page);
  await page.locator('#tempo-lane-add').click();
  await chooseMenu(page, 'Meter from bar 1...');
  await dialog(page, 'Add', ['2/4', '13']);
  await expect.poll(songText).toMatch(/^composition .* meter 2\/4 at 13 .*\}$/m);
  await expect(chip(page, 'meter', 13)).toHaveText('2/4');
  for (const [tab, view] of [['arr', '#b-arr'], ['playlist', '#b-playlist']]) {
    await bottomTab(page, tab);
    // T-24: every ruler puts the line of a bar where the quarter notes before it end: 8 bars of 4, 4 of 3, then bars of 2
    await expect.poll(() => barLeft(page, view, 13).catch(() => -1)).toBeGreaterThan(0);
    const [first, ninth, thirteenth] = [await barLeft(page, view, 1), await barLeft(page, view, 9), await barLeft(page, view, 13)];
    expect((thirteenth - ninth) / (ninth - first)).toBeCloseTo(12 / 32, 2);
  }
});

test('T-25 the play cursor and the tempo box follow the bars over a change', async ({ page }) => {
  await start(page);
  await page.evaluate(async () => { await (await import('/app/store.js' as string)).build(); });
  await expect.poll(() => page.evaluate(() => Object.keys((window as any).AMPLE_STATE.build?.takes ?? {}).length), { timeout: 30_000 }).toBeGreaterThan(1);
  // bars 1 to 4 take 2 seconds each; from bar 5 a bar of four beats at 90 takes 8/3: bar 6 starts at 8 + 8/3
  const seen = await page.evaluate(async () => {
    const [arrangement, store] = await Promise.all([import('/app/arrangement.js' as string), import('/app/store.js' as string)]);
    const take = store.S.build.takes.out;
    arrangement.updateTransport({ take, time: 8 + 8 / 3 + 0.001, duration: 60, playing: true, loading: false });
    const head = document.querySelector('#tp-head') as HTMLElement, line = document.querySelector('#b-arr .ruler [data-bar="6"]') as HTMLElement | null;
    const fifth = document.querySelector('#b-arr .ruler [data-bar="5"]') as HTMLElement, first = document.querySelector('#b-arr .ruler [data-bar="1"]') as HTMLElement;
    const at = (element: HTMLElement) => Number.parseFloat(element.style.left), bar = (at(fifth) - at(first)) / 4;
    return {
      head: Number.parseFloat(/translateX\(([-\d.]+)px/.exec(head.style.transform)![1]), sixth: line ? at(line) : at(fifth) + bar,
      bar: (document.querySelector('#tempo-box') as HTMLElement).dataset.bar,
    };
  });
  expect(Math.abs(seen.head - seen.sixth)).toBeLessThan(1);
  expect(seen.bar).toBe('6');
});
