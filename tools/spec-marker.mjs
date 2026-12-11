// Writes spec/ample-spec.json (the marker of the spec folder: format, spec version, template count, SHA-256 of every other file, CRLF read as LF).
// Usage: node tools/spec-marker.mjs [--check] [<spec folder>]   (--check fails when the committed marker is not current). Read by Ample.Docs.SpecMarker.
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';

const FORMAT = 1;
const NAME = 'ample-spec.json';

// The files that never go public: the `!spec/...` lines of release-paths.txt next to the spec folder (a folder when the line ends with /).
// Only the repository has that list; the marker leaves them out, so the public marker never names a private file (SpecMarker.cs does the same).
export function privateFiles(specFolder) {
  const list = path.join(specFolder, '..', 'release-paths.txt');
  if (!fs.existsSync(list)) return [];
  return fs.readFileSync(list, 'utf8').split(/\r?\n/).map((l) => l.trim()).filter((l) => l.startsWith('!spec/')).map((l) => l.slice(6));
}
const isPrivate = (f, priv) => priv.some((p) => (p.endsWith('/') ? f.startsWith(p) : f === p));

export function markerText(specFolder) {
  const priv = privateFiles(specFolder);
  const files = [];
  const walk = (dir) => {
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, e.name);
      if (e.isDirectory()) walk(full); else files.push(path.relative(specFolder, full).split(path.sep).join('/'));
    }
  };
  walk(specFolder);
  const listed = files.filter((f) => f !== NAME && !isPrivate(f, priv)).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  const hash = (f) => {
    const bytes = fs.readFileSync(path.join(specFolder, f));
    const kept = [];
    for (let i = 0; i < bytes.length; i++) if (!(bytes[i] === 13 && bytes[i + 1] === 10)) kept.push(bytes[i]);
    return crypto.createHash('sha256').update(Buffer.from(kept)).digest('hex');
  };
  const version = JSON.parse(fs.readFileSync(path.join(specFolder, 'version.json'), 'utf8')).specVersion;
  const templates = fs.readdirSync(path.join(specFolder, 'templates')).filter((f) => f.endsWith('.json') && !isPrivate('templates/' + f, priv)).length;
  const filesObject = Object.fromEntries(listed.map((f) => [f, hash(f)]));
  return JSON.stringify({ format: FORMAT, specVersion: version, templates, files: filesObject }, null, 2) + '\n';
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const args = process.argv.slice(2);
  const check = args.includes('--check');
  const root = path.resolve(fileURLToPath(import.meta.url), '..', '..');
  const specFolder = path.resolve(args.find((a) => !a.startsWith('--')) ?? path.join(root, 'spec'));
  const text = markerText(specFolder);
  const target = path.join(specFolder, NAME);
  if (check) {
    const now = fs.existsSync(target) ? fs.readFileSync(target, 'utf8').replace(/\r\n/g, '\n') : '';
    if (now !== text) { console.error(`spec-marker: ${target} is not current; run node tools/spec-marker.mjs`); process.exit(1); }
    console.log('spec-marker: ok');
  } else {
    fs.writeFileSync(target, text);
    console.log(`spec-marker: wrote ${target}`);
  }
}
