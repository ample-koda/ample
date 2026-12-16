import { test, expect, type Page } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';
import fs from 'node:fs';

// The tip of a block type in the Remix editor is a card: title, type and version, the category, the first sentence and the ports first;
// kept under the pointer it grows with the parameters (the ones the block writes marked) and the rest of the description.
freshServer();
const MDA_PIANO_PARAMS = JSON.parse(fs.readFileSync(new URL('../../spec/templates/mda-piano.json', import.meta.url), 'utf8')).parameters.length;

const SONG = [
  'composition "card" { ample 1  tempo 100  master-seed 1 }',
  '',
  'midi-clip c at 1 for 1 {',
  '  notes 1:0:1:60:100',
  '}',
  '',
  'mda-piano left at 1 for 1 {',
  '  decay 60 %',
  '  gain -3 dB',
  '  from c.notes -> notes',
  '}',
  '',
].join('\n');

async function pointOf(page: Page, needle: string) {
  return page.evaluate((text) => {
    const walker = document.createTreeWalker(document.querySelector('#lite-editor .cm-content')!, NodeFilter.SHOW_TEXT);
    for (let n = walker.nextNode(); n; n = walker.nextNode()) {
      const at = (n.textContent ?? '').indexOf(text);
      if (at < 0) continue;
      const range = document.createRange();
      range.setStart(n, at + 2);
      range.setEnd(n, at + 3);
      const r = range.getBoundingClientRect();
      return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
    }
    return null;
  }, needle);
}

test('the tip of a block type in Remix is a card that grows with the parameters', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG);
  await expect(content).toContainText('mda-piano left');
  const p = await pointOf(page, 'mda-piano');
  expect(p, 'the block type is in the editor').not.toBeNull();
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  await expect(tip.locator('.lbt-title')).toHaveText('mda Piano');
  await expect(tip.locator('.lbt-badge')).toHaveText('Instrument');
  await expect(tip.locator('.lbt-chip')).toHaveText(['notes · midi', 'audio']);
  await expect(tip.locator('.lbt-params'), 'the parameters come only when the card grows').toHaveCount(0);
  await expect(tip, 'no raw "Inputs:" text').not.toContainText('Inputs:');
  await page.screenshot({ path: test.info().outputPath('remix-block-card.png') });
  const box = (await tip.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + 12, { steps: 3 });
  await expect(tip.locator('.lbt-params')).toBeVisible();
  await expect(tip.locator('.lbt-set .lbt-pname')).toHaveText(['decay', 'gain']);
  await expect(tip.locator('.lbt-set .lbt-pvalue'), 'a written parameter shows the value of the block').toHaveText(['60 %', '-3 dB']);
  await expect(tip.locator('.lbt-rest')).toContainText('Needs notes');
  const shown = await tip.locator('.lbt-param').count();
  await tip.locator('.lbt-more').click();
  await expect(tip.locator('.lbt-more'), 'the button goes once the rest is shown').toHaveCount(0);
  // every parameter of the template (16 since the math word of #2697: the card was right, a fixed 15 here went stale)
  await expect(tip.locator('.lbt-param'), 'every parameter of the type is listed').toHaveCount(MDA_PIANO_PARAMS);
  expect(shown, 'the grown card showed only part of them first').toBeLessThan(MDA_PIANO_PARAMS);
  await expect(tip, 'the card stays open after the click').toBeVisible();
  await page.screenshot({ path: test.info().outputPath('remix-block-card-grown.png') });
});

test('a long notes line of a clip stays inside the card', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  const notes = Array.from({ length: 40 }, (_, i) => `1:${i % 4}:0.25:${60 + (i % 12)}:90`).join(' ');
  await page.keyboard.insertText(SONG.replace('  notes 1:0:1:60:100', '  notes ' + notes));
  await expect(content).toContainText('midi-clip c');
  const p = await pointOf(page, 'midi-clip');
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  const box = (await tip.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + 12, { steps: 3 });
  await expect(tip.locator('.lbt-badge'), 'a clip gives notes, it is no instrument').toHaveText('Notes');
  await expect(tip.locator('.lbt-params')).toBeVisible();
  const rows = await tip.evaluate((el) => {
    const r = el.getBoundingClientRect();
    return [...el.querySelectorAll('.lbt-param')].map((row) => {
      const name = row.querySelector('.lbt-pname') as HTMLElement, value = row.querySelector('.lbt-pvalue') as HTMLElement;
      const n = name.getBoundingClientRect(), v = value.getBoundingClientRect();
      return { name: name.textContent, inside: n.left >= r.left - 0.5 && v.right <= r.right + 0.5 && n.right <= v.left + 0.5, nameWhole: name.scrollWidth <= name.clientWidth + 1 };
    });
  });
  expect(rows.filter((row) => !row.inside).map((row) => row.name), 'every row stays inside the card, name before value').toEqual([]);
  expect(rows.filter((row) => !row.nameWhole).map((row) => row.name), 'no parameter name is cut').toEqual([]);
  await page.screenshot({ path: test.info().outputPath('remix-clip-card.png') });
});

test('the inputs of a mixer are one chip and its tip has no Studio instructions', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG + ['mixer mix {', '  from left.audio -> audio1', '}', '', 'master out {', '  from mix.audio -> audio', '}', ''].join('\n'));
  await expect(content).toContainText('mixer mix');
  const p = await pointOf(page, 'mixer');
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  await expect(tip.locator('.lbt-chip')).toHaveText(['audio1–16', 'audio']);
  const box = (await tip.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + 12, { steps: 3 });
  await expect(tip.locator('.lbt-params')).toBeVisible();
  await expect(tip, 'no instruction for the Studio').not.toContainText('grip');
  await page.screenshot({ path: test.info().outputPath('remix-mixer-card.png') });
});

test('the tip of modal is a card with its notes input and its three audio inputs', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG + ['modal bell at 1 for 1 {', '  model string', '  from c.notes -> notes', '}', ''].join('\n'));
  await expect(content).toContainText('modal bell');
  const p = await pointOf(page, 'modal');
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  await expect(tip.locator('.lbt-title')).toHaveText('Modal');
  await expect(tip.locator('.lbt-badge')).toHaveText('Instrument');
  await expect(tip.locator('.lbt-chip')).toHaveText(['notes · midi', 'blow-in · audio', 'strike-in · audio', 'fm-in · audio', 'audio']);
});

test('the mda ePiano has a card in Remix with its preset and what the block writes', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG.replace('mda-piano left at 1 for 1 {\n  decay 60 %', 'mda-epiano left at 1 for 1 {\n  preset tremolo'));
  await expect(content).toContainText('mda-epiano left');
  const p = await pointOf(page, 'mda-epiano');
  expect(p, 'the block type is in the editor').not.toBeNull();
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  await expect(tip.locator('.lbt-title')).toHaveText('mda ePiano');
  await expect(tip.locator('.lbt-badge')).toHaveText('Instrument');
  await expect(tip.locator('.lbt-chip')).toHaveText(['notes · midi', 'audio']);
  const box = (await tip.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + 12, { steps: 3 });
  await expect(tip.locator('.lbt-set .lbt-pname')).toHaveText(['preset', 'gain']);
  await expect(tip.locator('.lbt-set .lbt-pvalue')).toHaveText(['tremolo', '-3 dB']);
});

test('the mda DX10 has a card in Remix with its preset and what the block writes', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG.replace('mda-piano left at 1 for 1 {\n  decay 60 %', 'mda-dx10 left at 1 for 1 {\n  preset e-bass'));
  await expect(content).toContainText('mda-dx10 left');
  const p = await pointOf(page, 'mda-dx10');
  expect(p, 'the block type is in the editor').not.toBeNull();
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  await expect(tip.locator('.lbt-title')).toHaveText('mda DX10');
  await expect(tip.locator('.lbt-badge')).toHaveText('Instrument');
  await expect(tip.locator('.lbt-chip')).toHaveText(['notes · midi', 'audio']);
  const box = (await tip.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + 12, { steps: 3 });
  await expect(tip.locator('.lbt-set .lbt-pname')).toHaveText(['preset', 'gain']);
  await expect(tip.locator('.lbt-set .lbt-pvalue')).toHaveText(['e-bass', '-3 dB']);
});

test('the mda Leslie has a card in Remix with its speed and what the block writes', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG + '\nmda-leslie cabinet at 1 for 1 {\n  speed slow\n  hi-depth 80 %\n  from left.audio -> audio\n}\n');
  await expect(content).toContainText('mda-leslie cabinet');
  const p = await pointOf(page, 'mda-leslie');
  expect(p, 'the block type is in the editor').not.toBeNull();
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  await expect(tip.locator('.lbt-title')).toHaveText('mda Leslie');
  await expect(tip.locator('.lbt-badge')).toHaveText('Effect');
  await expect(tip.locator('.lbt-chip')).toHaveText(['audio', 'audio']);
  const box = (await tip.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + 12, { steps: 3 });
  await expect(tip.locator('.lbt-set .lbt-pname')).toHaveText(['speed', 'hi-depth']);
  await expect(tip.locator('.lbt-set .lbt-pvalue')).toHaveText(['slow', '80 %']);
});

test('the mda Loudness has a card in Remix with its speed and what the block writes', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG + '\nmda-loudness contour at 1 for 1 {\n  loudness 20 dB\n  link on\n  from left.audio -> audio\n}\n');
  await expect(content).toContainText('mda-loudness contour');
  const p = await pointOf(page, 'mda-loudness');
  expect(p, 'the block type is in the editor').not.toBeNull();
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  await expect(tip.locator('.lbt-title')).toHaveText('mda Loudness');
  await expect(tip.locator('.lbt-badge')).toHaveText('Effect');
  await expect(tip.locator('.lbt-chip')).toHaveText(['audio', 'audio']);
  const box = (await tip.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + 12, { steps: 3 });
  await expect(tip.locator('.lbt-set .lbt-pname')).toHaveText(['loudness', 'link']);
  await expect(tip.locator('.lbt-set .lbt-pvalue')).toHaveText(['20 dB', 'on']);
});

test('marbles has a card in Remix that gives notes, with what the block writes', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG + '\nmarbles drift at 1 for 1 {\n  model clusters\n  deja-vu 50\n  from c.notes -> notes\n}\n');
  await expect(content).toContainText('marbles drift');
  const p = await pointOf(page, 'marbles');
  expect(p, 'the block type is in the editor').not.toBeNull();
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  await expect(tip.locator('.lbt-title')).toHaveText('Marbles');
  await expect(tip.locator('.lbt-badge'), 'it gives notes and no sound').toHaveText('Notes');
  await expect(tip.locator('.lbt-chip')).toHaveText(['notes · midi', 'notes · midi']);
  const box = (await tip.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + 12, { steps: 3 });
  await expect(tip.locator('.lbt-set .lbt-pname')).toHaveText(['model', 'deja-vu']);
  await expect(tip.locator('.lbt-set .lbt-pvalue')).toHaveText(['clusters', '50']);
});

test('the mda SubSynth has a card in Remix with its type and what the block writes', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ample.hoverDetailsDelay', '30'));
  await page.goto(launchUrl().replace('/#token=', '/remix/#token='));
  await page.waitForSelector('html[data-lite-ready="true"]');
  const content = page.locator('#lite-editor .cm-content');
  await content.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.insertText(SONG + '\nmda-subsynth sub at 1 for 1 {\n  type oscillator\n  level 60 %\n  from left.audio -> audio\n}\n');
  await expect(content).toContainText('mda-subsynth sub');
  const p = await pointOf(page, 'mda-subsynth');
  expect(p, 'the block type is in the editor').not.toBeNull();
  await page.mouse.move(p!.x - 40, p!.y + 40);
  await page.mouse.move(p!.x, p!.y, { steps: 4 });
  const tip = page.locator('.lite-tip-card');
  await expect(tip).toBeVisible({ timeout: 10000 });
  await expect(tip.locator('.lbt-title')).toHaveText('mda SubSynth');
  await expect(tip.locator('.lbt-badge')).toHaveText('Effect');
  await expect(tip.locator('.lbt-chip')).toHaveText(['audio', 'audio']);
  const box = (await tip.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + 12, { steps: 3 });
  await expect(tip.locator('.lbt-set .lbt-pname')).toHaveText(['type', 'level']);
  await expect(tip.locator('.lbt-set .lbt-pvalue')).toHaveText(['oscillator', '60 %']);
});
