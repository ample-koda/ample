// Makes sbom.cdx.json: the list of the parts of others that ship with AMPLE (a software bill of materials, CycloneDX 1.6 JSON).
//   node tools/gen-sbom.mjs                                    writes sbom.cdx.json
//   node tools/gen-sbom.mjs --check                            fails when the file is stale, or when THIRD-PARTY-NOTICES.md does not name a part
//   node tools/gen-sbom.mjs --out <file> --assets <json>...    for a package: also the packages behind the packages, from project.assets.json of a restore
// The sources are Directory.Packages.props with the references of the projects, the two package-lock.json files, web/vendor/ and the notices table.
// The file has no time and no serial number, so the same sources give the same bytes. The sound packs are downloads of their own and are not in it.
import { existsSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { dirname, join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';

export const OUTPUT = 'sbom.cdx.json';
const NOTICES = 'THIRD-PARTY-NOTICES.md';
const SHIPPED = ['Shipped with AMPLE', 'Shipped with AMPLE Serendipity', 'The VLC plugin'];
// The licence words of the notices that are SPDX ids; another word is written as the name of the licence.
const SPDX = new Map(['MIT', 'ISC', 'Apache-2.0', 'BSD-2-Clause', 'BSD-3-Clause', 'LGPL-2.1', 'MS-RL', 'Unlicense'].map((id) => [id.toLowerCase(), id]).concat([['ms-pl', 'MS-PL']]));

const byText = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const plain = (text) => text.replace(/\[([^\]]*)\]\([^)]*\)/g, '$1').replaceAll('`', '').trim();

/** The rows of the tables of the notices: { section, names, versions, about, copyright, licence, shipped }. A cell may name more parts ("xunit, xunit.runner.visualstudio" with as many versions). */
export function noticeRows(markdown) {
  const rows = [];
  let section = '', columns = null;
  for (const line of markdown.split(/\r?\n/)) {
    const heading = /^##\s+(.*)$/.exec(line);
    if (heading) { section = heading[1].trim(); columns = null; continue; }
    if (!line.startsWith('|')) { columns = null; continue; }
    const cells = line.replace(/^\|/, '').replace(/\|\s*$/, '').split(/(?<!\\)\|/).map((c) => c.trim());
    if (!columns) { columns = cells.map((c) => c.toLowerCase()); continue; }
    if (cells.every((c) => /^:?-+:?$/.test(c))) continue;
    const cell = (name) => { const i = columns.indexOf(name); return i < 0 ? '' : cells[i] ?? ''; };
    const first = plain(cells[0]), about = /^([^(]*?)\s*\((.*)\)\s*$/.exec(first);
    const name = about ? about[1] : first, versions = plain(cell('version'));
    const parts = name.split(', '), each = versions.split(', ');
    const names = parts.length > 1 && (each.length === parts.length || (each.length === 1 && parts.every((n) => !n.includes(' ')))) ? parts : [name];
    rows.push({
      section, names, versions: names.length === 1 ? [versions] : names.map((_, i) => each[i] ?? each[0]), about: about ? about[2] : '', copyright: plain(cell('copyright')),
      licence: plain(cell('licence')), shipped: SHIPPED.some((s) => section.startsWith(s)),
    });
  }
  return rows;
}

/** The licence field of a component: the SPDX id when the words of the notices start with one, otherwise the words. */
export function licenceOf(text) {
  const first = /^[A-Za-z0-9.-]+/.exec(text)?.[0] ?? '', id = SPDX.get(first.toLowerCase());
  return [{ license: id ? { id } : { name: text.split(/[;:]/)[0].trim() } }];
}

/** The package references of a project file: { name, version (when written there), kept } (kept: it is only used while building, PrivateAssets="all"). */
export function packageReferences(xml) {
  return [...xml.matchAll(/<PackageReference\s+([^>]*?)\/?>/g)].map(([, attributes]) => {
    const value = (name) => new RegExp(`\\b${name}="([^"]*)"`).exec(attributes)?.[1];
    return { name: value('Include'), version: value('Version'), kept: /^all$/i.test(value('PrivateAssets') ?? '') };
  }).filter((r) => r.name);
}

/** The versions of Directory.Packages.props: name -> version. */
export const centralVersions = (xml) => new Map([...xml.matchAll(/<PackageVersion\s+Include="([^"]+)"\s+Version="([^"]+)"/g)].map((m) => [m[1], m[2]]));

/** The package a path in a package-lock.json belongs to ("node_modules/a/node_modules/@b/c" gives "@b/c"). */
const lockName = (path) => path.slice(path.lastIndexOf('node_modules/') + 'node_modules/'.length);

/** The packages that a bundle of these imports takes in: the imports and everything they need, from the lock file. A name that the lock file does not have comes back without a version. */
export function bundledPackages(lock, imports) {
  const found = new Map(), waiting = [...imports];
  while (waiting.length) {
    const name = waiting.shift();
    if (found.has(name)) continue;
    const entry = lock.packages?.[`node_modules/${name}`];
    found.set(name, entry?.version);
    waiting.push(...Object.keys(entry?.dependencies ?? {}));
  }
  return [...found].map(([name, version]) => ({ name, version })).sort((a, b) => byText(a.name, b.name));
}

/** The packages of a lock file that travel with the program (not the ones for development). */
export const shippedPackages = (lock) => Object.entries(lock.packages ?? {}).filter(([path, p]) => path && !p.dev && !p.link)
  .map(([path, p]) => ({ name: p.name ?? lockName(path), version: p.version })).sort((a, b) => byText(a.name, b.name));

/** The packages of a project.assets.json (every one that a restore resolved): [{ name, version }]. */
export const assetPackages = (assets) => Object.entries(assets.libraries ?? {}).filter(([, l]) => l.type === 'package')
  .map(([key]) => { const cut = key.indexOf('/'); return { name: key.slice(0, cut), version: key.slice(cut + 1) }; });

const purl = (kind, name, version) => `pkg:${kind}/${kind === 'npm' ? name.replace('@', '%40') : name}@${version}`;
const refOf = (name) => 'notice:' + name.toLowerCase().replace(/[^a-z0-9.]+/g, '-').replace(/^-|-$/g, '');

/**
 * The bill of materials and what is wrong with the notices. `sources` holds: version, notices (text), central (Map),
 * projects ([{ path, references, supplied }]), bundled, extension ([{ name, version }]),
 * vendored (names of the files of others in web/vendor), named ([{ name, version }] that must be in the notices but do not ship) and assets ([{ name, version }], for a package).
 */
export function billOf(sources) {
  const rows = noticeRows(sources.notices), problems = [], components = new Map(), used = new Set();
  const find = (name) => {
    for (const row of rows) { const at = row.names.findIndex((n) => n.toLowerCase() === name.toLowerCase()); if (at >= 0) return { row, version: row.versions[at] }; }
    return null;
  };
  const named = (name, version, where) => {
    const hit = find(name);
    if (!hit) { problems.push(`${name} ${version ?? ''} (${where}) is not in ${NOTICES}`.replace('  ', ' ')); return null; }
    if (version && hit.version.split(/[ ,]/)[0] !== version) problems.push(`${name}: ${NOTICES} says ${hit.version || 'no version'}, ${where} has ${version}`);
    return hit.row;
  };
  const add = (kind, name, version, row) => {
    used.add(row);
    const id = purl(kind, name, version);
    components.set(id, {
      type: 'library', 'bom-ref': id, name, version, ...(row.about ? { description: row.about } : {}), licenses: licenceOf(row.licence),
      ...(row.copyright ? { copyright: row.copyright } : {}), purl: id,
    });
  };
  for (const { path, references, supplied } of sources.projects) {
    for (const { name, version: own, kept } of references) {
      const version = own ?? sources.central.get(name);
      if (!version) { problems.push(`${name} (${path}) has no version in Directory.Packages.props`); continue; }
      const row = named(name, version, path);
      if (!row || kept || supplied) continue;
      if (!row.shipped) problems.push(`${name} ships (${path}) but stands in the table "${row.section}"`);
      add('nuget', name, version, row);
    }
  }
  for (const [name, version] of sources.central) if (!find(name)) problems.push(`${name} ${version} (Directory.Packages.props) is not in ${NOTICES}`);
  for (const [list, where] of [[sources.bundled, 'package-lock.json'], [sources.extension, 'editors/vscode/package-lock.json']]) {
    for (const { name, version } of list) {
      if (!version) { problems.push(`${name} is bundled but not in ${where}`); continue; }
      const row = named(name, version, where);
      if (row) add('npm', name, version, row);
    }
  }
  for (const name of sources.vendored) named(name, null, 'web/vendor');
  for (const { name, version } of sources.named) named(name, version, 'package.json');
  // what stands in the tables of what ships and is not a package: the translated and the vendored parts
  for (const row of rows.filter((r) => r.shipped && !used.has(r))) {
    row.names.forEach((name, i) => {
      const ref = refOf(name), version = row.versions[i];
      if (components.has(ref)) { problems.push(`${name} stands twice in ${NOTICES}`); return; }
      components.set(ref, {
        type: 'library', 'bom-ref': ref, name, ...(version ? { version } : {}), ...(row.about ? { description: row.about } : {}), licenses: licenceOf(row.licence),
        ...(row.copyright ? { copyright: row.copyright } : {}),
      });
    });
  }
  // a package behind a package: its notice is the one of the package that asks for it, so it is listed and said, not refused
  const behind = [];
  for (const { name, version } of sources.assets ?? []) {
    const id = purl('nuget', name, version);
    if ([...components.keys()].some((k) => k.toLowerCase() === id.toLowerCase())) continue;
    const row = find(name)?.row;
    components.set(id, {
      type: 'library', 'bom-ref': id, name, version, ...(row ? { licenses: licenceOf(row.licence) } : {}), purl: id,
      properties: [{ name: 'ample:reason', value: 'needed by another package' }],
    });
    if (!row) behind.push(`${name} ${version}`);
  }
  const bom = {
    $schema: 'http://cyclonedx.org/schema/bom-1.6.schema.json', bomFormat: 'CycloneDX', specVersion: '1.6', version: 1,
    metadata: { component: { type: 'application', 'bom-ref': 'ample', name: 'AMPLE', version: sources.version, licenses: [{ license: { id: 'MIT' } }] } },
    components: [...components.values()].sort((a, b) => byText(a['bom-ref'], b['bom-ref'])),
  };
  return { bom, problems, behind };
}

export const textOf = (bom) => JSON.stringify(bom, null, 2) + '\n';

function filesUnder(folder, wanted) {
  if (!existsSync(folder)) return [];
  return readdirSync(folder, { withFileTypes: true }).sort((a, b) => byText(a.name, b.name)).flatMap((e) => {
    if (e.isDirectory()) return ['bin', 'obj', 'node_modules'].includes(e.name) ? [] : filesUnder(join(folder, e.name), wanted);
    return wanted.test(e.name) ? [join(folder, e.name)] : [];
  });
}

/** Reads the sources of the bill from a checkout. */
export function readSources(root) {
  const read = (path) => readFileSync(join(root, path), 'utf8');
  const project = (supplied) => (file) => ({ path: relative(root, file).replaceAll('\\', '/'), references: packageReferences(readFileSync(file, 'utf8')), supplied });
  const editor = filesUnder(join(root, 'web/codemirror'), /\.m?js$/).map((f) => readFileSync(f, 'utf8')).join('\n');
  const own = JSON.parse(read('package.json'));
  return {
    version: /<Version>([^<]+)<\/Version>/.exec(read('Directory.Build.props'))[1],
    notices: read(NOTICES),
    central: centralVersions(read('Directory.Packages.props')),
    projects: [
      ...filesUnder(join(root, 'src'), /\.csproj$/).map(project(false)),
      ...filesUnder(join(root, 'install/msi'), /\.csproj$/).map(project(false)),
      // the assemblies of the Visual Studio extension are the ones of Visual Studio itself: the extension does not carry them
      ...filesUnder(join(root, 'editors/visualstudio/src'), /\.csproj$/).map(project(true)),
    ],
    bundled: bundledPackages(JSON.parse(read('package-lock.json')), new Set([...editor.matchAll(/^import .* from '([@a-z][^'./]*(?:\/[^'/]+)?)';/gm)].map((m) => m[1]))),
    extension: shippedPackages(JSON.parse(read('editors/vscode/package-lock.json'))),
    vendored: filesUnder(join(root, 'web/vendor'), /\.m?js$/).map((f) => relative(join(root, 'web/vendor'), f).replaceAll('\\', '/'))
      .filter((f) => f !== 'codemirror-ample.js').map((f) => f.slice(f.lastIndexOf('/') + 1).replace(/\.m?js$/, '')),
    named: Object.entries(own.devDependencies ?? {}).filter(([n]) => !/^@(codemirror|lezer)\//.test(n)).map(([name, version]) => ({ name, version: version.replace(/^\^/, '') })),
  };
}

function main(args) {
  const root = join(dirname(fileURLToPath(import.meta.url)), '..'), sources = readSources(root);
  const out = args.includes('--out') ? args[args.indexOf('--out') + 1] : join(root, OUTPUT);
  const assets = args.flatMap((a, i) => (a === '--assets' ? [args[i + 1]] : []));
  if (!out || assets.some((a) => !a)) { console.error('gen-sbom: --out and --assets need a file.'); process.exit(2); }
  sources.assets = assets.flatMap((file) => assetPackages(JSON.parse(readFileSync(file, 'utf8'))));
  const { bom, problems, behind } = billOf(sources), text = textOf(bom);
  for (const p of problems) console.error(`gen-sbom: ${p}`);
  if (problems.length) process.exit(1);
  if (behind.length) console.log(`gen-sbom: needed by another package, not named in the notices themselves: ${behind.join(', ')}`);
  if (args.includes('--check')) {
    const now = existsSync(out) ? readFileSync(out, 'utf8').replaceAll('\r\n', '\n') : '';
    if (now !== text) { console.error(`gen-sbom: ${OUTPUT} is not what the sources give; run node tools/gen-sbom.mjs`); process.exit(1); }
    console.log(`gen-sbom: ${bom.components.length} parts, up to date`);
    return;
  }
  writeFileSync(out, text);
  console.log(`gen-sbom: ${bom.components.length} parts -> ${out}`);
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) main(process.argv.slice(2));
