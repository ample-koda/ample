// Makes packages for the comparison of the two readers of .ampletx (TxPackage in C#, web/remix/lite-ampletx.mjs): whole ones, and ones that are broken in one or more places.
// The same seed makes the same packages. In the folder it writes the packages and `remix.json`: what the reader of Remix says of each.
//   node web/remix/test/ampletx-packages.mjs <folder> <count> <seed>
// Used by tests/Ample.Storage.Tests/PackageReaderTwinTests.cs.
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { readPackage } from '../lite-ampletx.mjs';

const [folder, count, first] = [process.argv[2], Number(process.argv[3]), Number(process.argv[4])];
let seed = first;
const random = () => {
  seed = (seed + 0x6D2B79F5) | 0;
  let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
  t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
  return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
};
const int = (below) => Math.floor(random() * below), pick = (list) => list[int(list.length)];
const sha = (bytes) => createHash('sha256').update(bytes).digest('hex');

const NAMES = ['a.txt', 'A.TXT', '\u00e9.txt', 'E\u0301.txt', 'data//c.txt', './d.txt', '../e.txt', '/f.txt', 'C:/g.txt', 'h\\i.txt',
  '.ample/x', ' s.txt', 't.', '\u0130.txt', '\u0000z', '\u017f.txt', 's.txt',
];
const VALUES = [null, true, -1, 0, 1.5, 1e3, '1', '', [], {}, 9007199254740993, 'text', 'base64', 'TEXT'];
const TEXTS = ['', 'a', 'a\n', '\n', 'a\n\n', '\u00e9\nb', 'l\r\nm', 'x'.repeat(70_000)];
const SIZES = [0, 1, 2, 3, 56, 57, 58, 114];

// each breaks the head, the body or the end of one entry
const BREAKS = [
  (head) => { head[pick(Object.keys(head))] = pick(VALUES); },
  (head) => { delete head[pick(Object.keys(head))]; },
  (head) => { head.path = pick(NAMES); },
  (head) => { head.sha256 = pick([head.sha256.toUpperCase(), `${head.sha256}\n`, head.sha256.slice(1), '0'.repeat(64)]); },
  (_, body) => { const at = int(body.length + 1); return { body: body.slice(0, at) + pick(['|', '=', '\r', ' ', 'A', '\n']) + body.slice(at + 1) }; },
  (_, body) => ({ body: body.replaceAll('\n', '\r\n') }),
  (head) => ({ json: JSON.stringify(head).replace('{', '{"path":"twice.txt",') }),
  (head) => ({ json: JSON.stringify(head).replace(/"size":(\d+)/, (_, n) => `"size":${pick([`${n}.0`, `${n}e0`, '-0', `0${n}`, `${n}.5`])}`) }),
  (head) => ({ json: JSON.stringify(head) + pick([' ', ',', '//x', '\r']) }),
  (head) => { head.info = pick([null, 1, [], {}, 'x']); },
  (head) => ({ json: JSON.stringify(head).replace('"path":"', `"path":"${pick(['\\ud800', '\\u0000', '\\u202e'])}`) }),
  () => ({ end: pick(['#end\r\n', '#END\n', '#end', '#end \n', '']) }),
];

function entry(path, content, role, broken) {
  const bytes = Buffer.from(content), text = typeof content === 'string';
  let body = '';
  if (!text) for (let at = 0; at < bytes.length; at += 57) body += `${bytes.subarray(at, at + 57).toString('base64')}\n`;
  else if (bytes.length > 0) body = content.replace(/\n$/, '').split('\n').map((line) => `|${line}\n`).join('');
  const head = {
    path, role, encoding: text ? 'text' : 'base64', sha256: sha(bytes), size: bytes.length, originalPath: path, trailingNewline: text && content.endsWith('\n'), bodyBytes: Buffer.byteLength(body),
  };
  const other = (broken && pick(BREAKS)(head, body)) ?? {};
  return `#entry ${other.json ?? JSON.stringify(head)}\n${other.body ?? body}${other.end ?? '#end\n'}`;
}

function make(kind) {
  const entries = [];
  for (let k = 0, n = 1 + int(4); k < n; k++) {
    const content = random() < 0.6 ? pick(TEXTS) : Buffer.from(Array.from({ length: pick(SIZES) }, () => int(256)));
    const path = k === 0 ? 'songs/x.amplet' : `f${k}.${k}`;
    const role = k === 0 ? 'song' : pick(kind === 'whole' ? ['source', 'settings'] : ['source', 'settings', 'song']);
    entries.push(entry(path, content, role, kind === 'entry' && random() < 0.5));
  }
  if (kind !== 'head') return `#AMPLETX 1\n#kind full\n#manifest {}\n${entries.join('')}#endpackage\n`;
  const tag = pick(['#AMPLETX 1', '#AMPLETX 1', '#AMPLETX 1', '#AMPLETX 01', '#AMPLETX +1', '#AMPLETX  1', ' #AMPLETX 1', '#AMPLETX 1\r', '#AMPLETX 0', '#AMPLETX 2', '\ufeff#AMPLETX 1']);
  const said = pick(['full', 'full', 'derived', 'full ', 'Full', 'other', '', 'full\r']);
  const manifest = pick(['{}', '{}', '{"a":1,"a":2}', '[]', 'null', '{"a":1,}', '{"a":NaN}', '{}{}', '{"a":"\\ud800"}', `{"d":${'['.repeat(70)}${']'.repeat(70)}}`]);
  return `${tag}\n#kind ${said}\n#manifest ${manifest}\n${entries.join('')}${pick(['#endpackage\n', '#endpackage\n', '#endpackage', '#endpackage\r\n', '#endpackage\nmore', ''])}`;
}

/** `files`: every path with the start of its hash, or `bad` when its content is refused; null when the package is refused. `error` is set for a fault of the reader itself. */
async function verdict(file) {
  let pack;
  try { pack = await readPackage(new Blob([readFileSync(file)])); } catch (error) { return { files: null, said: error.message.toWellFormed(), error: error.constructor !== Error }; }
  const files = [];
  for (const one of pack.entries) files.push([one.path, await one.read().then((bytes) => sha(bytes), () => 'bad')]);
  return { files: files.map(([path, hash]) => [path.toWellFormed(), hash]), said: '', error: false };   // half of a surrogate pair cannot go in remix.json
}

const all = [];
for (let i = 0; i < count; i++) {
  const kind = ['whole', 'entry', 'entry', 'head'][i % 4], name = `${String(i).padStart(5, '0')}.ampletx`, file = join(folder, name);
  writeFileSync(file, make(kind));
  all.push({ name, kind, ...await verdict(file) });
}
writeFileSync(join(folder, 'remix.json'), JSON.stringify(all));
