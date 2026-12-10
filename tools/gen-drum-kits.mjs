// Makes the built-in kit tables from spec/drum-kits.json: src/Ample.Audio/Engine/DrumKits.Table.cs, src/Ample.Language/DrumKitCatalog.Names.cs (C#)
// and web/lib/drum-kits-table.mjs (browser). node tools/gen-drum-kits.mjs writes them; --check exits 1 when a generated file differs from what the source gives.
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { resolve } from 'node:path';

const root = fileURLToPath(new URL('..', import.meta.url));
export const files = {
  cs: root + 'src/Ample.Audio/Engine/DrumKits.Table.cs',
  names: root + 'src/Ample.Language/DrumKitCatalog.Names.cs',
  mjs: root + 'web/lib/drum-kits-table.mjs',
};
const quote = (text) => JSON.stringify(text);   // a JSON string is a valid C# and JavaScript string literal for these texts
const linesOf = (voice) => (Array.isArray(voice) ? voice : [voice]);
const WORD = /^[a-z0-9][a-z0-9.-]*$/;

/** Reads and checks the source. */
export function readSource(path = root + 'spec/drum-kits.json') {
  const doc = JSON.parse(readFileSync(path, 'utf8'));
  if (!Array.isArray(doc.order) || doc.order.length === 0) throw new Error('drum-kits.json: order is missing');
  for (const name of doc.order) {
    const kit = doc.kits[name];
    if (!kit || typeof kit.gainDb !== 'number' || !kit.voices || Object.keys(kit.voices).length === 0) throw new Error(`drum-kits.json: kit ${name} is incomplete`);
    const checkVoices = (voices, where) => {
      for (const [voice, text] of Object.entries(voices)) {
        if (!/^[a-z][a-z0-9-]*$/.test(voice) || linesOf(text).some((l) => typeof l !== 'string' || l.trim() === '' || /[\r\n]/.test(l))) {
          throw new Error(`drum-kits.json: ${where}/${voice} is not valid`);
        }
        if (!Object.hasOwn(kit.voices, voice)) throw new Error(`drum-kits.json: ${where} names the voice ${voice}, which the kit does not have`);
      }
    };
    checkVoices(kit.voices, name);
    // names: each with versions in order; a version replaces the voices it lists; byAmple: the name of each ample N (no name written)
    const names = Object.entries(kit.names ?? {});
    if (names.length === 0 || !kit.byAmple || Object.keys(kit.byAmple).length === 0) throw new Error(`drum-kits.json: kit ${name} needs names and byAmple`);
    for (const [n, entry] of names) {
      if (!WORD.test(n) || n === 'version' || Object.hasOwn(kit.voices, n) || !Array.isArray(entry.versions) || entry.versions.length === 0) {
        throw new Error(`drum-kits.json: the name ${name} ${n} is not valid`);
      }
      const seen = new Set();
      for (const v of entry.versions) {
        if (typeof v.version !== 'string' || !WORD.test(v.version) || seen.has(v.version)) throw new Error(`drum-kits.json: a version of ${name} ${n} is not valid`);
        if (v.ample !== undefined && !Number.isInteger(v.ample)) throw new Error(`drum-kits.json: ${name} ${n} ${v.version}: ample is a whole number`);
        seen.add(v.version);
        checkVoices(v.voices ?? {}, `${name} ${n} ${v.version}`);
      }
    }
    for (const [n, named] of Object.entries(kit.byAmple)) {
      if (!/^[1-9][0-9]*$/.test(n) || !Object.hasOwn(kit.names, named)) throw new Error(`drum-kits.json: byAmple ${n} of ${name} is not valid`);
    }
  }
  if (Object.keys(doc.kits).length !== doc.order.length) throw new Error('drum-kits.json: a kit is not in order');
  return doc;
}

const NOTE = 'Made by node tools/gen-drum-kits.mjs from spec/drum-kits.json; do not edit.';
const versionsOf = (kit) => Object.entries(kit.names).flatMap(([n, e]) => e.versions.map((v) => [n, v]));

function csVoice(out, indent, voice, text) {
  const parts = linesOf(text);
  if (parts.length === 1) out.push(`${indent}[${quote(voice)}] = ${quote(parts[0])},`);
  else {
    out.push(`${indent}[${quote(voice)}] = string.Join('\\n',`, `${indent}[`);
    parts.forEach((l, i) => out.push(`${indent}    ${quote(l)}${i < parts.length - 1 ? ',' : ''}`));
    out.push(`${indent}]),`);
  }
}

/** The C# file of the voices. */
export function csharp(doc) {
  const out = [`// ${NOTE}`, 'namespace Ample.Audio.Engine;', '', 'public static partial class DrumKits', '{'];
  out.push('    /// <summary>The folder of the installed packs that <see cref="Rusty"/> names (found as every other <c>pack:</c> folder is).</summary>');
  out.push(`    public const string RustyFolder = ${quote(doc.rusty.folder)};`, '');
  out.push('    /// <summary>The gain of the Big Rusty samples in dB, applied when the kit plays: the pack files stay as they were fetched.</summary>');
  out.push(`    public const double RustyGainDb = ${doc.rusty.gainDb};`, '');
  out.push('    /// <summary>The gain of a table kit in dB, so that every built-in kit plays about as loud as the others for the same groove.</summary>');
  out.push('    public static readonly IReadOnlyDictionary<string, double> KitGainDb = new Dictionary<string, double>(StringComparer.Ordinal)', '    {');
  for (const name of doc.order) out.push(`        [${quote(name)}] = ${doc.kits[name].gainDb},`);
  out.push('    };', '');
  out.push('    /// <summary>The kits that are tables of voices.</summary>');
  out.push(`    public static readonly IReadOnlyList<string> VoiceKits = [${doc.order.map(quote).join(', ')}];`, '');
  out.push('    /// <summary>The voices of every table kit, in the options of a drum-voice <c>voice</c> section (the order is part of the take identity).</summary>');
  out.push('    private static readonly Dictionary<string, Dictionary<string, string>> Tables = new(StringComparer.Ordinal)', '    {');
  for (const name of doc.order) {
    out.push(`        [${quote(name)}] = new(StringComparer.Ordinal)`, '        {');
    for (const [voice, text] of Object.entries(doc.kits[name].voices)) csVoice(out, '            ', voice, text);
    out.push('        },');
  }
  out.push('    };', '');
  out.push('    /// <summary>The voices each name and version of a kit replaces, by kit and then by "name version" (DrumKitCatalog.Names).</summary>');
  out.push('    private static readonly Dictionary<string, Dictionary<string, Dictionary<string, string>>> NameVoices = new(StringComparer.Ordinal)', '    {');
  for (const name of doc.order) {
    out.push(`        [${quote(name)}] = new(StringComparer.Ordinal)`, '        {');
    for (const [n, v] of versionsOf(doc.kits[name])) {
      out.push(`            [${quote(`${n} ${v.version}`)}] = new(StringComparer.Ordinal)`, '            {');
      for (const [voice, text] of Object.entries(v.voices ?? {})) csVoice(out, '                ', voice, text);
      out.push('            },');
    }
    out.push('        },');
  }
  out.push('    };', '}', '');
  return out.join('\n');
}

/** The C# file of the names (the language reads them: the check, the steps). */
export function csharpNames(doc) {
  const out = [`// ${NOTE}`, 'namespace Ample.Language;', '', 'public static partial class DrumKitCatalog', '{'];
  out.push('    /// <summary>The names and versions of every built-in kit made of voices, and the name of each ample N.</summary>');
  out.push('    public static readonly IReadOnlyDictionary<string, KitNameTable> Names = new Dictionary<string, KitNameTable>(StringComparer.Ordinal)', '    {');
  for (const name of doc.order) {
    const kit = doc.kits[name];
    out.push(`        [${quote(name)}] = new(`);
    out.push(`            [${Object.keys(kit.voices).map(quote).join(', ')}],`);
    out.push(`            [${Object.entries(kit.byAmple).sort((a, b) => a[0] - b[0]).map(([n, v]) => `(${n}, ${quote(v)})`).join(', ')}],`);
    const names = Object.entries(kit.names).map(([n, e]) => `(${quote(n)}, [${e.versions.map((v) => `new(${quote(v.version)}, ${v.ample ?? 'null'})`).join(', ')}])`);
    out.push(`            [${names.join(', ')}]),`);
  }
  out.push('    };', '}', '');
  return out.join('\n');
}

function jsVoice(out, indent, voice, text) {
  const parts = linesOf(text), key = voice.includes('-') ? quote(voice) : voice;
  if (parts.length === 1) out.push(`${indent}${key}: ${quote(parts[0])},`);
  else { out.push(`${indent}${key}: lines(`); parts.forEach((l, i) => out.push(`${indent}  ${quote(l)}${i < parts.length - 1 ? ',' : ''}`)); out.push(`${indent}),`); }
}

/** The browser table. */
export function javascript(doc) {
  const out = [
    '// The built-in drum kits for the browser (twin of Ample.Audio.Engine.DrumKits, DrumVoiceRenderer.SetOfKit and the sampled-drums path of the drums block).',
    `// ${NOTE}`,
    '// web/lib/test/drum-kits.test.mjs holds the browser to the samples the server renders (vectors drumkit:<kit>:song). @ample:drum-kits', '',
    '/** The lines of a voice text, joined. */', 'const lines = (...parts) => parts.join("\\n");', '',
    '/** The kits made of voices: the text of each voice, as in the `voice` sections of a drum-voice block. */', 'export const KIT_VOICES = {',
  ];
  for (const name of doc.order) {
    out.push(`  ${quote(name)}: {`);
    for (const [voice, text] of Object.entries(doc.kits[name].voices)) jsVoice(out, '    ', voice, text);
    out.push('  },');
  }
  out.push('};', '', '/** The kit names in the order of the table. */', `export const KIT_ORDER = [${doc.order.map(quote).join(', ')}];`, '');
  out.push('/** The gain of each kit in dB (DrumKits.KitGainDb). */', `export const KIT_GAIN_DB = { ${doc.order.map((n) => `${quote(n)}: ${doc.kits[n].gainDb}`).join(', ')} };`, '');
  out.push('/** The names of each kit (DrumKitCatalog.Names): its voices, the name of each ample N, the names with their versions [version, ample or null]. */');
  out.push('export const KIT_NAMES_TABLE = {');
  for (const name of doc.order) {
    const kit = doc.kits[name];
    const byAmple = Object.entries(kit.byAmple).sort((a, b) => a[0] - b[0]).map(([n, v]) => `[${n}, ${quote(v)}]`).join(', ');
    const names = Object.entries(kit.names).map(([n, e]) => `[${quote(n)}, [${e.versions.map((v) => `[${quote(v.version)}, ${v.ample ?? 'null'}]`).join(', ')}]]`).join(', ');
    out.push(`  ${quote(name)}: {`, `    voices: [${Object.keys(kit.voices).map(quote).join(', ')}],`, `    byAmple: [${byAmple}],`, `    names: [${names}],`, '  },');
  }
  out.push('};', '');
  out.push('/** The voices each name and version of a kit replaces, by kit and then by "name version" (DrumKits.NameVoices). */', 'export const KIT_NAME_VOICES = {');
  for (const name of doc.order) {
    out.push(`  ${quote(name)}: {`);
    for (const [n, v] of versionsOf(doc.kits[name])) {
      out.push(`    ${quote(`${n} ${v.version}`)}: {`);
      for (const [voice, text] of Object.entries(v.voices ?? {})) jsVoice(out, '      ', voice, text);
      out.push('    },');
    }
    out.push('  },');
  }
  out.push('};', '');
  const rusty = `{ name: ${quote(doc.rusty.name)}, folder: ${quote(doc.rusty.folder)}, gainDb: ${doc.rusty.gainDb} }`;
  out.push('/** The Big Rusty kit: its name, the folder of the installed packs and its gain in dB. */', `export const RUSTY_KIT = ${rusty};`, '');
  return out.join('\n');
}

if (process.argv[1] && resolve(process.argv[1]) === resolve(fileURLToPath(import.meta.url))) {
  const doc = readSource(), made = { cs: csharp(doc), names: csharpNames(doc), mjs: javascript(doc) };
  if (process.argv.includes('--check')) {
    const stale = Object.keys(made).filter((k) => !existsSync(files[k]) || readFileSync(files[k], 'utf8') !== made[k]);
    if (stale.length) { console.error(`stale: ${stale.map((k) => files[k]).join(', ')}: run node tools/gen-drum-kits.mjs`); process.exit(1); }
    console.log('drum kit tables current');
  } else { for (const k of Object.keys(made)) writeFileSync(files[k], made[k]); console.log('wrote', Object.values(files).join(', ')); }
}
