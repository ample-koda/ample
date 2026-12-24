// Makes the screenshots of the guide (guide/img/*.png) from a real AMPLE on a clean project with a small song. Run it with:  npm run guide:shots
// A screenshot is described here, once: which song, what to click, what to mark with numbers. When the program looks different, run it again and rebuild the guide.
import { test } from '@playwright/test';
import { srcText } from '../../web/tests/support';
import { annotate, boxOf, built, fit, open, shot, sourceAt, unmark } from './lib';

test.use({ viewport: { width: 1500, height: 900 }, deviceScaleFactor: 1 });
test.setTimeout(120000);

const SONG = `composition "my first song" { ample 4  tempo 100  master-seed 7 }

midi-clip chords {
  chords Am F C G
  bars 8
}
drums beat at 1 for 8 {
}
bass bass at 1 for 8 {
  from chords.notes -> notes
}
mixer mix {
  from beat.audio -> audio1
  from bass.audio -> audio2
}
master master {
  from mix.audio -> audio
}
`;

const BROKEN = `${SONG}
sequencer sq at 1 for 4 {
}
`;

test('welcome, first song, bars', async ({ page }) => {
  const server = await open(page, SONG);
  try {
    await fit(page);
    await annotate(page, [{ selector: 'header', n: 1 }, { selector: '#left', n: 2 }, { selector: '#cv', n: 3 }, { selector: '#right', n: 4 }, { selector: '#bottom', n: 5 }]);
    await shot(page, 'welcome-window');
    await unmark(page);
    await shot(page, 'first-song-before', await boxOf(page, '#cv'));
    await built(page);
    await fit(page);
    await shot(page, 'first-song-after', await boxOf(page, '#cv'));
    await page.waitForTimeout(600);   // the Arrangement is the tab that is open (a click on it folds the panel)
    await shot(page, 'bars-timeline', await boxOf(page, '#bottom'));
    await page.locator('#cv').click({ position: { x: 5, y: 5 } }).catch(() => {});
    await page.getByRole('button', { name: 'Source', exact: true }).first().click();
    await page.waitForTimeout(800);
    await shot(page, 'bars-source', await boxOf(page, '#se'));
  } finally { await server.stop(); }
});

test('the header and a failed build', async ({ page }) => {
  const server = await open(page, BROKEN);
  try {
    await fit(page);
    await page.click('#btn-build');
    await page.waitForSelector('#b-failed:visible');
    await page.waitForTimeout(600);
    await annotate(page, [
      { selector: '#btn-build', n: 1 }, { selector: '#bprog', n: 2 }, { selector: '#btn-preview', n: 3 },
      { selector: '#btn-stop', n: 4 }, { selector: '#tb-repeat', n: 5 }, { selector: '#b-failed', n: 6, right: true },
    ]);
    await shot(page, 'transport-header', await boxOf(page, 'header'));
    await unmark(page);
    await page.click('#b-failed');
    await page.waitForTimeout(500);
    await shot(page, 'build-failed-log', await boxOf(page, '#bottom'));
    await page.setViewportSize({ width: 1500, height: 1150 });   // room for the card of the error
    await page.locator('#blog .logerr').last().click();
    await page.waitForTimeout(700);
    const lines = (await srcText(page)).split('\n');
    const at = lines.findIndex((l) => l.startsWith('sequencer sq'));
    await sourceAt(page, at - 5);
    const box = await boxOf(page, '#se-cm');
    const wrong = (await page.locator('#se-cm .cm-line', { hasText: 'sequencer sq' }).first().boundingBox())!;
    await page.mouse.move(wrong.x + 40, wrong.y + wrong.height / 2);
    await page.waitForTimeout(700);
    await shot(page, 'build-failed-code', { x: box.x, y: Math.max(box.y, wrong.y - 100), width: 900, height: Math.min(420, box.y + box.height - Math.max(box.y, wrong.y - 100)) });
  } finally { await server.stop(); }
});

test('versions', async ({ page }) => {
  const server = await open(page, SONG);
  try {
    await built(page);
    await page.locator('#btabs button[data-t="hist"]').click();
    await page.waitForTimeout(700);
    await annotate(page, [{ selector: '#btn-promote', n: 1 }, { selector: '#btn-fork', n: 2 }]);
    await shot(page, 'versions-history', await boxOf(page, '#bottom'));
    await unmark(page);
  } finally { await server.stop(); }
});
