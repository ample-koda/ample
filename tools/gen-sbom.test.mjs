import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { assetPackages, billOf, bundledPackages, licenceOf, noticeRows, packageReferences, readSources, shippedPackages, textOf } from './gen-sbom.mjs';
import { fileURLToPath } from 'node:url';

// O-07 of plan/tracker/TEST-MATRIX-product.md: the bill of materials equals the lock files and the notices, and a part that the notices do not name fails.
const NOTICES = `# Third-party notices

## Shipped with AMPLE

| Dependency | Version | Copyright | Licence |
| --- | --- | --- | --- |
| Alpha | 1.2.3 | 2020 A. Maker | [MIT](LICENSES/alpha.txt) |
| @scope/beta (the editor) | 2.0.0, bundled | 2021 B. Maker | [ISC](LICENSES/isc.txt) |
| gamma | 3.0.0 | 2021 C. Maker | [MIT](LICENSES/gamma.txt); see its own notes |
| Old Synth (a translation of \`synth.cpp\`) | commit 0123abc | 1999 D. Maker | [Sun permissive notice](LICENSES/sun.txt) |
| vend | 0.1.0 | none: public domain | https://example.test/copyright |

## Build and development tools (not shipped)

| Dependency | Version | Copyright | Licence |
| --- | --- | --- | --- |
| tester, tester.runner | 4.0.0, 5.0.0 | E. Maker | [MIT](LICENSES/tester.txt) |
`;
const LOCK = {
  packages: {
    '': {},
    'node_modules/@scope/beta': { version: '2.0.0', dependencies: { gamma: '^3.0.0' } },
    'node_modules/gamma': { version: '3.0.0' },
    'node_modules/tool': { version: '9.0.0', dev: true },
  },
};
const sources = (more = {}) => ({
  version: '1.0.0', notices: NOTICES, central: new Map([['Alpha', '1.2.3'], ['tester', '4.0.0']]),
  projects: [{ path: 'src/A.csproj', references: packageReferences('<PackageReference Include="Alpha" />'), supplied: false }],
  bundled: bundledPackages(LOCK, ['@scope/beta']), extension: [], vendored: ['vend'], named: [{ name: 'tester', version: '4.0.0' }], ...more,
});

test('O-07 the bill holds the packages, what they need, the vendored and the translated parts, and nothing for development', () => {
  const { bom, problems } = billOf(sources());
  assert.deepEqual(problems, []);
  assert.deepEqual(bom.components.map((c) => c['bom-ref']), ['notice:old-synth', 'notice:vend', 'pkg:npm/%40scope/beta@2.0.0', 'pkg:npm/gamma@3.0.0', 'pkg:nuget/Alpha@1.2.3']);
  assert.equal(bom.bomFormat, 'CycloneDX');
  assert.deepEqual(bom.components[0].licenses, [{ license: { name: 'Sun permissive notice' } }]);
  assert.equal(bom.components[0].description, 'a translation of synth.cpp');
  assert.deepEqual(bom.components[3].licenses, [{ license: { id: 'MIT' } }]);
  assert.equal(textOf(bom), textOf(billOf(sources()).bom), 'the same sources give the same bytes');
});

test('O-07 a part that the notices do not name is refused, wherever it comes from', () => {
  const reference = (text) => [{ path: 'src/A.csproj', references: packageReferences(text), supplied: false }];
  const cases = [
    [{ projects: reference('<PackageReference Include="New.Part" Version="1.0.0" />') }, /New\.Part 1\.0\.0 \(src\/A\.csproj\) is not in/],
    [{ central: new Map([['Alpha', '1.2.3'], ['Unused.Part', '7.0.0']]) }, /Unused\.Part 7\.0\.0 \(Directory\.Packages\.props\) is not in/],
    [{ bundled: [{ name: 'delta', version: '1.0.0' }] }, /delta 1\.0\.0 \(package-lock\.json\) is not in/],
    [{ bundled: bundledPackages(LOCK, ['gone']) }, /gone is bundled but not in package-lock\.json/],
    [{ extension: [{ name: 'epsilon', version: '1.0.0' }] }, /epsilon 1\.0\.0 \(editors\/vscode\/package-lock\.json\) is not in/],
    [{ vendored: ['vend', 'other'] }, /^other \(web\/vendor\) is not in/],
    [{ projects: reference('<PackageReference Include="tester" />') }, /tester ships .* but stands in the table "Build and development tools/],
    [{ projects: reference('<PackageReference Include="Beta" />') }, /Beta .* has no version in Directory\.Packages\.props/],
  ];
  for (const [more, expected] of cases) assert.match(billOf(sources(more)).problems.join('\n'), new RegExp(expected.source, 'm'));
});

test('O-07 a version that differs from the lock file is refused', () => {
  const { problems } = billOf(sources({ bundled: [{ name: 'gamma', version: '3.0.1' }] }));
  assert.deepEqual(problems, ['gamma: THIRD-PARTY-NOTICES.md says 3.0.0, package-lock.json has 3.0.1']);
});

test('O-07 what is only used while building, or comes with the host, is named but not in the bill', () => {
  const kept = [{ path: 'a', references: packageReferences('<PackageReference Include="tester" PrivateAssets="all" />'), supplied: false },
    { path: 'b', references: packageReferences('<PackageReference Include="tester" />'), supplied: true }];
  const { bom, problems } = billOf(sources({ projects: kept }));
  assert.deepEqual(problems, []);
  assert.ok(!bom.components.some((c) => c.name === 'tester'));
});

test('O-07 a package adds the packages behind the packages', () => {
  const assets = assetPackages({ libraries: { 'alpha/1.2.3': { type: 'package' }, 'Zeta/6.0.0': { type: 'package' }, 'Ample.Audio/1.0.0': { type: 'project' } } });
  const { bom, behind } = billOf(sources({ assets }));
  assert.equal(bom.components.filter((c) => c.name.toLowerCase() === 'alpha').length, 1);
  assert.equal(bom.components.find((c) => c.name === 'Zeta').purl, 'pkg:nuget/Zeta@6.0.0');
  assert.deepEqual(behind, ['Zeta 6.0.0']);
});

test('O-07 the pieces: names in one cell, the lock file without its development packages, the licence words', () => {
  assert.deepEqual(noticeRows(NOTICES).at(-1).names, ['tester', 'tester.runner']);
  assert.deepEqual(noticeRows(NOTICES).at(-1).versions, ['4.0.0', '5.0.0']);
  assert.deepEqual(shippedPackages(LOCK).map((p) => p.name), ['@scope/beta', 'gamma']);
  assert.deepEqual(licenceOf('Ms-PL'), [{ license: { id: 'MS-PL' } }]);
  assert.deepEqual(licenceOf('MIT; its own notes'), [{ license: { id: 'MIT' } }]);
});

test('O-07 this repository: every part has its notice, and every package script puts the bill in', () => {
  const root = fileURLToPath(new URL('..', import.meta.url)), { bom, problems } = billOf(readSources(root));
  assert.deepEqual(problems, []);
  for (const name of ['NVorbis', '@codemirror/state', 'vscode-languageclient', 'spessasynth_core', 'OpenMPT / libopenmpt']) assert.ok(bom.components.some((c) => c.name === name), name);
  assert.match(fs.readFileSync(new URL('./package.ps1', import.meta.url), 'utf8'), /gen-sbom\.mjs'\) --out \(Join-Path \$root 'sbom\.cdx\.json'\)/);
  assert.match(fs.readFileSync(new URL('./build-deb.sh', import.meta.url), 'utf8'), /sbom\.cdx\.json/);
});
