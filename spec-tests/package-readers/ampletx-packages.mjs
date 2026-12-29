// Makes packages for the comparison of the two readers of .ampletx (TxPackage in C#, web/remix/lite-ampletx.mjs): whole ones, and ones that are broken in one or more places.
// The same seed makes the same packages. In the folder it writes the packages and `remix.json`: what the reader of Remix says of each.
//   node spec-tests/package-readers/ampletx-packages.mjs <folder> <count> <seed>
// Used by tests/Ample.Storage.Tests/PackageReaderTwinTests.cs.
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { readPackage } from '../../web/remix/lite-ampletx.mjs';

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

// each breaks the head, the body or the end of one entry; its name goes with the package, so the test knows which difference between the readers belongs to it
const BREAKS = {
  value: (head) => { head[pick(Object.keys(head))] = pick(VALUES); },
  gone: (head) => { delete head[pick(Object.keys(head))]; },
  name: (head) => { head.path = pick(NAMES); },
  hash: (head) => { head.sha256 = pick([head.sha256.toUpperCase(), `${head.sha256}\n`, head.sha256.slice(1), '0'.repeat(64)]); },
  body: (_, body) => { const at = int(body.length + 1); return { body: body.slice(0, at) + pick(['|', '=', '\r', ' ', 'A', '\n']) + body.slice(at + 1) }; },
  crlf: (_, body) => ({ body: body.replaceAll('\n', '\r\n') }),
  twice: (head) => ({ json: `{"path":"twice.txt",${JSON.stringify(head).slice(1)}` }),
  number: (head) => ({ json: JSON.stringify(head).replace(/"size":(\d+)/, (_, n) => `"size":${pick([`${n}.0`, `${n}e0`, '-0', `0${n}`, `${n}.5`])}`) }),
  after: (head) => ({ json: JSON.stringify(head) + pick([' ', ',', '//x', '\r']) }),
  info: (head) => { head.info = pick([null, 1, [], {}, 'x']); },
  half: (head) => ({ json: JSON.stringify(head).replace('"path":"', `"path":"${pick(['\\ud800', '\\udc00x', 'a\\ud800b'])}`) }),
  halfInside: (head) => ({ json: JSON.stringify(head).replace(/"info":.*?\}(?=[,}])/s, `"info":${pick(['{"a":{"b":["\\ud800"]}}', '{"\\udfff":1}'])}`) }),
  odd: (head) => ({ json: JSON.stringify(head).replace('"path":"', `"path":"${pick(['\\u0000', '\\u202e', '\\ud83d\\ude00'])}`) }),
  end: () => ({ end: pick(['#end\r\n', '#END\n', '#end', '#end \n', '']) }),
};
const INFOS = [undefined, {}, { codec: 'wav', bitDepth: 16 }, { usedBy: ['a', 'b'], deep: { x: [1, null, true, '\u00e9\ud83d\ude00'] } }];

function entry(path, content, role, broken) {
  const bytes = Buffer.from(content), text = typeof content === 'string';
  let body = '';
  if (!text) for (let at = 0; at < bytes.length; at += 57) body += `${bytes.subarray(at, at + 57).toString('base64')}\n`;
  else if (bytes.length > 0) body = content.replace(/\n$/, '').split('\n').map((line) => `|${line}\n`).join('');
  const head = {
    path, role, encoding: text ? 'text' : 'base64', sha256: sha(bytes), size: bytes.length, originalPath: path, trailingNewline: text && content.endsWith('\n'), bodyBytes: Buffer.byteLength(body),
    info: pick(INFOS),
  };
  if (!head.info) delete head.info;
  const how = broken ? pick(Object.keys(BREAKS)) : '', other = (how && BREAKS[how](head, body)) || {};
  if (how) broken.push(how);
  return `#entry ${other.json ?? JSON.stringify(head)}\n${other.body ?? body}${other.end ?? '#end\n'}`;
}

function make(kind, broken) {
  const entries = [];
  for (let k = 0, n = 1 + int(4); k < n; k++) {
    const content = random() < 0.6 ? pick(TEXTS) : Buffer.from(Array.from({ length: pick(SIZES) }, () => int(256)));
    const path = k === 0 ? 'songs/x.amplet' : `f${k}.${k}`;
    const role = k === 0 ? 'song' : pick(kind === 'whole' ? ['source', 'settings'] : ['source', 'settings', 'song']);
    entries.push(entry(path, content, role, kind === 'entry' && broken.length === 0 && (k === n - 1 || random() < 0.5) ? broken : null));   // one place: a difference has one cause
  }
  if (kind !== 'head') return `#AMPLETX 1\n#kind full\n#manifest {}\n${entries.join('')}#endpackage\n`;
  // one line of the head or the end is wrong
  const lines = { tag: '#AMPLETX 1', kind: '#kind full', manifest: '#manifest {}', end: '#endpackage\n' }, how = pick(Object.keys(lines));
  broken.push(how);
  lines[how] = pick({
    tag: ['#AMPLETX 01', '#AMPLETX +1', '#AMPLETX  1', ' #AMPLETX 1', '#AMPLETX 1\r', '#AMPLETX 0', '#AMPLETX 2', '\ufeff#AMPLETX 1'],
    kind: ['derived', 'full ', 'Full', 'other', '', 'full\r'].map((said) => `#kind ${said}`),
    manifest: ['{"a":1,"a":2}', '{"b":{"a":1,"a":2}}', '[]', 'null', '{"a":1,}', '{"a":NaN}', '{}{}', '{"a":"\\ud800"}', `{"d":${'['.repeat(70)}${']'.repeat(70)}}`].map((json) => `#manifest ${json}`),
    end: ['#endpackage', '#endpackage\r\n', '#endpackage\nmore', ''],
  }[how]);
  return `${lines.tag}\n${lines.kind}\n${lines.manifest}\n${entries.join('')}${lines.end}`;
}

/** Whether the reader says that the package is wrong. Anything else that it throws is a fault of the reader. */
const refuses = (error) => error.constructor === Error && /^(This package is damaged: |This is not an \.ampletx package|This package was made by a newer AMPLE)/.test(error.message);

/**
 * What the reader of Remix says: the kind, the song and the files, each with what an import uses of it and the hash of its content, or `bad` when that is refused. `files` is null when the
 * whole package is refused. `error` is a fault of the reader itself.
 */
async function verdict(file) {
  let pack, error = '';
  try { pack = await readPackage(new Blob([readFileSync(file)])); } catch (e) { return { files: null, said: e.message, error: refuses(e) ? '' : String(e) }; }
  const files = [];
  for (const { path, role, size, info, originalPath, read } of pack.entries) {
    const hash = await read().then(sha, (e) => { if (!refuses(e)) error = String(e); return 'bad'; });
    files.push({ path, role, size, info, originalPath, hash });
  }
  return { packageKind: pack.kind, song: pack.song, files, said: '', error };
}

const all = [];
for (let i = 0; i < count; i++) {
  const kind = ['whole', 'entry', 'entry', 'head'][i % 4], name = `${String(i).padStart(5, '0')}.ampletx`, file = join(folder, name), broken = [];
  writeFileSync(file, make(kind, broken));
  all.push({ name, kind, how: broken[0] ?? '', ...await verdict(file) });
}
writeFileSync(join(folder, 'remix.json'), JSON.stringify(all));
