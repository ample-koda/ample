// DetectDesktopRuntime (the custom action that sets HUB_RUNTIME) must count the runtime bundle next to the programs, as Ample.Setup does:
// an update of an install that has the bundle and no installed .NET must not show "does not have the .NET 9 Desktop Runtime yet" on the last page.
// The action runs inside Windows Installer, so this test reads the source of the action; the behaviour itself needs an MSI build and a machine without .NET 9.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const source = fs.readFileSync(path.join(here, 'CustomActions', 'AmpleCa.cs'), 'utf8');
const wizard = fs.readFileSync(path.join(here, '..', '..', 'src', 'Ample.Setup', 'Wizard.cs'), 'utf8');

function actionBody() {
  const start = source.indexOf('public static ActionResult DetectDesktopRuntime');
  assert.ok(start > 0, 'DetectDesktopRuntime was not found');
  const end = source.indexOf('private static bool IsNine', start);
  assert.ok(end > start, 'the end of DetectDesktopRuntime was not found');
  return source.slice(start, end);
}

test('the detection of the .NET runtime also counts the runtime bundle of the install folder', () => {
  const body = actionBody();
  assert.match(body, /session\["INSTALLFOLDER"\]/);
  assert.match(body, /"runtime",\s*"bundle\.json"/);
  assert.match(body, /ok = true/);
});

test('the bundle is looked for only when no installed runtime was found, and the registry and the shared folder still come first', () => {
  const body = actionBody();
  const registry = body.indexOf('SOFTWARE\\dotnet\\Setup');
  const shared = body.indexOf('"shared"');
  const bundle = body.indexOf('bundle.json');
  assert.ok(registry >= 0 && shared > registry && bundle > shared, 'order: registry, then the shared folder, then the bundle');
});

test('Ample.Setup counts the bundle by the same file', () => {
  assert.match(wizard, /"runtime",\s*"bundle\.json"/);
});
