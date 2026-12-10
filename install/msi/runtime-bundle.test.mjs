// The runtime bundle: Serendipity and the tray hub look for the .NET runtime in a folder "runtime" next to the install folder's programs first, and then in the installed one.
// The script that makes the bundle never removes what is in its -Out folder.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, mkdtempSync, writeFileSync, existsSync, rmSync, readdirSync, realpathSync, mkdirSync, symlinkSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const read = (relative) => readFileSync(new URL(relative, import.meta.url), 'utf8');

test('Serendipity looks for the runtime next to its exe first, then in the installed one', () => {
  const project = read('../../src/Ample.Serendipity/Ample.Serendipity.csproj');
  assert.match(project, /<AppHostRelativeDotNet>runtime<\/AppHostRelativeDotNet>/);
  assert.match(project, /<AppHostDotNetSearch>AppRelative;Global<\/AppHostDotNetSearch>/);
});

test('the tray hub (in the folder hub) looks one folder up, in "runtime", first, then in the installed runtime', () => {
  const project = read('../../src/Ample.Hub/Ample.Hub.csproj');
  assert.match(project, /<AppHostRelativeDotNet>\.\.\/runtime<\/AppHostRelativeDotNet>/);
  assert.match(project, /<AppHostDotNetSearch>AppRelative;Global<\/AppHostDotNetSearch>/);
});

const script = new URL('./build-runtime-bundle.ps1', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');
const dotnetRoot = join(process.env.ProgramFiles ?? '', 'dotnet');   // the installed .NET: the bundle test copies its two runtimes
const hasDesktopRuntime = existsSync(join(dotnetRoot, 'shared', 'Microsoft.WindowsDesktop.App'));

test('the bundle script refuses a folder with something in it and leaves it as it was', { skip: process.platform !== 'win32' }, () => {
  const folder = mkdtempSync(join(tmpdir(), 'bundle-test-'));
  try {
    writeFileSync(join(folder, 'keep.txt'), 'keep me');
    const run = spawnSync('pwsh', ['-NoProfile', '-File', script, '-Out', folder, '-From', dotnetRoot], { encoding: 'utf8' });
    assert.notEqual(run.status, 0);
    assert.match(run.stdout + run.stderr, /is not empty/);
    assert.deepEqual(readdirSync(folder), ['keep.txt']);
    assert.equal(readFileSync(join(folder, 'keep.txt'), 'utf8'), 'keep me');
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

test('the bundle script needs a source: -Version or -From', { skip: process.platform !== 'win32' }, () => {
  const parent = mkdtempSync(join(tmpdir(), 'bundle-test-'));
  const folder = join(parent, 'runtime');
  try {
    const run = spawnSync('pwsh', ['-NoProfile', '-File', script, '-Out', folder], { encoding: 'utf8' });
    assert.notEqual(run.status, 0);
    assert.match(run.stdout + run.stderr, /Give -Version/);
    assert.equal(existsSync(folder), false, 'nothing is made before the source is known');
  } finally {
    rmSync(parent, { recursive: true, force: true });
  }
});

test('a relative -Out is taken from the PowerShell location, not from the folder of the process', { skip: process.platform !== 'win32' }, () => {
  const where = realpathSync(mkdtempSync(join(tmpdir(), 'bundle-test-')));
  try {
    const command = `Set-Location -LiteralPath $env:BUNDLE_WHERE; & $env:BUNDLE_SCRIPT -Out rel-out -CheckOnly`;
    const run = spawnSync('pwsh', ['-NoProfile', '-NonInteractive', '-Command', command], { encoding: 'utf8', env: { ...process.env, BUNDLE_WHERE: where, BUNDLE_SCRIPT: script } });
    assert.equal(run.status, 0, run.stdout + run.stderr);
    assert.ok(run.stdout.toLowerCase().includes(join(where, 'rel-out').toLowerCase()), run.stdout);
    assert.equal(existsSync(join(where, 'rel-out')), false, '-CheckOnly makes nothing');
  } finally {
    rmSync(where, { recursive: true, force: true });
  }
});

test('the bundle script never uses a link as its output folder', { skip: process.platform !== 'win32' }, () => {
  const parent = realpathSync(mkdtempSync(join(tmpdir(), 'bundle-test-')));
  try {
    const real = join(parent, 'real');
    const link = join(parent, 'link');
    mkdirSync(real);
    symlinkSync(real, link, 'junction');
    const run = spawnSync('pwsh', ['-NoProfile', '-File', script, '-Out', link, '-CheckOnly'], { encoding: 'utf8' });
    assert.notEqual(run.status, 0);
    assert.match(run.stdout + run.stderr, /is a link/);
    rmSync(link, { recursive: false, force: true });   // the link only
    assert.equal(existsSync(real), true);
  } finally {
    rmSync(parent, { recursive: true, force: true });
  }
});

test('both staging scripts demand PowerShell 7', () => {
  for (const name of ['build-studio.ps1', 'build-runtime-bundle.ps1']) {
    assert.match(read(`./${name}`), /^#Requires -Version 7\.0$/m, name);
  }
});

const canMakeBundle =process.platform === 'win32' && hasDesktopRuntime;

test('a bundle made from an installed .NET holds the host and both runtimes, and says which versions', { skip: !canMakeBundle }, () => {
  const parent = mkdtempSync(join(tmpdir(), 'bundle-test-'));
  const folder = join(parent, 'runtime');
  try {
    const run = spawnSync('pwsh', ['-NoProfile', '-File', script, '-Out', folder, '-From', dotnetRoot], { encoding: 'utf8' });
    assert.equal(run.status, 0, run.stdout + run.stderr);
    const info = JSON.parse(readFileSync(join(folder, 'bundle.json'), 'utf8'));
    assert.match(info.runtime, /^9\.\d+\.\d+$/);
    assert.equal(info.platform, 'win-x64');
    const needed = [
      `host/fxr/${info.hostfxr}/hostfxr.dll`,
      `shared/Microsoft.NETCore.App/${info.runtime}/hostpolicy.dll`,
      `shared/Microsoft.WindowsDesktop.App/${info.windowsDesktop}/PresentationFramework.dll`,
    ];
    for (const need of needed) {
      assert.ok(existsSync(join(folder, need)), `${need} is in the bundle`);
    }
  } finally {
    rmSync(parent, { recursive: true, force: true });
  }
});

test('an uninstall removes the runtime bundle through ample, and an update keeps it', () => {
  const wxs = read('./Package.wxs');
  const gate = 'REMOVE=&quot;ALL&quot; AND NOT UPGRADINGPRODUCTCODE';
  // the data of the action is the ample.exe of the package itself, and the action runs only on a real uninstall, before the files are removed
  assert.match(wxs, /<SetProperty Id="RemoveRuntimeBundle" Value="\[INSTALLFOLDER\]ample\.exe"[^>]*Condition="REMOVE=&quot;ALL&quot; AND NOT UPGRADINGPRODUCTCODE"/);
  assert.ok(wxs.includes(`<Custom Action="RemoveRuntimeBundle" Before="RemoveFiles" Condition="${gate}" />`));
  const code = read('./CustomActions/AmpleCa.cs');
  assert.ok(code.includes('"packs remove dotnet-runtime"'));
  assert.ok(code.includes('"ample.exe"'));   // it runs nothing but the ample.exe of the package
});
