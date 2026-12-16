// Writes content/learn/language/12-changelog.md from the public CHANGELOG.md (public-root/CHANGELOG.md here, CHANGELOG.md in the public repository).
//   node tools/sync-changelog.mjs
import fs from 'node:fs'; import path from 'node:path'; import { fileURLToPath } from 'node:url';
const here = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..'), repo = path.resolve(here, '..');
const src = ['public-root/CHANGELOG.md', 'CHANGELOG.md'].map((p) => path.join(repo, p)).find((p) => fs.existsSync(p));
if (!src) throw new Error('no public CHANGELOG.md found');
const text = fs.readFileSync(src, 'utf8').replace(/\r\n/g, '\n'), first = text.indexOf('\n## ');
if (first < 0) throw new Error('no release section in ' + src);
const page = '---\ntitle: Changelog\norder: 120\nlead: What changed in each release, newest first.\n---\n' + text.slice(first + 1);
fs.writeFileSync(path.join(here, 'content/learn/language/12-changelog.md'), page);
console.log('wrote 12-changelog.md from ' + path.relative(repo, src));
