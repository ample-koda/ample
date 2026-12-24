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

test('the feature tree says why Next is grey, in the same words as the dialog that appears when it is pressed anyway', () => {
  assert.match(ui, /<Control Id="Reason" Type="Text"[^>]*Text="!\(loc\.AmpleNeedStudio\)" HideCondition="\$\(StudioChosen\)"/);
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
  assert.match(native, /<Shortcut Id="NativeShortcut" Name="AMPLE Serendipity"/);
  assert.match(native, /<ShortcutProperty Key="System\.AppUserModel\.ID" Value="AMPLE\.Serendipity" \/>/);
  const identity = readFileSync(new URL('../../src/Ample.Serendipity/AppIdentity.cs', import.meta.url), 'utf8');
  assert.match(identity, /public const string Id = "AMPLE\.Serendipity";/);
  assert.doesNotMatch(native, /alpha/i);
});

// ---- the page of an update or a change (AmpleUpdateDlg): installed parts are ticked and grey, a new part can be added, one studio must stay ----
const state = read('FeatureState.wxi');
function define(name, hasNative) {
  const part = hasNative ? state.split('<?else?>')[0] : state.split('<?else?>')[1] ?? state;
  const m = new RegExp(`<\\?define ${name} = "([^"]+)" \\?>`).exec(part) ?? new RegExp(`<\\?define ${name} = "([^"]+)" \\?>`).exec(state);
  assert.ok(m, `${name} is defined`);
  return m[1];
}
/** Evaluates a condition of property names (truthy when set), = 1, NOT, AND, OR. */
function props(condition, set) {
  const js = condition.replace(/\b([A-Z][A-Z_0-9]+)\s*=\s*1\b/g, (_, p) => `(p.${p} === '1')`)
    .replace(/\b([A-Z][A-Z_0-9]+)\b(?!\s*===)/g, (m, p) => (['AND', 'OR', 'NOT'].includes(p) ? m : `!!p.${p}`))
    .replace(/\bAND\b/g, '&&').replace(/\bOR\b/g, '||').replace(/\bNOT\b/g, '!');
  return Function('p', `return ${js};`)(set);
}

test('an installed part is told by its marker, and an older version by its Start menu markers', () => {
  const web = define('WebWas', true);
  assert.equal(props(web, {}), false);
  assert.equal(props(web, { WEB_MARK: '#1' }), true);
  assert.equal(props(web, { WEB_MENU: '#1' }), true, 'a version before the web marker');
  assert.equal(props(web, { WEB_MENU2: '#1' }), true, 'a version with the hub entry only');
  assert.equal(props(define('NativeWas', true), { NATIVE_MARK: '#1' }), true);
  assert.equal(props(define('NativeWas', true), { WEB_MARK: '#1' }), false);
});

test('the update page needs one studio ticked: installed web alone is enough, nothing ticked is not', () => {
  for (const hasNative of [true, false]) {
    const rule = define('UpdateStudioChosen', hasNative);
    assert.equal(props(rule, {}), false);
    assert.equal(props(rule, { WEB_SEL: '1' }), true);
    assert.equal(props(rule, { NATIVE_SEL: '1' }), hasNative);
  }
});

test('the update page greys what is installed, adds what is ticked, and its Next button needs a studio', () => {
  const dlg = ui.slice(ui.indexOf('<Dialog Id="AmpleUpdateDlg"'), ui.indexOf('</Dialog>', ui.indexOf('<Dialog Id="AmpleUpdateDlg"')));
  assert.match(dlg, /<Control Id="Web" Type="CheckBox"[^>]*Property="WEB_SEL"[^>]*DisableCondition="\$\(WebWas\)"/);
  assert.match(dlg, /<Control Id="Native" Type="CheckBox"[^>]*Property="NATIVE_SEL"[^>]*DisableCondition="\$\(NativeWas\)"/);
  // a control condition is read again only after a control event, so it must not depend on the web box
  assert.match(dlg, /<Control Id="Autostart" Type="CheckBox"[^>]*Property="AUTOSTART_SEL"[^>]*DisableCondition="\$\(AutostartWas\)"/);
  assert.match(dlg, /<Control Id="Next"[^>]*DisableCondition="NOT \(\$\(UpdateStudioChosen\)\)"/);
  assert.match(dlg, /<Control Id="Reason"[^>]*HideCondition="\$\(UpdateStudioChosen\)"/);
  // an installed part is ticked before the page shows
  for (const p of ['WEB_SEL', 'NATIVE_SEL']) assert.match(wxs, new RegExp(`<SetProperty Id="${p}" Value="1" Sequence="ui" After="AppSearch"`));
  // Next names every part (a major upgrade installs the new product as a fresh one): ticked parts are added, the others removed
  for (const f of ['Web', 'Native', 'HubAutostart']) {
    assert.match(ui, new RegExp(`<Publish Dialog="AmpleUpdateDlg" Control="Next" Event="AddLocal" Value="${f}"`), `AddLocal ${f}`);
    assert.match(ui, new RegExp(`<Publish Dialog="AmpleUpdateDlg" Control="Next" Event="Remove" Value="${f}"`), `Remove ${f}`);
  }
  assert.match(ui, /Event="AddLocal" Value="Hub" Order="4" Condition="WEB_SEL = 1"/, 'adding the web studio adds its hub');
  assert.match(ui, /Control="Next" Event="NewDialog" Value="VerifyReadyDlg" Order="12" Condition="\$\(UpdateStudioChosen\)"/);
});

test('an update goes to the check box page, a first install to the tree, and Change leads to the check box page', () => {
  assert.match(ui, /Dialog="LicenseAgreementDlg" Control="Next" Event="NewDialog" Value="AmpleCustomizeDlg"[^>]*AND NOT WIX_UPGRADE_DETECTED/);
  assert.match(ui, /Dialog="LicenseAgreementDlg" Control="Next" Event="NewDialog" Value="AmpleUpdateDlg"[^>]*AND WIX_UPGRADE_DETECTED/);
  assert.match(ui, /Control="ChangeButton" Event="NewDialog" Value="AmpleUpdateDlg"/);
  assert.match(ui, /Dialog="VerifyReadyDlg" Control="Back" Event="NewDialog" Value="AmpleUpdateDlg"/);
});

test('the web marker is the key path of the web entry, and the tray autostart is read from the Run value', () => {
  const web = wxs.slice(wxs.indexOf('<Feature Id="Web"'));
  assert.match(web.slice(0, web.indexOf('</Component>')), /Name="feature-web"[^>]*KeyPath="yes"/);
  assert.match(wxs, /<RegistrySearch Id="AutostartMark" Root="HKCU" Key="Software\\Microsoft\\Windows\\CurrentVersion\\Run" Name="AMPLE Hub"/);
});

test('the VLC plugin is an optional feature that adds its folder to the user\'s VLC_PLUGIN_PATH and takes only that folder away', () => {
  const vlc = wxs.slice(wxs.indexOf('<Feature Id="VlcPlugin"'), wxs.indexOf('</Feature>', wxs.indexOf('<Feature Id="VlcPlugin"')));
  assert.match(vlc, /Level="2"/, 'off by default');
  assert.match(vlc, /Title="VLC plugin \(alpha\)"/);
  assert.match(vlc, /<Files Include="\$\(VlcDir\)\\\*\*" Directory="VLCFOLDER" \/>/);
  const env = /<Environment Id="VlcPluginPath"[^>]*\/>/.exec(vlc)?.[0] ?? '';
  // Part="last" appends to the value another program set; Permanent="no" removes only this part at an uninstall; System="no" is the user's own variable
  assert.match(env, /Name="VLC_PLUGIN_PATH"/);
  assert.match(env, /Value="\[VLCFOLDER\]plugins"/);
  assert.match(env, /Action="set"/);
  assert.match(env, /Part="last"/);
  assert.match(env, /Separator=";"/);
  assert.match(env, /System="no"/);
  assert.match(env, /Permanent="no"/);
  assert.match(wxs, /<\?if \$\(HasVlc\) = 1\?>\s*<!-- The VLC plugin/);
  assert.match(ui, /Event="AddLocal" Value="VlcPlugin"[^>]*Condition="VLC_SEL = 1"/);
  assert.match(ui, /Event="Remove" Value="VlcPlugin"[^>]*Condition="NOT VLC_SEL"/);
  // once installed, an update shows it ticked and grey with the note, so it cannot be taken away there (Windows "Apps > Uninstall" removes it)
  assert.match(ui, /<Control Id="Vlc" Type="CheckBox"[^>]*Property="VLC_SEL"[^>]*DisableCondition="\$\(VlcWas\)"/);
  assert.match(ui, /<Control Id="VlcNote" Type="Text"[^>]*Text="!\(loc.AmpleUpdateInstalled\)" HideCondition="NOT \(\$\(VlcWas\)\)"/);
  assert.match(wxs, /<SetProperty Id="VLC_SEL" Value="1" Sequence="ui" After="AppSearch" Condition="\$\(VlcWas\)" \/>/);
  assert.match(buildMsi, /-d "HasVlc=\$hasVlc" -d "VlcDir=\$vlcSource"/);
  assert.match(buildMsi, /Refusing a link in the VLC plugin folder/);
  const buildVlc = read('build-vlc.ps1');
  for (const target of ['vlc3-x64', 'vlc3-x86', 'vlc4-x64']) assert.match(buildVlc, new RegExp(`'${target}'`));
});

// security finding 179: the elevated copy of the Tune-up copies only files whose checksum is inside the program, so the MSI must be built with that list
test('the wizard in the MSI is built with the checksums of the plugin, spec and docs', () => {
  const list = read('ElevatedFiles.ps1');
  for (const part of ["As = 'spec'", "As = 'docs'", "As = 'vlc-plugin'", 'SHA256', '$file.Length']) assert.ok(list.includes(part), part);
  const staged = buildMsi.indexOf('$hasVlc = 1'), made = buildMsi.indexOf('Get-ElevatedFileList $source $vlcSource');
  const built = buildMsi.indexOf('-p:ElevatedFiles=$list'), packed = buildMsi.indexOf("(Join-Path $here 'Package.wxs')");
  assert.ok(staged > 0 && staged < made && made < built && built < packed, 'staged, listed, built and packed in that order');
  const project = readFileSync(new URL('../../src/Ample.Setup/Ample.Setup.csproj', import.meta.url), 'utf8');
  assert.match(project, /EmbeddedResource Include="\$\(ElevatedFiles\)" LogicalName="Ample\.Setup\.elevated-files\.txt"/);
});
