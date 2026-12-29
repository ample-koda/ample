import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { test } from 'node:test';
import { projectFiles, readPackage } from '../lite-ampletx.mjs';
import { renamed } from '../lite-references.mjs';
import { createImporter } from '../lite-import.js';
import { DEFAULT_LIMITS } from '../lite-paths.mjs';

const sha = (bytes) => createHash('sha256').update(bytes).digest('hex');
const SONG = 'composition "x" { ample 4  tempo 120 }\n# pack:one/kit is a kit\ngm a {\n  file pack:one/Piano.sf2\n}\ndrums d {\n  kit pack:one/kit\n}\nimport-audio b {\n  file "derived/b.wav"\n}\n';

/** The text of one entry as AMPLE writes it (AmpleTx.cs). `head` changes what the head says. */
function entry(path, content, { role = 'source', head = {} } = {}) {
  const bytes = Buffer.from(content), text = typeof content === 'string';
  let body = '';
  if (text) body = content.replace(/\n$/, '').split('\n').map((line) => `|${line}\n`).join('');
  else for (let at = 0; at < bytes.length; at += 57) body += `${bytes.subarray(at, at + 57).toString('base64')}\n`;
  const said = {
    path, role, encoding: text ? 'text' : 'base64', sha256: sha(bytes), size: bytes.length, originalPath: path,
    trailingNewline: text && content.endsWith('\n'), bodyBytes: Buffer.byteLength(body), ...head,
  };
  return `#entry ${JSON.stringify(said)}\n${body}#end\n`;
}

const pack = (entries, { tag = '#AMPLETX 1', kind = 'full', end = '#endpackage\n' } = {}) => new Blob([`${tag}\n#kind ${kind}\n#manifest {}\n${entries.join('')}${end}`]);
const song = (text = SONG) => entry('songs/x.amplet', text, { role: 'song' });
const noise = Buffer.from(Array.from({ length: 200_000 }, (_, i) => (i * 7919) % 251));

test('texts and sounds come out as they went in, whatever their length and their last line', async () => {
  const files = { 'a.txt': 'one\ntwo', 'b.txt': 'é\n\n', 'c.txt': '', 'd.wav': noise, 'e.wav': noise.subarray(0, 57), 'f.wav': noise.subarray(0, 58), 'g.wav': Buffer.alloc(0) };
  const p = await readPackage(pack([song(), ...Object.entries(files).map(([path, content]) => entry(path, content))]));
  assert.equal(p.song, 'songs/x.amplet');
  for (const [path, content] of Object.entries(files)) assert.deepEqual(Buffer.from(await p.entries.find((e) => e.path === path).read()), Buffer.from(content), path);
});

test('what cannot be right is refused before a file is read', async () => {
  const bad = {
    'not a package': new Blob(['hello\n']),
    'a newer format': pack([song()], { tag: '#AMPLETX 2' }),
    'an unknown kind': pack([song()], { kind: 'other' }),
    'no end': pack([song()], { end: '' }),
    'no song': pack([entry('a.txt', 'a')]),
    'two songs': pack([song(), entry('b.amplet', SONG, { role: 'song' })]),
    'one path twice': pack([song(), entry('a.txt', 'a'), entry('A.txt', 'b')]),
    'a path out of the project': pack([song(), entry('../a.txt', 'a')]),
    'a path from the root': pack([song(), entry('/a.txt', 'a')]),
    'a body past the end': pack([song(), entry('a.txt', 'a', { head: { bodyBytes: 1e9 } })]),
    'a negative body': pack([song(), entry('a.txt', 'a', { head: { bodyBytes: -40 } })]),
    'a small body that says it is big': pack([song(), entry('a.wav', noise.subarray(0, 9), { head: { size: 1e9 } })]),
    'a text body that is far longer than the file': pack([song(), entry('a.txt', 'a'.repeat(5000), { head: { size: 1 } })]),
    'a hash that is no hash': pack([song(), entry('a.txt', 'a', { head: { sha256: '../x' } })]),
    'another encoding': pack([song(), entry('a.txt', 'a', { head: { encoding: 'rot13' } })]),
  };
  for (const [what, blob] of Object.entries(bad)) await assert.rejects(readPackage(blob), Error, what);
});

test('a text of many short lines is as long as it can be, and a body is only read for the size that it says', async () => {
  const files = { 'a.txt': '\n'.repeat(3000), 'b.txt': `${'\n'.repeat(3000)}a`, 'c.txt': 'a', 'd.txt': '\n', 'e.txt': '' };
  const p = await readPackage(pack([song(), ...Object.entries(files).map(([path, content]) => entry(path, content))]));
  for (const [path, content] of Object.entries(files)) assert.equal(Buffer.from(await p.entries.find((e) => e.path === path).read()).toString(), content, path);
});

test('the descriptions of the files have a limit together', async () => {
  const many = pack([song(), ...Array.from({ length: 50 }, (_, i) => entry(`${i}.txt`, 'a', { head: { info: { note: 'x'.repeat(1000) } } }))]);
  assert.equal((await readPackage(many)).entries.length, 51);
  await assert.rejects(readPackage(many, 40_000), /descriptions/);
});

test('a file that is not the one that was put in is refused when it is read', async () => {
  const p = await readPackage(pack([song(), entry('a.txt', 'good\n', { head: { sha256: sha('else') } })]));
  await assert.rejects(p.entries[1].read(), /not the file that was put in/);
});

test('sounds of a pack and FLAC inputs keep working under their new names, and comments and parts of names stay', async () => {
  const p = await readPackage(pack([song(),
    entry('packs/one/Piano.sf2', noise, { head: { originalPath: 'pack:one/Piano.sf2' } }),
    entry('packs/one/kit/bd.wav', noise, { head: { originalPath: 'pack:one/kit/bd.wav' } }),
    entry('derived/b.flac', noise, { role: 'derived', head: { info: { codec: 'flac', decodedPath: 'derived/b.wav' } } }),
    entry('packs/licensed/x.sf2', noise, { head: { originalPath: 'pack:musescore-general' } }),
    entry('settings/plugin-settings.json', '{}', { role: 'settings' }), entry('master/x.wav', noise, { role: 'master-preview' })]));
  const { files, names } = projectFiles(p);
  assert.deepEqual(files.map((f) => f.path), ['songs/x.amplet', 'packs/one/Piano.sf2', 'packs/one/kit/bd.wav', 'derived/b.flac']);
  const text = renamed(SONG, names);
  assert.match(text, /^# pack:one\/kit is a kit$/m);
  assert.match(text, /^ {2}file packs\/one\/Piano\.sf2$/m);
  assert.match(text, /^ {2}kit packs\/one\/kit$/m);
  assert.match(text, /^ {2}file "derived\/b\.flac"$/m);
  assert.equal(renamed('from a.audio -> audio', new Map([['audio/x.wav', 'y/x.wav']])), 'from a.audio -> audio');
});

function rig() {
  const elements = new Map(), opened = [], toasts = [];
  globalThis.document = { addEventListener() {}, querySelector(selector) {
    if (!elements.has(selector)) { const el = { open: false, showModal() { el.open = true; }, close() { el.open = false; }, click() { el.onclick?.(); } }; elements.set(selector, el); }
    return elements.get(selector);
  } };
  const importer = createImporter({
    project: () => null, store: () => ({}), limits: () => ({ ...DEFAULT_LIMITS, maxFiles: 3 }), taken: () => new Set(), targetFor: (path) => path, added: async () => {},
    openAsProject: async (name, files, entryPath) => { opened.push({ name, files, entryPath }); }, snapshot: async () => [],
    toast: (text, kind) => toasts.push([text, kind ?? '']), isText: (path) => /\.(amplet|txt)$/i.test(path),
  });
  const file = (name, blob) => Object.assign(blob, { name });
  return { importer, opened, toasts, file };
}

/** A .zip with one stored file. */
function zipOf(name, bytes) {
  const label = Buffer.from(name), local = Buffer.alloc(30), central = Buffer.alloc(46), end = Buffer.alloc(22);
  local.writeUInt32LE(0x04034b50, 0); local.writeUInt32LE(bytes.length, 18); local.writeUInt32LE(bytes.length, 22); local.writeUInt16LE(label.length, 26);
  central.writeUInt32LE(0x02014b50, 0); central.writeUInt32LE(bytes.length, 20); central.writeUInt32LE(bytes.length, 24); central.writeUInt16LE(label.length, 28);
  end.writeUInt32LE(0x06054b50, 0); end.writeUInt16LE(1, 8); end.writeUInt16LE(1, 10); end.writeUInt32LE(46 + label.length, 12); end.writeUInt32LE(30 + label.length + bytes.length, 16);
  return new Blob([local, label, bytes, central, label, end]);
}

test('a package, plain or in a .zip, opens as a project with its own song, also when no project is open', async () => {
  const blob = pack([entry('a.amplet', 'other\n'), song('composition "x" { ample 4 }\n'), entry('a.wav', noise)]);
  for (const zipped of [false, true]) {
    const r = rig();
    await r.importer.pick([zipped ? r.file('Mine.ampletx.zip', zipOf('Mine.ampletx', Buffer.from(await blob.arrayBuffer()))) : r.file('Mine.ampletx', blob)]);
    assert.equal(r.opened.length, 1, JSON.stringify(r.toasts));
    assert.equal(r.opened[0].name, 'Mine');
    assert.equal(r.opened[0].entryPath, 'songs/x.amplet');
    assert.deepEqual(r.opened[0].files.map((f) => f.path), ['a.amplet', 'songs/x.amplet', 'a.wav']);
    assert.deepEqual(Buffer.from(await r.opened[0].files[2].blob.arrayBuffer()), noise);
  }
});

test('a file that Remix cannot hold is named, and a package that is too big makes no project', async () => {
  const r = rig();
  await r.importer.pick([r.file('Part.ampletx', pack([song('composition "x" { ample 4 }\n'), entry('modules/a.module', 'module a\n')]))]);
  assert.equal(r.opened.length, 1);
  assert.match(r.toasts[0][0], /modules\/a\.module/);
  assert.equal(r.toasts[0][1], 'error');
  const big = rig();
  await big.importer.pick([big.file('Big.ampletx', pack([song('composition "x" { ample 4 }\n'), ...['a', 'b', 'c'].map((n) => entry(`${n}.txt`, n))]))]);
  assert.equal(big.opened.length, 0);
  assert.match(big.toasts[0][0], /at most 3 files/);
});

test('a text that the new names make too long is refused, also when it was short enough in the package', async () => {
  const long = `packs/${'x'.repeat(70)}/${'y'.repeat(60)}.wav`, renames = entry(long, noise, { head: { originalPath: 'pack:s' } });
  const many = `sfx a {\n  files ${'pack:s '.repeat(8000)}\n}\n`;   // 56 KB, and more than a megabyte with the new name
  const main = rig();
  await main.importer.pick([main.file('Long.ampletx', pack([song(many), renames]))]);
  assert.equal(main.opened.length, 0);
  assert.match(main.toasts[0][0], /far longer than it was/);
  const other = rig();
  await other.importer.pick([other.file('Long.ampletx', pack([song('composition "x" { ample 4 }\n'), entry('b.amplet', many), renames]))]);
  assert.deepEqual(other.opened[0].files.map((f) => f.path), ['songs/x.amplet', long]);
  assert.match(other.toasts[0][0], /far longer than it was/);
});
