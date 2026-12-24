// The file types the MSI registers for the tracker (plan/tracker, test P-08): a .ampletracker opens in AMPLE Serendipity, the five module types only list it under
// "Open with", nothing is asked, and an uninstall takes away what was written. Windows Installer cannot run here, so the source is read as text.
// Run: node --test install/msi/file-types.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const read = (name) => readFileSync(new URL(name, import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const wxs = read('Package.wxs');
const between = (text, from, to) => text.slice(text.indexOf(from), text.indexOf(to, text.indexOf(from)) + to.length);
const native = between(wxs, '<Feature Id="Native"', '</Feature>');
const part = between(native, '<Component Id="TrackerTypesComponent"', '</Component>');
const attribute = (tag, name) => new RegExp(` ${name}="([^"]*)"`).exec(tag)?.[1];

/** Every value the component writes: { key, name, value }, with the keys of a RegistryKey in front. */
function values() {
  const found = [];
  let outer = '';
  for (const [tag] of part.matchAll(/<\/?Registry(?:Key|Value)[^>]*>/g)) {
    if (tag.startsWith('</')) outer = '';
    else if (tag.startsWith('<RegistryKey')) outer = attribute(tag, 'Key');
    else found.push({ key: [outer, attribute(tag, 'Key')].filter(Boolean).join('\\'), name: attribute(tag, 'Name') ?? '', value: attribute(tag, 'Value'), tag });
  }
  return found;
}

const modules = ['.mod', '.s3m', '.xm', '.it', '.mptm'];
const open = '&quot;[INSTALLFOLDER]Ample.Serendipity.exe&quot; &quot;%1&quot;';

test('P-08 a .ampletracker opens in the Studio', () => {
  const at = (key, name = '') => values().find((v) => v.key === `Software\\Classes\\${key}` && v.name === name)?.value;
  assert.equal(at('.ampletracker'), 'AMPLE.Tracker.1');
  assert.equal(at('.ampletracker\\OpenWithProgids', 'AMPLE.Tracker.1'), '');
  assert.equal(at('AMPLE.Tracker.1\\shell\\open\\command'), open);
  assert.equal(at('AMPLE.Module.1\\shell\\open\\command'), open);
});

test('P-08 a module keeps the program that opens it and lists AMPLE under Open with', () => {
  for (const type of modules) {
    const own = values().filter((v) => v.key.startsWith(`Software\\Classes\\${type}`));
    assert.deepEqual(own.map((v) => [v.key, v.name]), [[`Software\\Classes\\${type}\\OpenWithProgids`, 'AMPLE.Module.1']], type);
  }
  // no other type is touched, and nothing writes the choice a person made in Explorer
  const types = new Set(values().map((v) => /^Software\\Classes\\(\.[^\\]+)/.exec(v.key)?.[1]).filter(Boolean));
  assert.deepEqual([...types].sort(), ['.ampletracker', ...modules].sort());
  assert.doesNotMatch(part, /UserChoice|FileExts|HKLM|HKMU/);
});

test('P-08 an update keeps the types and an uninstall removes them', () => {
  // the component is in the feature of the Studio, with a fixed Guid: an update that keeps the Studio keeps it, and removing the Studio removes the values it wrote
  assert.match(part, /Guid="2c7e5b14-9d36-4b0f-8a61-f4d2c1957e3a"/);
  assert.equal([...part.matchAll(/KeyPath="yes"/g)].length, 1);
  assert.doesNotMatch(part, /Permanent="yes"|NeverOverwrite="yes"/);
  assert.equal([...part.matchAll(/ Root="([^"]+)"/g)].every((m) => m[1] === 'HKCU'), true);
});

test('P-08 the setup asks nothing about file types', () => {
  assert.doesNotMatch(read('AmpleUI.wxs'), /file type|TrackerTypes|associat/i);
});

test('P-08 the Studio takes the file it is started with', () => {
  assert.match(read('../../src/Ample.Serendipity/App.xaml.cs'), /StudioStart\.Of\(e\.Args\)/);
});

test('P-08 the deb brings the type of a .ampletracker and names no program', () => {
  assert.match(read('../../tools/build-deb.sh'), /usr\/share\/mime\/packages\/ample-koda\.xml/);
  assert.match(read('../../tools/ample-koda-mime.xml'), /<glob pattern="\*\.ampletracker"\/>/);
  assert.doesNotMatch(read('../../tools/build-deb.sh'), /\.desktop/);
});
