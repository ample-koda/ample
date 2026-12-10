// A guard for the features of the MSI (owner decision Z130: one MSI with Core, Web and Native; at least one studio must stay).
// Windows Installer cannot run here, so the sources are read as text, and the condition of StudioCheck.wxi is evaluated
// for every case that matters by turning it into a JavaScript expression.
// Run: node --test install/msi/features.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const read = (name) => readFileSync(new URL(`./${name}`, import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const wxs = read('Package.wxs');
const ui = read('AmpleUI.wxs');
const check = read('StudioCheck.wxi');
const buildMsi = read('build-msi.ps1');
const buildStudio = read('build-studio.ps1');

/** The condition text of StudioCheck.wxi for a build with or without the native Studio. */
function studioChosen(hasNative) {
  const branches = check.split('<?else?>');
  const part = hasNative ? branches[0] : branches[1];
  const m = /<\?define StudioChosen = "([^"]+)" \?>/.exec(part);
  assert.ok(m, 'StudioChosen is defined in both branches');
  return m[1];
}

/** Evaluates an MSI condition made of &F=n, !F=n, NOT, AND, OR and parentheses; action and installed hold the feature states. */
function evaluate(condition, action, installed) {
  const js = condition
    .replace(/&(\w+)=(-?\d+)/g, (_, f, n) => `(action.${f} === ${n})`)
    .replace(/!(\w+)=(-?\d+)/g, (_, f, n) => `(installed.${f} === ${n})`)
    .replace(/\bAND\b/g, '&&').replace(/\bOR\b/g, '||').replace(/\bNOT\b/g, '!');
  assert.match(js, /^[\s()!&|.=\w-]+$/, `only the expected pieces are left: ${js}`);
  return Function('action', 'installed', `return ${js};`)(action, installed);
}

const LOCAL = 3, ABSENT = 2, NONE = -1;

test('the rule keeps at least one studio in every case of a first install, a change and a repair', () => {
  const rule = studioChosen(true);
  const fresh = { Web: ABSENT, Native: ABSENT };
  assert.equal(evaluate(rule, { Web: LOCAL, Native: LOCAL }, fresh), true);
  assert.equal(evaluate(rule, { Web: LOCAL, Native: NONE }, fresh), true);
  assert.equal(evaluate(rule, { Web: NONE, Native: LOCAL }, fresh), true);
  assert.equal(evaluate(rule, { Web: NONE, Native: NONE }, fresh), false, 'a first install of the core alone is refused');
  const both = { Web: LOCAL, Native: LOCAL };
  assert.equal(evaluate(rule, { Web: NONE, Native: NONE }, both), true, 'a repair keeps both');
  assert.equal(evaluate(rule, { Web: ABSENT, Native: NONE }, both), true, 'removing one keeps the other');
  assert.equal(evaluate(rule, { Web: ABSENT, Native: ABSENT }, both), false, 'removing both is refused');
  const webOnly = { Web: LOCAL, Native: ABSENT };
  assert.equal(evaluate(rule, { Web: ABSENT, Native: LOCAL }, webOnly), true, 'switching from web to native');
  assert.equal(evaluate(rule, { Web: ABSENT, Native: NONE }, webOnly), false, 'removing the only studio is refused');
});

test('without the native Studio in the build, the web studio is the one that must stay', () => {
  const rule = studioChosen(false);
  assert.doesNotMatch(rule, /Native/);
  assert.equal(evaluate(rule, { Web: LOCAL }, { Web: ABSENT }), true);
  assert.equal(evaluate(rule, { Web: NONE }, { Web: ABSENT }), false);
});

test('the wizard and the silent install use the same rule, from the same file', () => {
  assert.match(wxs, /<\?include StudioCheck\.wxi \?>/);
  assert.match(ui, /<\?include StudioCheck\.wxi \?>/);
  assert.doesNotMatch(wxs + ui, /&amp;Web=3 OR/, 'no copy of the rule is written out by hand');
});

test('a silent install without a studio is refused after costing, an uninstall never', () => {
  assert.match(wxs, /<CustomAction Id="NeedOneStudio" Error="!\(loc\.NeedOneStudio\)" \/>/);
  const custom = /<Custom Action="NeedOneStudio"[^>]*\/>/.exec(wxs)?.[0] ?? '';
  assert.match(custom, /After="CostFinalize"/);
  assert.match(custom, /NOT \(REMOVE~=&quot;ALL&quot;\)/);
  assert.match(custom, /NOT \(\$\(StudioChosen\)\)/);
});

test('the feature page does not go on without a studio: Next is disabled and its NewDialog has the rule', () => {
  const next = /<Control Id="Next"[^>]*>/.exec(ui.slice(ui.indexOf('<Dialog Id="AmpleCustomizeDlg"')))?.[0] ?? '';
  assert.match(next, /DisableCondition="NOT \(\$\(StudioChosen\)\)"/);
  assert.match(next, /EnableCondition="\$\(StudioChosen\)"/);
  assert.match(ui, /<Publish Dialog="AmpleCustomizeDlg" Control="Next" Event="NewDialog" Value="VerifyReadyDlg" Order="2" Condition="\$\(StudioChosen\)" \/>/);
  assert.match(ui, /<Publish Dialog="AmpleCustomizeDlg" Control="Next" Event="SpawnDialog" Value="AmpleNeedStudioDlg" Order="1" Condition="NOT \(\$\(StudioChosen\)\)" \/>/);
  assert.doesNotMatch(ui, /Value="CustomizeDlg"/, 'no way leads to the stock page, which would go on without the check');
  assert.match(wxs, /<UIRef Id="WixUI_AmpleFeatureTree" \/>/);
  assert.doesNotMatch(wxs, /WixUI_FeatureTree"/);
  assert.match(buildMsi, /\(Join-Path \$here 'Package\.wxs'\) \(Join-Path \$here 'AmpleUI\.wxs'\)/, 'the build compiles the custom UI');
});

test('the native Studio is a feature of its own, in the install folder, with a Start menu entry', () => {
  const native = wxs.slice(wxs.indexOf('<Feature Id="Native"'), wxs.indexOf('</Feature>', wxs.indexOf('<Feature Id="Native"')));
  assert.match(native, /<Files Include="\$\(StudioDir\)\\\*\*" Directory="INSTALLFOLDER" \/>/);
  assert.match(native, /<Shortcut Id="NativeShortcut"[^>]*Target="\[INSTALLFOLDER\]Ample\.Serendipity\.exe"/);
  assert.match(native, /<RegistryValue Root="HKCU" Key="Software\\AMPLE\\msi" Name="menu-native"[^>]*KeyPath="yes"/);
  assert.doesNotMatch(native, /AllowAbsent="no"/);
  const web = wxs.slice(wxs.indexOf('<Feature Id="Web"'));
  assert.match(web, /<Files Include="\$\(SourceDir\)\\web\\\*\*" Directory="WEBFOLDER" \/>/);
  assert.match(wxs, /<Exclude Files="\$\(SourceDir\)\\web\\\*\*" \/>/, 'the core does not install the web studio too');
});

test('the LAME dll ships next to the Studio and the package has its licence (Z128)', () => {
  assert.match(buildStudio, /'libmp3lame\.64\.dll'/);
  assert.match(buildStudio, /--no-self-contained/);
  assert.doesNotMatch(buildStudio, /PublishSingleFile=true/, 'a single file would hide the dll the person may replace');
  assert.match(buildMsi, /foreach \(\$need in 'Ample\.Serendipity\.exe', 'libmp3lame\.64\.dll', 'NAudio\.Lame\.dll'\)/);
  const licences = readFileSync(new URL('../../LICENSES/lgpl-2.1.txt', import.meta.url), 'utf8');
  assert.match(licences, /GNU LESSER GENERAL PUBLIC LICENSE/);
  const notices = readFileSync(new URL('../../THIRD-PARTY-NOTICES.md', import.meta.url), 'utf8');
  assert.match(notices, /libmp3lame\.64\.dll/);
});

test('a Studio file that the core has too must be the same file, or the build stops', () => {
  assert.match(buildMsi, /Get-FileHash -LiteralPath \$inCore/);
  assert.match(buildMsi, /throw "The Studio has a file '\$relative' that the program has too, with other content/);
  assert.match(buildMsi, /Refusing a link in the Studio folder/);
});

test('the rename to AMPLE Serendipity keeps the product and the shortcut component, and gives the shortcut the program\'s AppUserModelID', () => {
  // an update replaces the old product only with the same UpgradeCode; a new component Guid would leave the old Start-menu entry behind
  assert.match(wxs, /<Package Name="AMPLE"[^>]*UpgradeCode="6f1d0a52-8a5e-4c43-9d1b-3c2f7e8b9a10"/);
  assert.match(wxs, /<Component Id="NativeShortcutComponent" Directory="AmpleMenuFolder" Guid="a9a3eeab-3938-4e87-8bc2-a6f0f627bd0b">/);
  const native = wxs.slice(wxs.indexOf('<Feature Id="Native"'), wxs.indexOf('</Feature>', wxs.indexOf('<Feature Id="Native"')));
  assert.match(native, /<Feature Id="Native" Title="AMPLE Serendipity, the Windows studio"/);
  assert.match(native, /<Shortcut Id="NativeShortcut" Name="AMPLE Serendipity \(beta\)"/);
  assert.match(native, /<ShortcutProperty Key="System\.AppUserModel\.ID" Value="AMPLE\.Serendipity" \/>/);
  const identity = readFileSync(new URL('../../src/Ample.Serendipity/AppIdentity.cs', import.meta.url), 'utf8');
  assert.match(identity, /public const string Id = "AMPLE\.Serendipity";/);
  assert.doesNotMatch(native, /alpha/i);
});
