// Generates the snippets of the VS Code extension from the templates in spec/ (its grammar comes from tools/gen-highlighting.mjs).
// Run: node ample/tools/gen-editor-assets.mjs [--check]   (--check fails when the committed files are out of date)
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const readJson = (...p) => JSON.parse(fs.readFileSync(path.join(root, ...p), 'utf8'));
// templates the tree marks as not shipped ('!' lines of release-paths.txt) are left out, as in the help (src/Ample.Docs/ShippedFiles.cs)
const releasePaths = fs.existsSync(path.join(root, 'release-paths.txt')) ? fs.readFileSync(path.join(root, 'release-paths.txt'), 'utf8').split(/\r?\n/) : [];
const notShipped = releasePaths.map((l) => l.trim()).filter((l) => l.startsWith('!')).map((l) => l.slice(1));
const shipped = (rel) => !notShipped.some((p) => (p.endsWith('/') ? rel.startsWith(p) : rel === p));
const templateFiles = fs.readdirSync(path.join(root, 'spec', 'templates')).filter((f) => f.endsWith('.json') && shipped('spec/templates/' + f));
const templates = templateFiles.map((f) => readJson('spec', 'templates', f)).sort((a, b) => a.id.localeCompare(b.id));

const snippets = Object.fromEntries(templates.map((t) => {
  // as the editor does when it adds a block (TemplateSpec.NewLines): not a parameter whose default is empty (an empty text or phonemes line is an error) and not one marked "unwritten"
  const params = t.parameters.filter((p) => String(p.default).length > 0 && p.unwritten !== true).map((p, i) => `  ${p.name} \${${i + 2}:${String(p.default).replace(/[\\$}]/g, '\\$&')}}`);
  return [t.title || t.id, { prefix: [t.id], description: t.description || t.title, body: [`${t.id} \${1:${t.id}} {`, ...params, '}', '$0'] }];
}));

// two short snippets for the speech block next to the generic one: a sentence, and one word per note (the shapes that the docs teach)
Object.assign(snippets, {
  'Speech: say a sentence': {
    prefix: ['speech-text'],
    description: 'A speech block that says one sentence',
    body: ['speech ${1:voice} at ${2:1} for ${3:1} {', '  text "${4:I am a robot.}"', '}', '$0'],
  },
  'Speech: one word per note': {
    prefix: ['speech-words'],
    description: 'A speech block that says one word on every note of a Notes block',
    body: [
      'speech ${1:voice} at ${2:1} for ${3:2} {',
      '  mode "words"',
      '  text "${4:Get down get funky}"',
      '  duration_policy "${5|natural,gate,fit|}"',
      '  gain 12',
      '  from ${6:tune}.notes -> notes',
      '}',
      '$0',
    ],
  },
  // tail: a block that runs past its last note on purpose (a ring-out); AMP2049 counts it and for auto adds it
  'Tail: ring out past the notes': {
    prefix: ['tail'],
    description: 'This block runs on past its last note on purpose (a ring-out): bars, beats, s or ms',
    body: ['tail ${1|1bar,2beats,500ms|}', '$0'],
  },
});

const outputs = [
  [path.join(root, 'editors', 'vscode', 'snippets', 'amplet.code-snippets'), snippets],
];

const check = process.argv.includes('--check');
let bad = 0;
for (const [file, data] of outputs) {
  const text = `${JSON.stringify(data, null, 2)}\n`;
  if (check) {
    const have = fs.existsSync(file) ? fs.readFileSync(file, 'utf8').replace(/\r\n/g, '\n') : null;
    if (have !== text) { console.error(`${path.relative(root, file)} is out of date; run node ample/tools/gen-editor-assets.mjs`); bad++; }
  } else {
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(file, text);
    console.log(`wrote ${path.relative(root, file)}`);
  }
}
process.exit(bad ? 1 : 0);
