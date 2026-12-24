import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

// No part of a mixer strip lies outside it, no two parts of a fader lie over each other, and a fader with its M and S is whole on the screen: in the lanes and in the pane at the bottom,
// with 2, 6 and 16 channels, a long name, effects, sends and a curve. It compares boxes, not pixels. MIXER_SHOTS=<folder> also keeps the pictures.
freshServer();
const LONG = 'a-very-long-name-for-one-channel';
const song = (count: number) => {
  const names = Array.from({ length: count - 1 }, (_, i) => (i === 0 ? LONG : `part-${i + 1}`));   // the reverb is the last channel
  return ['composition "Mixer" { ample 3  tempo 120  master-seed 1 }', 'midi-clip riff at 1 for 4 {', '}',
    ...names.map((name) => `synth ${name} {\n  from riff.notes -> notes\n}`),
    `eq tone {\n  from ${names[0]}.audio -> audio\n}`, `chorus wide {\n  from tone.audio -> audio\n}`,
    `send room-send {\n  from ${LONG}.audio -> audio1\n}`, 'reverb room {\n  from room-send.send -> audio\n}',
    'mixer mix {', `  inputs ${Math.max(4, count)}`, `  gain1 auto(1:-6 3:-60)`,
    ...names.map((name, i) => `  from ${i === 0 ? 'wide' : name}.audio -> audio${i + 1}`), `  from room.audio -> audio${count}`, '}',
    'master out {', '  from mix.audio -> audio', '}', ''].join('\n');
};

/** What sticks out, lies over its neighbour or is cut off, in words; an empty list is a good mixer. */
const faults = (page: Page, host: string) => page.evaluate((where) => {
  const root = document.querySelector(where)!, view = root.querySelector('.mixview')!, wrong: string[] = [];
  type Box = { left: number; right: number; top: number; bottom: number };
  const box = (node: Element): Box => { const { left, right, top, bottom } = node.getBoundingClientRect(); return { left, right, top, bottom }; };
  const owner = (node: Element) => node.closest('[data-strip]')?.getAttribute('data-strip') ?? node.closest('[data-block]')?.getAttribute('data-block') ?? '';
  const name = (node: Element) => `${owner(node)} .${node.getAttribute('class')?.split(' ')[0] ?? node.tagName}`;
  const outside = (inner: Box, outer: Box) => Math.max(outer.left - inner.left, inner.right - outer.right, outer.top - inner.top, inner.bottom - outer.bottom);
  for (const strip of root.querySelectorAll('.mixchan, .mixstrip')) {
    for (const part of strip.querySelectorAll('*')) {
      if (part.closest('svg') && part.tagName !== 'svg') continue;
      const seen = box(part);
      if (seen.right <= seen.left || seen.bottom <= seen.top) continue;
      // what a parent inside the strip cuts away is not on the screen
      for (let up = part.parentElement; up && up !== strip; up = up.parentElement) {
        if (getComputedStyle(up).overflow === 'visible') continue;
        const cut = box(up);
        seen.left = Math.max(seen.left, cut.left); seen.right = Math.min(seen.right, cut.right); seen.top = Math.max(seen.top, cut.top); seen.bottom = Math.min(seen.bottom, cut.bottom);
      }
      if (seen.right <= seen.left || seen.bottom <= seen.top) continue;
      const over = outside(seen, box(strip));
      if (over > 0.6) wrong.push(`${name(part)} is ${over.toFixed(1)} px outside ${name(strip)}`);
    }
  }
  for (const row of root.querySelectorAll('.mixfw')) {
    const parts = [...row.children].map(box);
    for (let i = 1; i < parts.length; i++) if (parts[i].left < parts[i - 1].right - 0.6) wrong.push(`${name(row)}: part ${i + 1} lies over part ${i}`);
  }
  const strips = [...view.children].map(box);
  for (let i = 1; i < strips.length; i++) if (strips[i].left < strips[i - 1].right) wrong.push(`strip ${i + 1} lies over strip ${i}`);
  const place = box(view), room = { left: -1e9, right: 1e9, top: place.top, bottom: place.top + view.clientHeight };
  if (outside(place, box(root)) > 0.6) wrong.push('the row of strips is larger than its panel');
  for (const fader of root.querySelectorAll('.mixfader, .mixms')) if (outside(box(fader), room) > 0.6) wrong.push(`${name(fader)} is cut off by ${outside(box(fader), room).toFixed(1)} px`);
  return [...new Set(wrong)];
}, host);

for (const place of ['lanes', 'pane'] as const) {
  for (const width of [1280, 1600]) {
    test(`every part of a strip lies inside it: ${place}, ${width} wide`, async ({ page }) => {
      await page.setViewportSize({ width, height: 900 });
      if (place === 'lanes') await page.addInitScript(() => localStorage.setItem('ample.workflow', JSON.stringify('nectar')));
      const host = place === 'lanes' ? '#nectar-mixer' : '#b-mixer';
      for (const count of [2, 6, 16]) {
        const now = await api('/api/doc?path=song.amplet');
        await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text: song(count), baseVersion: now.version } });
        await openApp(page, { reset: false });
        // the pane that stands open comes back open, and a click on its tab would close it
        if (place === 'pane' && !await page.locator(host).isVisible()) await page.locator('#btabs button[data-t="mixer"]').click();
        await expect(page.locator(`${host} .mixstrip[data-block="mix"] .mixchan:not(.empty)`)).toHaveCount(count);
        await expect(page.locator(`${host} .mixfxchip`).first()).toBeVisible();
        if (process.env.MIXER_SHOTS) await page.screenshot({ path: `${process.env.MIXER_SHOTS}/${place}-${width}-${count}.png` });
        expect.soft(await faults(page, host), `${count} channels`).toEqual([]);
      }
    });
  }
}
