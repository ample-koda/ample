#!/usr/bin/env node
// Fails when the C# sources use a pattern that caused a security finding (plan/security-findings.md has the story of each rule).
// A line that is meant to use such a pattern says why in a comment on the same line or the line above: `// security-ok: <reason>`.
// Usage: node tools/check-security-patterns.mjs [--list]
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');

/** Each rule: what to look for, in which files, and what to do instead. */
export const RULES = [
  {
    id: 'path-without-link-check',
    // the form that never looks at the disk: a folder of the project can be a link (junction, symlink) to somewhere else
    // finding 68: the same idea outside the engine (the CLI, modules, bundles, the assistant, backups, the library): any two-argument call
    pattern: /ProjectPath\.Resolve\((?![^,()]*(?:[Ff]s|FileSystem|Disk)(?:\(\))?\s*,)/,
    only: /(^|\/)src\//,
    skip: /(^|\/)(IO\/ProjectPath|Engine\/EngineFiles)\.cs$/,
    use: 'EngineFiles.Resolve(root, path) or ProjectPath.Resolve(fs, root, path): they also refuse a link that leads out of the project',
  },
  {
    id: 'engine-path-without-link-check',
    // finding 64: the engine read the files of blocks with the form that never looks at the disk, so a link inside a project led a render out of it
    pattern: /ProjectPath\.Resolve\((?!\s*(?:Disk|fs|[\w.]+\.Fs)\s*,)/,
    only: /(^|\/)src\/Ample\.Audio\/(Engine|Instruments|Streaming)\/|(^|\/)src\/Ample\.Engine\/Engine\//,
    use: 'EngineFiles.Resolve(projectRoot, path): the one engine helper, it refuses a link that leads out of the project',
  },
  {
    id: 'private-folder-by-text',
    // "./.ample/x", "a/../.ample/x" and ".AMPLE/x" start with something else than ".ample"
    pattern: /StartsWith\(\s*(?:"\.ample(?=["\/\\])|(?:ProjectLayout\.)?AmpleFolder\b)/,
    only: /(^|\/)src\//,
    use: 'ProjectPath.IsPrivate(path): it resolves the path first',
  },
  {
    id: 'project-walk-through-links',
    // finding 80: a recursive listing follows junctions, so a project led a backup, an export or a task copy to files outside it
    pattern: /Enumerate\w+\(\s*(?:s\.Root|projectRoot|task\.ProjectDir)\b[^;]*SearchOption\.AllDirectories/,
    only: /(^|\/)src\//,
    use: 'LinkWalk.Files or LinkWalk.Folders: they follow a link only while it stays inside the folder',
  },
  {
    id: 'zip-without-limits',
    // a small zip can expand to gigabytes or name an entry that climbs out of the folder
    pattern: /ExtractToDirectory\(|\.ExtractToFile\(|ZipFileExtensions\.ExtractToFile/,
    only: /(^|\/)src\//,
    skip: /(^|\/)SafeZip\.cs$/,
    use: 'SafeZip (counts the bytes that are really produced, refuses paths that leave the folder)',
  },
  {
    id: 'cmd-exe',
    // cmd reads & | ^ < > as commands in an argument that is not inside quotes, and .NET only quotes an argument that holds a space
    pattern: /"cmd(?:\.exe)?"/,
    only: /(^|\/)(src|editors)\//,
    skip: /(^|\/)Junction\.cs$/,
    use: 'no shell: the program itself with ArgumentList (for a junction: Junction.TryCreate)',
  },
  {
    id: 'argument-string-with-path',
    // an Arguments string made by joining text: a space, a quote or a leading "-" in the text becomes another argument or option.
    // The string may hold escaped quotes (\"{input}\", #2542), and the string can also be set as Arguments = $"...".
    pattern: /new\s*\(\s*[^()]*,\s*\$?"(?:[^"\\]|\\.)*\{[^}]*\}(?:[^"\\]|\\.)*"\s*\)\s*\{[^}]*UseShellExecute\s*=\s*false|\bArguments\s*=\s*\$"(?:[^"\\]|\\.)*\{/,
    only: /(^|\/)src\/Ample\.(Server|Plugins|Audio|Storage)\//,
    use: 'ArgumentList.Add(...) for every argument',
  },
  {
    id: 'shell-execute',
    // ShellExecute opens anything (a program, a document, a protocol): the text must be checked first
    pattern: /UseShellExecute\s*=\s*true/,
    only: /(^|\/)(src|editors)\//,
    use: 'check the text first (LaunchPolicy.IsStudioAddress / IsFolder) or start the program itself with UseShellExecute = false',
  },
  {
    id: 'path-from-text-combined',
    // Path.Combine(root, text-from-outside) keeps an absolute second part and "..": the result can be anywhere
    pattern: /Path\.Combine\(\s*targetRoot\s*,/,
    only: /(^|\/)src\//,
    use: 'ProjectPath.Resolve(fs, root, path) (see TxImport.SafeDestination)',
  },
  {
    id: 'fixed-temp-name',
    // #1841 and #2546: "<file>.tmp" / "<file>.part" (or a name that only adds the process id) is known beforehand, and File.WriteAllText or FileMode.Create
    // on it replaces a file there and writes through a link a project or another user planted; two writers of one file also share it
    pattern: /\b[A-Za-z_][\w.]*\s*\+\s*"\.(?:tmp|part)"|"[^"\n]*-tmp"/,
    only: /(^|\/)src\//,
    // AtomicFile defines the random suffix itself; Archive.Export moves to AtomicFile.CreateTemp in #2536 (remove this skip when that is on main)
    skip: /(^|\/)(IO\/AtomicFile|Backup\/Archive)\.cs$/,
    use: 'AtomicFile.ReplaceText / WriteNew / CreateTemp / WriteTemp (a random name, created exclusively, removed on failure), or SafeFile.Replace in the Studio',
  },
  {
    id: 'stored-path-combined',
    // a path stored as text (a bundle.json, a manifest) joined onto its folder: '..' or an absolute path in the file reads anywhere (finding 119)
    pattern: /Path\.Combine\([^;]*\.(File|Path)\.Replace\(\s*'\/'/,
    only: /(^|\/)src\//,
    use: 'EngineFiles.Resolve(folder, path) (resolves, stays inside, no link out)',
  },
  {
    id: 'asset-path-combined',
    // the file of a library asset joined onto its linked folder: a link in the folder leads anywhere (finding 127)
    pattern: /Path\.Combine\([^;]*\.RelPath\s*\)/,
    only: /(^|\/)src\//,
    use: 'Library.FileInMount(mount, relPath) (the physical path, inside the linked folder)',
  },
  {
    id: 'private-folder-text-copy',
    // a copy of the private-folder rule on the text drifts (backslashes, '.ample.', AMPLE~1 got through; finding 119)
    pattern: /\.Any\(\s*\w+\s*=>[^;]*\.Equals\("\.ample"/,
    only: /(^|\/)src\//,
    use: 'ProjectPath.IsPrivate(path) or ProjectPath.IsPrivate(path, anyDepth: true)',
  },
  {
    id: 'plugin-from-project',
    // a plugin manifest names the program to run: only the installed folders count, never a folder inside a project
    pattern: /PluginHost\.Discover\([^;]*(?<![A-Za-z])(?:s\.Root|Root)\s*,\s*"plugins"/,
    only: /(^|\/)src\//,
    use: 'InstalledPluginFolders(...)',
  },
  {
    id: 'xml-with-entities',
    // XDocument.Parse and XmlDocument expand the entities of a DOCTYPE: a few hundred bytes become gigabytes (a "billion laughs" file)
    pattern: /XDocument\.Parse\(|XDocument\.Load\((?!xmlReader\b)|new\s+XmlDocument\b|XmlDocument\(\)/,
    only: /(^|\/)(src|editors)\//,
    use: 'XmlReader.Create(reader, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }) and XDocument.Load(xmlReader)',
  },
  {
    id: 'containment-by-startswith-of-fullpath',
    // "<root>-x" starts with "<root>" and a link inside the folder leads out: a path is inside a folder by ProjectPath.IsInside or ProjectPath.Resolve(fs, root, path)
    pattern: /\.StartsWith\(\s*(?:Path\.)?GetFullPath\(/,
    only: /(^|\/)src\//,
    use: 'ProjectPath.Resolve(fs, root, path) (it also looks for links) or ProjectPath.IsInside(rootFull, fullPath) (it compares whole folder names)',
  },
  {
    id: 'parse-of-song-number-throws',
    // int.Parse and long.Parse throw an OverflowException on twenty digits, and the parsers catch only FormatException: one word in a song ended the parse
    pattern: /\b(?:int|long|uint|short|byte)\.Parse\(\s*(?:\w+\.)?(?:\w+\.)?Groups\[|\blong\.Parse\(\s*text\.AsSpan/,
    only: /(^|\/)src\/Ample\.(Language|Engine|Audio|Server|Storage)\//,
    use: 'int.TryParse(..., out value) and a diagnostic or a bad note when it fails; or a regex that limits the digits ({1,9}) with a security-ok reason',
  },
  {
    id: 'ffmpeg-input-without-protocol-whitelist',
    // ffmpeg opens playlists and scripts named inside a file it was given (http, tcp, concat): an input that is not a pipe is limited to local files
    pattern: /^(?!.*protocol_whitelist).*"-i",\s+(?!"pipe:0")/,
    only: /(^|\/)src\//,
    use: '"-protocol_whitelist", "file" before "-i"',
  },
  {
    id: 'optional-digits-before-optional-dot',
    // \d*\.?\d+ splits a run of digits in many ways: a word of 20,000 digits that does not fit took seconds to refuse (quadratic time, melody words)
    pattern: /\\d\*\\\.\?\\d\+/,
    only: /(^|\/)src\//,
    use: '\\d+(?:\\.\\d+)?|\\.\\d+ (one way to match), or a digit limit like \\d{1,9}',
  },
  {
    id: 'hex-id-ends-with-dollar',
    // $ also matches before a last line break: "sha256:<hex>\n" passed as an id that then became a file or folder name (finding 65, W41)
    pattern: /\[0-9a-f\]\{\d+\}\$"/,
    only: /(^|\/)(src|editors)\//,
    use: '\\z at the end of the pattern (or Takebank.IsId for a data id)',
  },
  {
    id: 'guid-id-trims-whitespace',
    // Guid.TryParseExact(id, "N") trims white space: "<32 hex>\n" passed as a job id that then became a file and folder name (finding 70, R5)
    pattern: /Guid\.TryParseExact\([^,]+,\s*"N"[^)]*\)(?![^;\n]*\.Length\s*!=\s*32)/,
    only: /(^|\/)(src|editors)\//,
    use: 'also check id.Length != 32 on the same line (a "N" id has exactly 32 characters)',
  },
  {
    id: 'server-path-from-request',
    // finding 124: backup verify, prune and restore, projects/open and export took a folder or file a request named as it was
    // (a relative path ran against the working folder, a .ample folder or ".." passed), while backup/create used ServerPaths.Folder
    pattern: /(?:GetFullPath|BackupStore|Export)\(\s*(?:[\w.]+,\s*)*(?:Str|Opt)\(/,
    only: /(^|\/)src\/Ample\.Server\//,
    use: 'ServerPaths.Folder(text, what) or ServerPaths.File(text, what): one rule for a folder or file outside the project a request names',
  },
  {
    id: 'windows-message-box',
    // plan/native-studio-dialogs.md SD3: the Windows message box is grey and unthemed; the Studio has one styled box
    pattern: /\bMessageBox\.Show\(/,
    only: /(^|\/)src\/Ample\.Serendipity\//,
    use: 'StudioMessage.Ask, Confirm or Tell (only the crash handler may keep the Windows box, with "// security-ok: <reason>")',
  },
];

function files() {
  const out = execFileSync('git', ['ls-files', '*.cs'], { cwd: root, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  return out.split('\n').filter((f) => f && !/(^|\/)(bin|obj)\//.test(f) && !/(^|\/)tests\//.test(f));
}

export function check(listAll = false) {
  const hits = [];
  for (const file of files()) {
    const lines = fs.readFileSync(path.join(root, file), 'utf8').split('\n');
    lines.forEach((line, i) => {
      for (const rule of RULES) {
        if (!rule.only.test(file) || (rule.skip && rule.skip.test(file)) || !rule.pattern.test(line)) continue;
        const marked = /security-ok:/.test(line) || (i > 0 && /security-ok:/.test(lines[i - 1]));
        if (marked && !listAll) continue;
        hits.push({ file, line: i + 1, rule: rule.id, use: rule.use, marked });
      }
    });
  }
  return hits;
}

if (process.argv[1] && path.resolve(process.argv[1]) === path.resolve(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1'))) {
  const list = process.argv.includes('--list');
  const hits = check(list);
  for (const h of hits) console.log(`${h.marked ? 'ok   ' : 'error'} ${h.file}:${h.line}  [${h.rule}]  use ${h.use}`);
  const bad = hits.filter((h) => !h.marked);
  const failed = `check-security-patterns: ${bad.length} place(s) use a pattern that caused a finding (plan/security-findings.md);`
    + ' mark a deliberate one with "// security-ok: <reason>"';
  console.log(bad.length === 0 ? 'check-security-patterns: ok' : failed);
  process.exit(bad.length === 0 ? 0 : 1);
}
