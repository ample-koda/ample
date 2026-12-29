// What the tracker specs share: a project of their own with the fixtures of spec-tests/tracker-block, a song around one tracker block, and the
// texts behind the editor. Every test gets a folder of its own, so what a test before it wrote cannot matter.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { inflateRawSync } from 'node:zlib';
import { expect, Locator, Page } from '@playwright/test';
import { api, chooseMenu, freshServer, openApp, ownServer } from '../../web/tests/support';
import { planExport, writeExport } from '../../web/lib/tracker-host/export-plan.mjs';
import { moduleOfText, songText as fixtureText } from '../../web/lib/test/tracker-songs.mjs';

const FIXTURES = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'tracker-block', 'fixtures');
export const ROW = 5292, BAR = 16 * ROW;
let made = 0;

/** A song at 125 with one tracker block t that a master hears. */
export const songOf = (body: string, more = '', place = '') => [
  'composition "host" { ample 4  tempo 125  master-seed 1 }', '', `tracker t ${place}{`, ...body.split('\n').map((l) => `  ${l}`), '}', '', ...(more ? [more, ''] : []),
  'master out {', '  from t.audio -> audio', '}', '',
].join('\n');

/** The specs of this file get a server of their own. */
export const trackerServer = () => freshServer({ song: 'composition "empty" { ample 4  tempo 125  master-seed 1 }\n' });

export const songText = async (): Promise<string> => (await api('/api/doc?path=song.amplet')).text;
export const fileText = async (file: string): Promise<string> => (await api(`/api/file?path=${encodeURIComponent(file)}`)).text;
export const onDisk = (file: string) => path.join(ownServer()!.folder, file);

/** A module file that the core writes from a fixture. */
export function moduleBytes(name: string, target = 'it', change = (text: string) => text): Uint8Array {
  const { module } = moduleOfText(change(fixtureText(name))) as any, plan = planExport({ module, missing: [] }, null, name, target);
  return writeExport({ module }, null, plan)[0].bytes;
}

/** A folder of the project with these fixtures and their samples: gives its path. */
export function newFolder(...names: string[]): string {
  const folder = `trackers/u${++made}`, to = onDisk(folder);
  fs.mkdirSync(path.join(to, 'samples'), { recursive: true });
  for (const file of fs.readdirSync(path.join(FIXTURES, 'samples'))) fs.copyFileSync(path.join(FIXTURES, 'samples', file), path.join(to, 'samples', file));
  for (const name of names) fs.copyFileSync(path.join(FIXTURES, `${name}.ampletracker`), path.join(to, `${name}.ampletracker`));
  return folder;
}

export async function putSong(text: string) {
  const { version } = await api('/api/doc?path=song.amplet');
  const answer = await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text, baseVersion: version } });
  expect(answer.version, JSON.stringify(answer).slice(0, 300)).toBeTruthy();
}

/** The app with a song around a fixture; gives the path of the tracker file. */
export async function startWith(page: Page, name = 'two', { body = '', more = '', place = '', open = true, change = null }:
  { body?: string; more?: string; place?: string; open?: boolean; change?: ((text: string) => string) | null } = {}) {
  const file = `${newFolder(name)}/${name}.ampletracker`;
  if (change) write(file, change(fs.readFileSync(onDisk(file), 'utf8')));
  await startSong(page, songOf(`file "${file}"${body ? `\n${body}` : ''}`, more, place));
  if (open) await openTracker(page, 't');
  return file;
}

export async function startSong(page: Page, song: string) {
  await putSong(song);
  await page.setViewportSize({ width: 1500, height: 950 });
  await openApp(page, { reset: false });
  if (await page.evaluate(() => (window as any).AMPLE_STATE?.path) !== 'song.amplet') {
    await page.evaluate(() => document.dispatchEvent(new CustomEvent('ample:open', { detail: 'song.amplet' })));
  }
  await expect.poll(async () => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(song);
}

export const editor = (page: Page) => page.locator('.tktracker');
export const grid = (page: Page) => editor(page).getByRole('grid');
export const status = (page: Page) => editor(page).locator('.tkstatus');
export const tool = (page: Page, name: string) => editor(page).getByRole('button', { name, exact: true });
export const field = (page: Page, name: string) => editor(page).getByRole('textbox', { name, exact: true });
export const window_ = (page: Page, title: string) => page.locator('dialog.tkdialog').filter({ has: page.getByRole('heading', { name: title, exact: true }) });

/** Opens the editor of a block or a file and waits until its grid has the focus. */
export async function openTracker(page: Page, what: string) {
  await page.evaluate(async (w) => { await (await import('/app/tracker.js' as string)).openTracker(w); }, what);
  await expect(grid(page)).toBeFocused();
}

/** Switches Record on, so that the keys write. */
export async function record(page: Page) {
  await tool(page, 'Record').click();
  await expect(tool(page, 'Record')).toHaveAttribute('aria-pressed', 'true');
  await grid(page).focus();
}

export async function keys(page: Page, ...chords: string[]) { for (const chord of chords) await page.keyboard.press(chord); }

/** Puts the cursor on a cell: [pattern, row, channel, column 0 to 4]. */
export async function at(page: Page, row: number, channel = 1, column = 0) {
  await grid(page).focus();
  await keys(page, 'Control+Home', 'Home');
  // these keep the column the cursor is in
  for (let i = await inView<number>(page, 'v => v.controller.grid.column'); i > 0; i--) await page.keyboard.press('ArrowLeft');
  for (let i = 1; i < channel; i++) await page.keyboard.press('Tab');
  for (let i = 0; i < row; i++) await page.keyboard.press('ArrowDown');
  for (let i = 0; i < column; i++) await page.keyboard.press('ArrowRight');
}

/** The rows of a pattern in a tracker text, by their number, without double spaces. */
export function rowsOf(text: string, pattern = 0): Record<number, string> {
  const body = new RegExp(`^pattern ${pattern}\\b[^{]*\\{\\n([\\s\\S]*?)^\\}`, 'm').exec(text)?.[1] ?? '';
  return Object.fromEntries(body.split('\n').map((l) => /^\s*(\d+)\s+(.*)$/.exec(l)).filter(Boolean).map((m) => [Number(m![1]), m![2].replace(/\s+/g, ' ').trim()]));
}

/** Waits until the text says something. */
export const becomes = (read: () => Promise<string>, what: string | RegExp) => (
  typeof what === 'string' ? expect.poll(read, { timeout: 15_000 }).toContain(what) : expect.poll(read, { timeout: 15_000 }).toMatch(what));
export const becomesRow = (file: string, row: number, what: string | undefined, pattern = 0) => (
  expect.poll(async () => rowsOf(await fileText(file), pattern)[row], { timeout: 15_000 }).toBe(what));

/** One Undo in the editor brings a text back exactly. */
export async function undoGivesBack(page: Page, read: () => Promise<string>, before: string) {
  await grid(page).focus();
  await page.keyboard.press('Control+z');
  await expect.poll(read, { timeout: 15_000 }).toBe(before);
}

/** The menu of the pattern, then a command in it. */
export async function command(page: Page, menu: string, title: string) {
  await tool(page, 'Pattern menu').click();
  await chooseMenu(page, menu, title);
}

/** Fills the window of a command by the names of its fields and says OK. */
export async function answer(page: Page, title: string, values: Record<string, string>, button = 'OK') {
  const dialog = window_(page, title);
  await expect(dialog).toBeVisible();
  for (const [name, value] of Object.entries(values)) {
    const box = dialog.getByLabel(name, { exact: true });
    if (await box.evaluate((e) => e.tagName) === 'SELECT') await box.selectOption(value);
    else if (await box.getAttribute('type') === 'checkbox') await box.setChecked(value === 'true');
    else await box.fill(value);
  }
  await dialog.getByRole('button', { name: button, exact: true }).click();
  await expect(dialog).toBeHidden();
}

/** What the sound worker makes, watched on the output of the editor: the loudest sample since the last look. */
export async function listen(page: Page) {
  await page.evaluate(() => {
    const w = window as any, connect = AudioNode.prototype.connect;
    w.tkHeard = [];
    AudioNode.prototype.connect = function (this: AudioNode, ...args: any[]) {
      if (this instanceof AudioWorkletNode && !w.tkHeard.some((h: any) => h.node === this)) {
        const analyser = this.context.createAnalyser();
        analyser.fftSize = 2048;
        w.tkHeard.push({ node: this, analyser });
        connect.call(this, analyser);
      }
      return (connect as any).apply(this, args);
    } as any;
  });
}
export const loudness = (page: Page) => page.evaluate(() => Math.max(0, ...(window as any).tkHeard.map(({ analyser }: any) => {
  const wave = new Float32Array(analyser.fftSize);
  analyser.getFloatTimeDomainData(wave);
  return wave.reduce((most: number, v: number) => Math.max(most, Math.abs(v)), 0);
})));
export const isHeard = (page: Page) => expect.poll(() => loudness(page), { timeout: 15_000 }).toBeGreaterThan(0.005);
export const isSilent = (page: Page) => expect.poll(() => loudness(page), { timeout: 15_000 }).toBeLessThan(0.0005);

/** What the editor that is open says about itself: a small function that gets the view. */
export const inView = <T>(page: Page, look: string): Promise<T> => page.evaluate(async (code) => {
  const { view } = (await import('/app/tracker.js' as string)).trackerInfo();
  return (0, eval)(`(${code})`)(view);
}, look) as Promise<T>;
export const plays = (page: Page, on = true) => expect.poll(() => inView<boolean>(page, 'v => v.playing'), { timeout: 15_000 }).toBe(on);
/** The next time the editor asks for a file of the project, this one is picked. */
export const picks = (page: Page, file: string) => inView(page, `v => { v.page.file = async () => ${JSON.stringify(file)}; }`);

/** Shows a panel at the side. */
export async function panel(page: Page, name: string) {
  await editor(page).getByRole('tab', { name, exact: true }).click();
  await expect(editor(page).getByRole('tab', { name, exact: true })).toHaveAttribute('aria-selected', 'true');
  return editor(page).getByRole('tabpanel');
}

/** Types a value in a box of a panel or a window and leaves it. */
export async function put(page: Page, scope: Locator, name: string, value: string) {
  const box = scope.getByLabel(name, { exact: true }).first();
  if (await box.evaluate((e) => e.tagName) === 'SELECT') { await box.selectOption(value); return; }
  await box.fill(value);
  await box.press('Enter');
}

/** Lets files of the computer fall on the board. */
export async function dropFiles(page: Page, ...files: { name: string; bytes: Uint8Array }[]) {
  await page.locator('#cv').evaluate((board, list) => {
    const data = new DataTransfer();
    for (const { name, bytes } of list) data.items.add(new File([Uint8Array.from(bytes)], name));
    board.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, clientX: 400, clientY: 300, dataTransfer: data }));
  }, files.map((f) => ({ name: f.name, bytes: Array.from(f.bytes) })));
}
export const files = async (): Promise<string[]> => (await api('/api/project/files')).map((f: { path: string }) => f.path);
export const bytesOf = (file: string) => fs.readFileSync(onDisk(file));
export const isThere = (file: string) => fs.existsSync(onDisk(file));
export const write = (file: string, bytes: Uint8Array | string) => { fs.mkdirSync(path.dirname(onDisk(file)), { recursive: true }); fs.writeFileSync(onDisk(file), bytes); };

/** The samples of a WAV file: { channels, rate, frames, at(frame, channel) }. */
export function readWav(bytes: Buffer) {
  let at = 12, channels = 0, rate = 0, bits = 0, float = false;
  while (at + 8 <= bytes.length) {
    const id = bytes.toString('latin1', at, at + 4), size = bytes.readUInt32LE(at + 4), data = at + 8;
    if (id === 'fmt ') {
      const format = bytes.readUInt16LE(data);
      channels = bytes.readUInt16LE(data + 2);
      rate = bytes.readUInt32LE(data + 4);
      bits = bytes.readUInt16LE(data + 14);
      float = format === 3 || (format === 0xFFFE && bytes.readUInt16LE(data + 24) === 3);
    } else if (id === 'data') {
      const step = bits / 8, frames = size / step / channels;
      const read = (frame: number, channel: number) => {
        const place = data + (frame * channels + channel) * step;
        return float ? bytes.readFloatLE(place) : bytes.readInt16LE(place) / 32768;
      };
      return { channels, rate, frames, at: read };
    }
    at = data + size + (size & 1);
  }
  throw new Error('no data in the WAV file');
}

/** The files in a zip: { path, data }. */
export function unzip(zip: Buffer): { path: string; data: Buffer }[] {
  const end = zip.lastIndexOf(Buffer.from([0x50, 0x4B, 5, 6])), out = [];
  for (let at = zip.readUInt32LE(end + 16), left = zip.readUInt16LE(end + 10); left > 0; left--) {
    const name = zip.readUInt16LE(at + 28), head = zip.readUInt32LE(at + 42), begin = head + 30 + zip.readUInt16LE(head + 26) + zip.readUInt16LE(head + 28);
    const data = zip.subarray(begin, begin + zip.readUInt32LE(at + 20));
    out.push({ path: zip.toString('utf8', at + 46, at + 46 + name), data: zip.readUInt16LE(at + 10) === 0 ? data : inflateRawSync(data) });
    at += 46 + name + zip.readUInt16LE(at + 30) + zip.readUInt16LE(at + 32);
  }
  return out;
}

/** The file that a press gives to the person. */
export async function saved(page: Page, press: () => Promise<void>): Promise<{ name: string; bytes: Buffer }> {
  const coming = page.waitForEvent('download', { timeout: 60_000 });
  await press();
  const got = await coming;
  return { name: got.suggestedFilename(), bytes: fs.readFileSync((await got.path())!) };
}

/** A recording that has every block of the sound. On a busy machine a block can miss the recorder; such a recording says nothing about the player, so it is made again,
 * at most twice. The caller holds missing to 0: a third one with a gap fails. */
export async function wholeRecording<T extends { missing: number }>(make: () => Promise<T>): Promise<T> {
  let heard = await make();
  for (let more = 2; heard.missing !== 0 && more > 0; more--) {
    console.log(`${heard.missing} blocks missed the recorder: it records again`);
    heard = await make();
  }
  return heard;
}

/** Opens the export of the editor. */
export async function openExport(page: Page): Promise<Locator> {
  await tool(page, 'Export').click();
  const dialog = page.locator('dialog.tkdialog').filter({ has: page.getByRole('heading', { name: /^Export / }) });
  await expect(dialog).toBeVisible();
  return dialog;
}
