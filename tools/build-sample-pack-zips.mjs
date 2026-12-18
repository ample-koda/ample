// Packs the sample packs that tools/fetch-audio-packs.mjs wrote into one zip each, and writes the catalog that AMPLE pins:
//   node tools/build-sample-pack-zips.mjs <folder with free/ and licensed/> <output folder for the zips> [pack-id ...]
// Every zip holds one folder named after the pack (<id>/...): the sets (WAV files, set.json), LICENSE.txt, SOURCE.md and, for CC BY packs, ATTRIBUTION.md.
// The catalog (packs-index.json, with the SHA-256 and the size of every zip) is written next to the zips and into audio-packs/packs-index.json, which the
// program embeds: a zip that was changed on the server then never installs. The zips themselves go to a release of the public repository (see docs/release.md).
// The catalog also carries the tip of every set (`tip` in packs.json, tools/pack-tips.mjs); a tip never goes into a zip or a set.json.
//   node tools/build-sample-pack-zips.mjs <packs> <out> tr-808   rebuilds only that zip; the other entries of the catalog stay
//   node tools/build-sample-pack-zips.mjs --tips   writes only the tips into audio-packs/packs-index.json (no zips; hashes and sizes stay)
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { tipsOf, withTips } from './pack-tips.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const repoPacks = path.resolve(here, '..', 'audio-packs');
if (!fs.existsSync(path.join(repoPacks, 'packs.json'))) {
  console.error('build-sample-pack-zips: audio-packs/packs.json (the pack manifest) is not in this copy of the repository; the zips are made where it is');
  process.exit(1);
}
const [packsDir, outDir, ...only] = process.argv.slice(2);
if (packsDir === '--tips') {
  const manifestPacks = JSON.parse(fs.readFileSync(path.join(repoPacks, 'packs.json'), 'utf8')).packs;
  const file = path.join(repoPacks, 'packs-index.json');
  const index = withTips(JSON.parse(fs.readFileSync(file, 'utf8')), manifestPacks);
  fs.writeFileSync(file, JSON.stringify(index, null, 2) + '\n');
  console.log(`tips written for ${index.filter((p) => p.tips).length} of ${index.length} packs; no zip changed`);
  process.exit(0);
}
if (!packsDir || !outDir) { console.error('Usage: node tools/build-sample-pack-zips.mjs <packs folder> <output folder> [pack-id ...]'); process.exit(2); }

const manifest = JSON.parse(fs.readFileSync(path.join(repoPacks, 'packs.json'), 'utf8'));
const list = Array.isArray(manifest) ? manifest : manifest.packs;
fs.mkdirSync(outDir, { recursive: true });

const filesOf = (dir) => fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) => e.isDirectory() ? filesOf(path.join(dir, e.name)) : [path.join(dir, e.name)]);
const sha = (file) => crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');

function zip(folder, id, target) {
  if (fs.existsSync(target)) fs.rmSync(target);
  if (process.platform === 'win32') {
    // PowerShell 7 (never the old powershell.exe): the folder becomes the root entry <id>/
    execFileSync('pwsh', ['-NoProfile', '-Command', `Compress-Archive -LiteralPath '${folder.replace(/'/g, "''")}' -DestinationPath '${target.replace(/'/g, "''")}' -CompressionLevel Optimal`], { stdio: 'inherit' });
  } else {
    execFileSync('zip', ['-qr', target, id], { cwd: path.dirname(folder), stdio: 'inherit' });
  }
}

const index = [];
for (const pack of list) {
  if (only.length && !only.includes(pack.id)) continue;
  if (pack.tier !== 'free' && pack.tier !== 'licensed') continue;
  const folder = path.join(packsDir, pack.tier, pack.id);
  if (!fs.existsSync(folder)) { console.log(`skip ${pack.id}: not fetched`); continue; }
  const files = filesOf(folder).filter((f) => !f.endsWith('.part'));
  if (!files.some((f) => /\.(wav|sf2)$/i.test(f))) { console.log(`skip ${pack.id}: no audio files`); continue; }
  const asset = `${pack.id}.zip`;
  const target = path.join(outDir, asset);
  zip(folder, pack.id, target);
  const bytes = fs.statSync(target).size;
  index.push({
    id: pack.id, tier: pack.tier, title: pack.title, license: pack.license, licenseKind: pack.licenseKind, author: pack.author || '', description: pack.note || '',
    instruments: (pack.sets || []).map((s) => s.name), bytes, files: files.length, sha256: sha(target), asset,
    ...(tipsOf(pack) ? { tips: tipsOf(pack) } : {}),
  });
  console.log(`${pack.id}: ${files.length} files, ${(bytes / 1024 / 1024).toFixed(1)} MB`);
}

// With pack ids on the command line only those are rebuilt: the entries of the other packs stay as they are in the catalog.
if (only.length) {
  const old = JSON.parse(fs.readFileSync(path.join(repoPacks, 'packs-index.json'), 'utf8'));
  index.push(...old.filter((p) => !index.some((n) => n.id === p.id)));
}
index.sort((a, b) => a.id.localeCompare(b.id));
const json = JSON.stringify(index, null, 2) + '\n';
fs.writeFileSync(path.join(outDir, 'packs-index.json'), json);
fs.writeFileSync(path.join(repoPacks, 'packs-index.json'), json);
console.log(`${index.length} packs, ${(index.reduce((s, p) => s + p.bytes, 0) / 1024 / 1024).toFixed(1)} MB in total; packs-index.json written`);
