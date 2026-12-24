import { test, expect, type Page } from '@playwright/test';
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import { startServer } from '../../web/tests/server';
import { api, freshServer, launchUrl, node, openApp, srcText } from '../../web/tests/support';

// Section 12 of the Nectar assignment, switching back: a project made in Nectar opens in AMPLE with its blocks, its cables and its code; it sounds the same, byte for byte; both ways of
// working can go on with it; and no choice of a way of working writes in the song, changes the key of a take or renders one again. The Studio has the same in WorkflowSwitchTests.cs.
const song = fs.readFileSync('spec-tests/nectar/switch-song.amplet', 'utf8');
const { behaviours } = JSON.parse(fs.readFileSync('spec-tests/workflow/behaviours.json', 'utf8')) as { behaviours: Record<string, { values: string[] }> };
freshServer({ song });

const songText = async () => (await api('/api/doc?path=song.amplet')).text as string;
const choose = (page: Page, id: string) => page.evaluate(async (w) => (await import('/app/workflow.js')).chooseWorkflow(w), id);
const undo = (page: Page) => page.evaluate(async () => (await import('/app/store.js')).undo());

type Block = { block: string; status: string; takeId: string | null };
/** Every block with the take that a build of now would use: the id says the key. */
const takes = async () => ((await api('/api/build/status?path=song.amplet')).blocks as Block[]).map((b) => `${b.block} ${b.status} ${b.takeId}`).sort();
async function build() {
  const report = await api('/api/build', { method: 'POST', body: { path: 'song.amplet' } });
  expect((report.blocks as Block[]).filter((b) => !b.takeId), 'a block without a take').toEqual([]);
  return report as { misses: number; masterTakeId: string };
}
/** The bytes of a master as the server of this address gives them. */
async function bytes(launch: string, take: string) {
  const answer = await fetch(`${new URL(launch).origin}/api/takes/${encodeURIComponent(take)}/download?format=wav`, { headers: { 'X-Ample-Token': /#token=(\w+)/.exec(launch)![1] } });
  expect(answer.ok).toBe(true);
  return createHash('sha256').update(Buffer.from(await answer.arrayBuffer())).digest('hex');
}
/** The writes to the project from now on: every request that is no question. */
function writes(page: Page) {
  const seen: string[] = [];
  page.on('request', (r) => { if (r.method() !== 'GET' && /\/api\/(doc|songs|file|wc|project)/.test(r.url())) seen.push(`${r.method()} ${new URL(r.url()).pathname}`); });
  return seen;
}

test.beforeEach(async ({ page }) => {
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', baseVersion: doc.version, text: song } });
  await openApp(page, { reset: false });
});

test('a project made in Nectar opens in AMPLE: the board has its blocks and cables, the code is whole, nothing is rendered again, and both go on with it', async ({ page }) => {
  await choose(page, 'nectar');
  const step = page.locator('#nectar-rack .rack-row[data-row="beat/kick"] .seqc[data-step="2"]');
  await step.click();   // made in Nectar, with the mouse
  await expect.poll(songText).toContain('kick:x.x.x...x...x...');
  const made = await songText();
  const first = await build(), before = await takes();
  const wrote = writes(page);

  await choose(page, 'ample');
  await expect(page.locator('#nectar-work')).toBeHidden();
  for (const id of ['beat', 'riff', 'bass', 'room', 'band', 'console', 'out']) await expect(node(page, id), id).toBeVisible();
  const cables = await page.evaluate(async () => (await import('/app/store.js')).flat().links.map((l: { from: string; to: string }) => `${l.from} > ${l.to}`).sort());
  expect(cables).toEqual(['band > console', 'bass > room', 'beat > console', 'console > out', 'riff > bass', 'room > console']);
  await page.locator('#vs-source').click();
  expect((await srcText(page)).trimEnd()).toBe(made.trimEnd());
  await page.locator('#vs-blocks').click();
  expect(await songText()).toBe(made);
  expect(await takes()).toEqual(before);   // the same keys and the same takes
  const second = await build();
  expect([second.misses, second.masterTakeId]).toEqual([0, first.masterTakeId]);
  expect(wrote, 'the switch writes nothing in the project').toEqual([]);

  // an edit in AMPLE, one in Nectar on top of it, and Undo through both
  await page.evaluate(async () => (await import('/app/store.js')).edit([{ type: 'setParameter', block: 'bass', name: 'cutoff', value: '1200 Hz' }]));
  await expect.poll(songText).toContain('cutoff 1200 Hz');
  await choose(page, 'nectar');
  await page.locator('#nectar-rack .rack-row[data-row="beat/kick"] .seqc[data-step="6"]').click();
  await expect.poll(songText).toContain('kick:x.x.x.x.x...x...');
  expect(await songText()).toContain('cutoff 1200 Hz');
  await undo(page);
  await choose(page, 'ample');
  await undo(page);
  await expect.poll(songText).toBe(made);
});

test('the same song on a computer where nobody ever chose Nectar gives the same bytes', async ({ page }) => {
  test.setTimeout(180_000);
  await choose(page, 'nectar');
  const here = await bytes(launchUrl(), (await build()).masterTakeId);
  const other = await startServer({ song });   // a project, a home and a takebank of its own: every block is rendered there
  try {
    const token = /#token=(\w+)/.exec(other.launch)![1];
    const answer = await fetch(`${new URL(other.launch).origin}/api/build`, {
      method: 'POST', headers: { 'X-Ample-Token': token, 'Content-Type': 'application/json' }, body: JSON.stringify({ path: 'song.amplet' }),
    });
    const report = await answer.json();
    expect(report.misses).toBeGreaterThan(0);
    expect(await bytes(other.launch, report.masterTakeId)).toBe(here);
  } finally { await other.stop(); }
});

test('no value of any behaviour writes in the song, changes a key or needs a new take', async ({ page }) => {
  test.setTimeout(180_000);
  await build();
  const before = await takes(), wrote = writes(page);
  for (const [key, { values }] of Object.entries(behaviours)) {
    for (const value of values) {
      await page.evaluate(async ([k, v]) => { (await import('/app/workflow.js')).setBehaviour(k, v); await new Promise((done) => requestAnimationFrame(() => setTimeout(done, 0))); }, [key, value]);
      expect(await page.evaluate(() => (window as any).AMPLE_STATE.doc.text), `${key} = ${value}`).toBe(song);
    }
    await page.evaluate(async (k) => (await import('/app/workflow.js')).setBehaviour(k, null), key);
  }
  expect(await songText()).toBe(song);
  expect(await takes()).toEqual(before);
  expect(wrote).toEqual([]);
  await page.reload();   // and the page comes back as it was, with a song nobody has to save
  await page.waitForSelector('body[data-ready="1"]');
  await expect(node(page, 'console')).toBeVisible();
  expect(await songText()).toBe(song);
});
