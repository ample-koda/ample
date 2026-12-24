import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, node, openApp, state } from '../../web/tests/support';

// The groups, pins, sizes, sections and line names of a song are edits of the server (docs/song-edits.md): each is one step of Undo, and Redo makes it again.
const song = `composition "view" { ample 3  tempo 100  master-seed 3 }
drums kick at 1 for 4 {
  pattern beat-A
}
drums snare at 1 for 4 {
  pattern beat-A
}
drums hat at 1 for 4 {
  pattern beat-A
}
layout kick 0 0
layout snare 0 260
layout hat 0 520
`;
freshServer({ song });

test.beforeEach(async ({ page }) => {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song } });
  await openApp(page, { reset: false });
  await expect.poll(async () => (await state(page)).text).toBe(song);
});

const text = async (page: Page) => (await state(page)).text as string;
const steps = (page: Page) => page.evaluate(async () => (await import('/app/store.js')).S.undo.length);
const run = (page: Page, module: string, call: string, args: unknown[]) =>
  page.evaluate(async ({ module, call, args }) => { const m = await import(module); return !!(await m[call](...args)); }, { module, call, args });

/** Does one thing, and checks that it is one step: Ctrl+Z gives the text before it, Ctrl+Y the text after it. */
async function oneStep(page: Page, change: () => Promise<unknown>, has: string | RegExp) {
  const before = await text(page), count = await steps(page);
  await change();
  await expect.poll(() => text(page)).not.toBe(before);
  const after = await text(page);
  if (typeof has === 'string') expect(after).toContain(has); else expect(after).toMatch(has);
  expect(await steps(page)).toBe(count + 1);
  await page.evaluate(async () => (await import('/app/store.js')).undo());
  await expect.poll(() => text(page)).toBe(before);
  await page.evaluate(async () => (await import('/app/store.js')).redo());
  await expect.poll(() => text(page)).toBe(after);
}

async function groupKickAndSnare(page: Page) {
  await node(page, 'kick').locator('.nh .t').click();
  await node(page, 'snare').locator('.nh .t').click({ modifiers: ['Control'] });
  await page.keyboard.press('Control+g');
  await expect(page.locator('.node.grp')).toHaveCount(1);
}

test('grouping, renaming in the panel, a pin and ungrouping are one step each', async ({ page }) => {
  await oneStep(page, () => groupKickAndSnare(page), /group group-1 \{\n {4}title "Group 1"\n {4}member kick\n {4}member snare/);
  await page.locator('.node.grp .nh .t').first().click();
  const title = page.locator('.prop', { hasText: /^title/i }).locator('input').first();
  await oneStep(page, async () => { await title.fill('Beat'); await title.press('Enter'); }, 'title "Beat"');
  await expect(page.locator('.node.grp .nh .t').first()).toContainText('Beat');
  await oneStep(page, () => node(page, 'hat').getByRole('button', { name: 'Pin hat in place' }).click(), '  pin hat');
  await oneStep(page, () => run(page, '/app/view-edits.js', 'removeGroups', [['group-1']]), '  pin hat');
  expect(await text(page)).not.toContain('group group-1');
  await expect(page.locator('.node.grp')).toHaveCount(0);
});

test('Ctrl+Shift+G right after Ctrl+G takes the new group apart, also when the answer of the server is slow', async ({ page }) => {
  const before = await text(page), count = await steps(page);
  await page.route('**/api/doc/song-edits*', async (route) => {
    const answer = await route.fetch();
    await new Promise((done) => setTimeout(done, 400));
    await route.fulfill({ response: answer });
  });
  await node(page, 'kick').locator('.nh .t').click();
  await node(page, 'snare').locator('.nh .t').click({ modifiers: ['Control'] });
  await page.keyboard.press('Control+g');
  await page.keyboard.press('Control+Shift+g');
  await expect.poll(() => steps(page)).toBe(count + 2);
  expect(await text(page)).toBe(before);
  await expect(page.locator('.node.grp')).toHaveCount(0);
});

test('a drag of a group and a block together is one step', async ({ page }) => {
  await groupKickAndSnare(page);
  await oneStep(page, () => run(page, '/app/view-edits.js', 'moveOnCanvas', [[{ id: 'hat', x: 40, y: 640 }], [{ group: 'group-1', side: null, x: 300, y: 80 }]]), 'layout hat 40 640');
  expect(await text(page)).toMatch(/group group-1 \{[^}]*x 300\n {4}y 80/);
});

test('sections, line names and the order of the lines are one step each', async ({ page }) => {
  await oneStep(page, () => run(page, '/app/store.js', 'viewEdits', [[{ type: 'view.section-add', name: 'Drop', at: 1, length: 4 }]]), '  section "Drop" at 1 for 4');
  await oneStep(page, () => run(page, '/app/playlist-actions.js', 'renameLine', [{ name: 'kick', block: 'kick', chain: ['kick'], sources: [] }, 'Low end']), '  line kick "Low end"');
  await oneStep(page, () => run(page, '/app/store.js', 'viewEdits', [[{ type: 'view.line-order', blocks: ['hat', 'kick'] }]]), '  order hat kick');
});

test('a size that is dragged is written once, a moment after its last change', async ({ page }) => {
  await oneStep(page, () => page.evaluate(async () => {
    const { sizes } = await import('/app/geometry.js'), { saveSizeSoon } = await import('/app/store.js');
    for (const scale of [0.9, 0.8, 0.7]) { sizes.kick = scale; saveSizeSoon('kick'); }
  }), '  size kick 0.7');
});

// what the page shows, next to what the song says: { pins, kick } with kick the size of that block
const shown = (page: Page) => page.evaluate(async () => {
  const { sizes } = await import('/app/geometry.js'), { S } = await import('/app/store.js');
  return { pins: [...S.pins], kick: sizes.kick ?? 1 };
});
const setSize = (page: Page, scale: number) => page.evaluate(async (scale) => {
  const { sizes } = await import('/app/geometry.js'), { saveSizeSoon } = await import('/app/store.js');
  if (scale === 1) delete sizes.kick; else sizes.kick = scale;
  saveSizeSoon('kick');
}, scale);
const setPin = (page: Page, on: boolean) => page.evaluate(async (on) => { await (await import('/app/store.js')).setPinned(['kick'], on); }, on);

for (const [what, on, off, line] of [
  ['a pin', (page: Page) => setPin(page, true), (page: Page) => setPin(page, false), '  pin kick'],
  ['a size', (page: Page) => setSize(page, 0.7), (page: Page) => setSize(page, 1), '  size kick 0.7'],
] as const) {
  test(`${what} that is the only thing in the view and goes again is gone on the page too, and does not come back with the next edit`, async ({ page }) => {
    const nothing = { pins: [], kick: 1 };
    await on(page);
    await expect.poll(() => text(page)).toContain(line);
    await page.evaluate(async () => (await import('/app/store.js')).undo());
    await expect.poll(() => text(page)).toBe(song);
    expect(await shown(page)).toEqual(nothing);
    await on(page);
    await expect.poll(() => text(page)).toContain(line);
    await off(page);
    await expect.poll(() => text(page)).toBe(song);
    await expect.poll(() => shown(page)).toEqual(nothing);
    await run(page, '/app/store.js', 'viewEdits', [[{ type: 'view.section-add', name: 'Drop', at: 1, length: 4 }]]);
    expect(await text(page)).toContain('section "Drop"');
    expect(await text(page)).not.toContain(line);
  });

  test(`${what} that the server refuses is not shown any more`, async ({ page }) => {
    await page.route('**/api/doc/song-edits*', (route) => route.fulfill({ status: 400, json: {} }));
    await on(page);
    await expect(page.locator('#toast')).toContainText('The request failed');
    await expect.poll(() => shown(page)).toEqual({ pins: [], kick: 1 });
  });
}

test('a size that an older version kept in this browser goes into the song with the first edit of the view, and can go again', async ({ page }) => {
  await page.evaluate(async () => { const { S } = await import('/app/store.js'); localStorage.setItem(`ample.sizes:${S.project!.id}:${S.path}`, '{"snare":1.5}'); });
  await page.reload();
  await expect.poll(() => page.evaluate(async () => (await import('/app/geometry.js')).sizes.snare)).toBe(1.5);
  await setPin(page, true);
  expect(await text(page)).toContain('  size snare 1.5');
  await setPin(page, false);
  expect(await text(page)).toContain('  size snare 1.5');
  await page.evaluate(async () => { const { sizes } = await import('/app/geometry.js'); delete sizes.snare; (await import('/app/store.js')).saveSizeSoon('snare'); });
  await expect.poll(() => text(page)).toBe(song);
  await expect.poll(() => page.evaluate(async () => (await import('/app/geometry.js')).sizes.snare ?? 1)).toBe(1);
  await page.evaluate(async () => { const { S } = await import('/app/store.js'); localStorage.removeItem(`ample.sizes:${S.project!.id}:${S.path}`); });
});

test('a block that is deleted leaves its group in the song, and one Ctrl+Z brings both back', async ({ page }) => {
  await groupKickAndSnare(page);
  const before = await text(page), count = await steps(page);
  await page.evaluate(async () => (await import('/app/store.js')).edit([{ type: 'removeBlock', block: 'snare' }]));
  await expect.poll(() => text(page)).not.toContain('member snare');
  expect(await text(page)).not.toContain('group group-1');   // one block is no group
  expect(await steps(page)).toBe(count + 1);
  await page.evaluate(async () => (await import('/app/store.js')).undo());
  await expect.poll(() => text(page)).toBe(before);
  await expect(page.locator('.node.grp')).toHaveCount(1);
  await page.evaluate(async () => (await import('/app/store.js')).undo());   // and a second one goes on to the step before it
  await expect.poll(() => text(page)).toBe(song);
});

test('a refused edit says why and changes nothing', async ({ page }) => {
  await groupKickAndSnare(page);
  const before = await text(page);
  expect(await run(page, '/app/view-edits.js', 'makeGroup', [['kick', 'hat']])).toBe(false);
  await expect(page.locator('#toast')).toContainText('Select two or more blocks that are not in a group yet.');
  expect(await text(page)).toBe(before);
});

test('typing in the text never takes a block out of its group', async ({ page }) => {
  await groupKickAndSnare(page);
  const grouped = await text(page);
  const type = (next: string) => page.evaluate(async (next) => { await (await import('/app/store.js')).applyText(next); }, next);
  await type(grouped.replace('drums snare at', 'drums snar at'));   // the name is half typed: no block is called snare now
  await expect(page.locator('.node.grp')).toHaveCount(0);           // drawn without the group
  await page.waitForTimeout(400);                                   // the page used to send an edit of its own here
  expect(await text(page)).toContain('member snare');
  expect(await text(page)).toBe(grouped.replace('drums snare at', 'drums snar at'));
  await type(grouped);
  await expect(page.locator('.node.grp')).toHaveCount(1);
});

test('a delete keeps the comments and the order of the group, and only takes its own line', async ({ page }) => {
  const view = 'view {\n  # my groups\n  group beat {\n    member hat\n    # the loud one\n    member kick\n    member snare\n    title "Beat"\n  }\n}\n';
  await page.evaluate(async (next) => { await (await import('/app/store.js')).applyText(next); }, `${song}\n${view}`);
  await oneStep(page, () => page.evaluate(async () => (await import('/app/store.js')).editAll([{ type: 'removeBlock', block: 'snare' }])), view.replace('    member snare\n', ''));
});

test('a name of more than 60 characters is refused with a message, never cut', async ({ page }) => {
  await groupKickAndSnare(page);
  const before = await text(page), long = 'n'.repeat(61);
  expect(await run(page, '/app/view-edits.js', 'renameGroup', ['group-1', long])).toBe(false);
  await expect(page.locator('#toast')).toContainText('60');
  expect(await run(page, '/app/playlist-actions.js', 'renameLine', [{ name: 'kick', block: 'kick', chain: ['kick'], sources: [] }, long])).toBe(false);
  expect(await run(page, '/app/store.js', 'viewEdits', [[{ type: 'view.section-add', name: long, at: 1, length: 4 }]])).toBe(false);
  expect(await text(page)).toBe(before);
  expect(await run(page, '/app/view-edits.js', 'renameGroup', ['group-1', long.slice(1)])).toBe(true);
  expect(await text(page)).toContain(`title "${long.slice(1)}"`);
});

test('groups that an older version kept in this browser go into the song with the first deletion or rename, as one step', async ({ page }) => {
  await page.evaluate(async () => {
    const { S, openDoc } = await import('/app/store.js');
    const groups = { 'group-1': { id: 'group-1', title: 'Old', members: ['kick', 'snare', 'hat'], expanded: true } };
    localStorage.setItem(`ample.groups:${S.project ? S.project.id : ''}:${S.path}:`, JSON.stringify(groups));
    await openDoc(S.path);
  });
  await expect(page.locator('.node.grp')).toHaveCount(1);
  expect(await text(page)).toBe(song);
  await oneStep(page, () => page.evaluate(async () => (await import('/app/store.js')).edit([{ type: 'removeBlock', block: 'snare' }])), /title "Old"\n {4}member kick\n {4}member hat/);
  await page.evaluate(async () => (await import('/app/store.js')).undo());
  await expect(page.locator('.node.grp')).toHaveCount(1);   // the older groups are shown again
  await oneStep(page, () => page.evaluate(async () => (await import('/app/store.js')).edit([{ type: 'rename', block: 'snare', newName: 'clap' }])), '    member clap');
  await oneStep(page, () => run(page, '/app/view-edits.js', 'removeGroups', [['group-1']]), 'drums clap');
  await expect(page.locator('.node.grp')).toHaveCount(0);
});
