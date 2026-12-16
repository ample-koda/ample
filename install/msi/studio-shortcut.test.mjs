// A guard for the Start menu entries of the MSI (Package.wxs cannot be installed outside Windows Installer):
// the studio entry must not belong only to the optional tray hub (issue 303). The source is read as text.
// Run: node --test install/msi/studio-shortcut.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const wxs = readFileSync(fileURLToPath(new URL('./Package.wxs', import.meta.url)), 'utf8').replace(/\r\n/g, '\n');

/** The text of a <Feature Id="..."> element up to its own closing tag (features may nest, so the depth is followed). */
function featureText(id) {
  const start = wxs.indexOf(`<Feature Id="${id}"`);
  assert.ok(start >= 0, `feature ${id} exists`);
  let depth = 0;
  const tags = /<Feature\b|<\/Feature>/g;
  tags.lastIndex = start;
  for (let m = tags.exec(wxs); m; m = tags.exec(wxs)) {
    depth += m[0] === '</Feature>' ? -1 : 1;
    if (depth === 0) return wxs.slice(start, m.index + m[0].length);
  }
  throw new Error(`feature ${id} is not closed`);
}

test('the web feature has one studio entry, and its default target is the ample command (no tray hub needed)', () => {
  const web = featureText('Web');
  const shortcut = web.match(/<Shortcut Id="WebShortcut"[^>]*>/)[0];
  assert.match(shortcut, /Name="AMPLE Web"/);
  assert.match(shortcut, /Target="\[WEBSTART_TARGET\]"[^>]*Arguments="\[WEBSTART_ARGS\]"/);
  assert.match(wxs, /<SetProperty Action="SetWebTargetCli" Id="WEBSTART_TARGET" Value="\[INSTALLFOLDER\]ample\.exe" Sequence="execute" After="CostFinalize" Condition="NOT &amp;Hub=3" \/>/);
  assert.match(wxs, /<SetProperty Id="WEBSTART_TARGET" Value="\[INSTALLFOLDER\]ample\.exe" Sequence="execute" After="CostFinalize" \/>/, 'a build without the hub');
  assert.match(wxs, /<Property Id="WEBSTART_ARGS" Value="open --last" \/>/);
});

test('the core feature cannot be left out (both studios read its spec and docs)', () => {
  assert.match(featureText('Program').split('\n')[0], /AllowAbsent="no"/);
});

test('with the tray hub installed the same entry starts the hub, decided after costing (a component condition is read too early)', () => {
  assert.match(wxs, /<SetProperty Action="SetWebTargetHub" Id="WEBSTART_TARGET" Value="\[HUBFOLDER\]Ample\.Hub\.exe" Sequence="execute" After="CostFinalize" Condition="&amp;Hub=3" \/>/);
  assert.match(wxs, /<SetProperty Action="SetWebArgsHub" Id="WEBSTART_ARGS" Value="--start-main --open-studio" Sequence="execute" After="CostFinalize" Condition="&amp;Hub=3" \/>/);
  // the old design: two entries, one with a component condition on the hub. It installed both. It must not come back.
  assert.doesNotMatch(wxs, /Id="StudioCliShortcut/);
  assert.doesNotMatch(wxs, /<Component [^>]*Condition="[^"]*Hub/);
  assert.doesNotMatch(featureText('Hub'), /<Shortcut /);
});

test('the web entry removes the entries of older versions that a major upgrade may have left (the names of before)', () => {
  const web = featureText('Web');
  for (const name of ['AMPLE studio.lnk', 'AMPLE Web (without tray).lnk', 'AMPLE.lnk']) {
    assert.match(web, new RegExp(`<RemoveFile [^>]*Name="${name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}" On="install"`), name);
  }
  assert.match(web, /<RemoveRegistryValue Root="HKCU" Key="Software\\AMPLE\\msi" Name="menu-studio-cli"/);
  assert.doesNotMatch(web, /<RemoveFile [^>]*Name="AMPLE Web\.lnk"/);
});

test('the Start menu names are AMPLE Web, AMPLE Serendipity and AMPLE Tune-up', () => {
  const names = [...wxs.matchAll(/<Shortcut Id="(\w+)" Name="([^"]+)"/g)].map((m) => `${m[1]}=${m[2]}`);
  assert.ok(names.includes('WebShortcut=AMPLE Web'), names.join('; '));
  assert.ok(names.includes('NativeShortcut=AMPLE Serendipity'), names.join('; '));
  assert.ok(names.includes('SettingsShortcut=AMPLE Tune-up'), names.join('; '));
  assert.ok(!names.some((n) => /beta/i.test(n)), 'no beta in a Start menu name');
});

test('the web entry is a normal per-user component: its marker is the key path and the folder goes on uninstall', () => {
  const block = wxs.slice(wxs.indexOf('<Component Id="WebShortcutComponent"'));
  const component = block.slice(0, block.indexOf('</Component>'));
  assert.match(component, /<RegistryValue Root="HKCU" Key="Software\\AMPLE\\msi" Name="feature-web"[^>]*KeyPath="yes"/);
  assert.match(component, /<RemoveFolder Id="RemoveAmpleMenuFolder3" On="uninstall"/);
});

test('every component, shortcut and folder removal id is used once per build variant', () => {
  const hubBuild = wxs.replace(/<\?else\?>[\s\S]*?<\?endif\?>/g, '').replace(/<\?(if|endif)[^?]*\?>/g, '');
  for (const attribute of ['Component Id', 'Shortcut Id', 'RemoveFolder Id']) {
    const ids = [...hubBuild.matchAll(new RegExp(`<${attribute}="([^"]+)"`, 'g'))].map((m) => m[1]);
    assert.equal(new Set(ids).size, ids.length, `${attribute} values are unique: ${ids.join(', ')}`);
  }
});
