// A guard for the AMPLE setup program (the Burn bundle around the MSI) and the pin of the .NET Desktop Runtime.
// The address of the runtime must come from the one fixed template on Microsoft's host; the pin checks its version, hash and size.
// Run: node --test install/bundle/bundle.test.mjs   (the pwsh cases need PowerShell 7 on the PATH; they are skipped without it)
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync, mkdtempSync, rmSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = fileURLToPath(new URL('.', import.meta.url));
const read = (name) => readFileSync(join(here, name), 'utf8').replace(/\r\n/g, '\n');
const bundle = read('Bundle.wxs');
const pinScript = read('DotNetPin.ps1');

// runs one PowerShell expression after dot-sourcing DotNetPin.ps1; the expression is an argument, never a command line made of text from outside
function pwsh(expression) {
  const script = `. '${join(here, 'DotNetPin.ps1').replaceAll("'", "''")}'; ${expression}`;
  return spawnSync('pwsh', ['-NoProfile', '-NonInteractive', '-Command', script], { encoding: 'utf8' });
}
const hasPwsh = spawnSync('pwsh', ['-NoProfile', '-Command', '1'], { encoding: 'utf8' }).status === 0;

test('the bundle names no address of its own: the runtime address is a build variable', () => {
  const addresses = [...bundle.matchAll(/https?:\/\/[^"\s<]+/g)].map((m) => m[0]);
  assert.deepEqual(addresses.filter((a) => !a.includes('ample-koda.dev')), [], 'only the AMPLE about and help pages are written in the bundle');
  assert.match(bundle, /DownloadUrl="\$\(DotNetUrl\)" Hash="\$\(DotNetSha512\)"/);
  assert.match(bundle, /Size="\$\(DotNetSize\)"/);
});

test('the template is Microsoft\'s own download host, and the metadata address is fixed too', () => {
  assert.match(pinScript, /\$script:DotNetDownloadHost = 'https:\/\/builds\.dotnet\.microsoft\.com'/);
  assert.match(pinScript, /\$script:DotNetMetadataUrl = 'https:\/\/builds\.dotnet\.microsoft\.com\/dotnet\/release-metadata\/9\.0\/releases\.json'/);
  assert.equal((pinScript.match(/https:\/\//g) ?? []).length, 2, 'no other address in the pin code');
});

test('the runtime is installed only on the automatic choice, never with SKIPDOTNET, and it stays installed', () => {
  const exe = /<ExePackage Id="DotNetDesktopRuntime"[^>]*>/.exec(bundle)?.[0] ?? '';
  assert.match(exe, /InstallCondition="DOTNET_CHOICE = &quot;auto&quot; AND NOT SKIPDOTNET"/);
  assert.match(exe, /DetectCondition="DESKTOP9_VERSION &gt;= v\$\(DotNetVersion\)"/);
  assert.match(exe, /PerMachine="yes" Permanent="yes"/);
  assert.match(exe, /Vital="no"/, 'a failed runtime install does not stop AMPLE (the MSI says what is missing)');
  assert.match(bundle, /<Variable Name="DOTNET_CHOICE" Type="string" Value="auto" bal:Overridable="yes" \/>/, 'silent: automatic by default');
  assert.match(bundle, /<Variable Name="SKIPDOTNET" Type="numeric" Value="0" bal:Overridable="yes" \/>/);
  assert.match(bundle, /<netfx:DotNetCoreSearch [^>]*RuntimeType="desktop" Platform="x64" MajorVersion="9" \/>/);
});

test('the theme offers the two choices on the Runtime page, bound to DOTNET_CHOICE', () => {
  const theme = read('AmpleTheme.xml');
  assert.match(theme, /<RadioButtons Name="DOTNET_CHOICE">/);
  assert.match(theme, /Value="auto"[^>]*>#\(loc\.RuntimeAuto\)</);
  assert.match(theme, /Value="self"[^>]*>#\(loc\.RuntimeSelf\)</);
  const strings = read('AmpleTheme.wxl');
  assert.match(strings, /Install or update the \.NET Desktop Runtime automatically \(recommended\)/);
  assert.match(strings, /I manage \.NET myself/);
});

test('the pin is refused until it is filled, and every field is checked', { skip: !hasPwsh && 'pwsh is not on the PATH' }, () => {
  const folder = mkdtempSync(join(tmpdir(), 'ample-pin-'));
  try {
    const file = join(folder, 'pin.json');
    const tryPin = (pin) => {
      writeFileSync(file, JSON.stringify(pin));
      return pwsh(`(Read-DotNetPin '${file.replaceAll("'", "''")}').Url`);
    };
    const good = { version: '9.0.11', sha512: 'a'.repeat(128), size: 60 * 1024 * 1024 };
    const ok = tryPin(good);
    assert.equal(ok.status, 0, ok.stderr);
    assert.equal(ok.stdout.trim(), 'https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/9.0.11/windowsdesktop-runtime-9.0.11-win-x64.exe');
    for (const bad of [
      { ...good, version: '' },
      { ...good, version: '8.0.11' },
      { ...good, version: '9.0.11/../../evil' },
      { ...good, version: '9.0.11\n' },
      { ...good, sha512: 'a'.repeat(127) },
      { ...good, sha512: 'g'.repeat(128) },
      { ...good, sha512: 'a'.repeat(128) + '\n' },
      { ...good, size: 1000 },
      { ...good, url: 'https://evil.example/x.exe' },   // an address in the file is ignored, not used
    ]) {
      const run = tryPin(bad);
      if (bad.url) {
        assert.equal(run.status, 0, run.stderr);
        assert.doesNotMatch(run.stdout, /evil/);
      } else {
        assert.notEqual(run.status, 0, `refused: ${JSON.stringify(bad)}`);
      }
    }
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

test('the committed pin is either empty (the bundle then refuses to build) or complete', () => {
  const pin = JSON.parse(read('dotnet-runtime.json'));
  if (!pin.version) return assert.deepEqual([pin.sha512, pin.size], ['', 0], 'a pin without a version has no hash and no size');
  assert.match(pin.version, /^9\.0\.\d{1,3}$/);
  assert.match(pin.sha512, /^[0-9A-F]{128}$/);
  assert.ok(pin.size > 10 * 1024 * 1024);
});
