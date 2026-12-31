#!/usr/bin/env node
// Fails when the C# sources (or the server scripts of tools/remote) use a pattern that caused a security finding (plan/security-findings.md has the story of each rule).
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
    pattern: /\b[A-Za-z_][\w.]*\s*\+\s*"\.(?:tmp|part|restore)"|"[^"\n]*-tmp"/,
    only: /(^|\/)src\//,
    skip: /(^|\/)IO\/AtomicFile\.cs$/,   // it defines the random suffix itself
    use: 'AtomicFile.ReplaceText / WriteNew / CreateTemp / WriteTemp (a random name, created exclusively, removed on failure), or SafeFile.Replace in the Studio',
  },
  {
    id: 'import-path-combined',
    // the name of an import (the text of a song or a component) joined onto the project folder: an absolute path, ".." or a network path is followed (finding 170)
    pattern: /Path\.GetFullPath\(Path\.Combine\(\s*(?:\w+\.)?[Rr]oot\s*,\s*[a-z]\w*(?:\.\w+)?\s*\)\)/,
    only: /(^|\/)src\//,
    use: 'EngineFiles.Resolve(root, path) or ComponentsApi.SafeFull(root, path) (inside the project, not the private folder, no link out)',
  },
  {
    id: 'stored-path-combined',
    // a path stored as text (a bundle.json, a manifest) joined onto its folder: '..' or an absolute path in the file reads anywhere (finding 119)
    pattern: /Path\.Combine\([^;]*\.(File|Path)\.Replace\(\s*'\/'/,
    only: /(^|\/)src\//,
    use: 'EngineFiles.Resolve(folder, path) (resolves, stays inside, no link out)',
  },
  {
    id: 'program-by-bare-name',
    // a program started by a bare name: .NET and Windows look in the working folder before PATH, so a song folder with a planted ffmpeg.exe or node ran it
    // (findings 134 and 157). A name that comes from a variable is not seen here: ProgramSearch.Full(name) at the start is the rule.
    pattern: /new\s*\(\s*"(ffmpeg|ffprobe)(\.exe)?"|ProcessStartInfo\s*(?:\w+\s*=\s*new\s*)?\(\s*"[^"\/\\:]+"|\.FileName\s*=\s*"[^"\/\\:]+"|Process\.Start\(\s*"[^"\/\\:]+"/,
    only: /(^|\/)src\//,
    use: 'ProgramSearch.Full(name), ProgramSearch.OfWindows(file) for a program of Windows, or Ffmpeg.Program() (never the working folder)',
  },
  {
    id: 'vscode-program-by-bare-name',
    // finding 248: the VS Code extension started "ample" by its bare name with the opened folder as current folder; Windows may look in that folder first
    pattern: /(?<!resolveProgram\()cfg\.get\('server\.command'/,
    only: /(^|\/)editors\/vscode\/extension\.js$/,
    use: "resolveProgram(cfg.get('server.command', 'ample')) from commands.js: the full path from PATH, never a bare name",
  },
  {
    id: 'private-file-plain-write',
    // finding 221: File.WriteAllText and AppendAllText on a file of .ample follow a link that a received project holds there. In the storage and the engine every such
    // call counts; in the server and the plugins the ones that name a place of the private folder (their other writes go to folders of their own)
    pattern: /\bFile\.(?:WriteAll|AppendAll)\w+\(/,
    only: /(^|\/)src\/Ample\.(Storage|Engine)\//,
    use: 'PrivateFile.ReplaceText / AppendText for a file of .ample, AtomicFile.ReplaceText elsewhere',
  },
  {
    id: 'private-file-plain-write-by-name',
    pattern: /\bFile\.(?:WriteAll|AppendAll)\w+\([^;]*(?:\bHistoryFile\b|"\.ample"|\bAmpleFolder\b|\bTaskPath\(|\bFileOf\(|\bLogOf\(|\.log"|"ui-state\.json"|"history")/,
    only: /(^|\/)src\/Ample\.(Server|Plugins)\//,
    skip: /(^|\/)Lite\//,
    use: 'PrivateFile.ReplaceText / AppendText: a link in .ample is not followed (finding 221)',
  },
  {
    id: 'text-as-regex-replacement',
    // finding 219: "$_" in a replacement is the whole line, "$1" a group. The text of a package, a path or a name in its place is not taken as it is written;
    // Replace("$", "$") does nothing, "$$" was meant
    pattern: /\.Replace\(\s*"\$"\s*,\s*"\$"|Regex\.Replace\((?=.*Regex\.Escape\()(?!.*(?:=>|"\$\$"))/,
    only: /(^|\/)src\//,
    use: 'a MatchEvaluator: Regex.Replace(text, pattern, _ => now)',
  },
  {
    id: 'line-start-with-any-space',
    // finding 208: with the m flag "^\\s*" starts at every line and \\s* reads the line ends too, so a run of empty lines is read again from each of its lines
    pattern: /\/\^(?:\(\?:)?\\s[*+](?:\\.|\[(?:\\.|[^\]\\])*\]|[^/\\[])*\/[a-z]*m|@"\^\\s[*+].*RegexOptions\.Multiline/,
    only: /(^|\/)(web|src)\//,
    use: '^[ \\t]* : the space of one line',
  },
  {
    id: 'vorbis-outside-its-reader',
    // NVorbis reserves tables from the sizes in a file's headers: they are checked first (finding 162)
    pattern: /\bNVorbis\./,
    only: /(^|\/)src\//,
    skip: /Ample\.Audio\/IO\/OggVorbis\.cs$/,
    use: 'OggVorbis.Decode(bytes, maxFrames) (checks the headers, one error for a bad stream)',
  },
  {
    id: 'asset-path-combined',
    // the file of a library asset joined onto its linked folder: a link in the folder leads anywhere (finding 127)
    pattern: /Path\.Combine\([^;]*\.RelPath\s*\)/,
    only: /(^|\/)src\//,
    use: 'Library.FileInMount(mount, relPath) (the physical path, inside the linked folder)',
  },
  {
    id: 'cli-text-written-directly',
    // a command that writes a text file of a project over drops its mark and destroys one that is not UTF-8 (read with U+FFFD, written back).
    // Of the Studio only AssistantTools* and Remote/ are covered: the rest writes logs, demo output, settings and files picked in a dialog
    pattern: /File\.(WriteAllText|WriteAllLines|AppendAllText)(Async)?\(|(Save|WriteNew)\([^;]*UTF8\.GetBytes\(/,
    only: /(^|\/)src\/(Ample\.(Cli|Server|Storage)\/|Ample\.Serendipity\/(AssistantTools|Remote\/))/,
    use: 'Ample.Audio.IO.ProjectText.Write(path, text); a file that is not one of the project says so with "// security-ok: <reason>"',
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
    id: 'json-file-with-doubled-key',
    // finding 215: a key that is there twice is an ArgumentException at the first read of a JsonNode, and the readers catch only a JsonException
    pattern: /\bJsonNode\.Parse\(\s*(?:[\w.]+\.)?(?:File|AtomicFile)\.Read/,
    only: /(^|\/)src\//,
    use: 'StrictJson.Parse (Ample.Core.Abstractions): a doubled key is a damaged file (JsonException)',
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
    // SA-06: moving the library, the takes and the storage folders, and the import of a package did the same, inside a longer call
    pattern: new RegExp([
      String.raw`(?:GetFullPath|BackupStore|Export|StartMove)\(\s*(?:[\w.]+,\s*)*(?:Str|Opt)\(`,
      String.raw`Relocate\([^;]*,\s*(?:Str|Opt)\(\w+,\s*"path"\)`,
      String.raw`(?<!ServerPaths\.(?:Folder|File)\()(?:Str|Opt)\(\w+,\s*"(?:targetFolder|newFolder|dataPath|archivePath)"\)`,
    ].join('|')),
    only: /(^|\/)src\/Ample\.Server\//,
    use: 'ServerPaths.Folder(text, what) or ServerPaths.File(text, what): one rule for a folder or file outside the project a request names',
  },
  {
    id: 'gate-path-with-case',
    // finding 145: routing ignores the case of a path, and the token gate compared it with the case, so /API/doc and /LSP needed no token
    pattern: /StartsWithSegments\(\s*"\/(?:api|lsp)"\s*,\s*StringComparison\.(?:Ordinal|CurrentCulture|InvariantCulture)\s*[,)]/,
    only: /(^|\/)src\/Ample\.Server\//,
    use: 'StringComparison.OrdinalIgnoreCase: a check that closes routes must cover every spelling that routing accepts',
  },
  {
    id: 'root-in-the-folder-of-a-user',
    // finding 159: a script that runs as root made, copied and chown-ed below the data folder of the service user, who can put a link there
    pattern: /(?:^|[;&|{]|\bthen\b|\bdo\b)\s*(?:cp|mv|rm|ln|install|mkdir|touch|chown|chmod)\s[^;|]*\$\{?(?:DATA|AUTH|HOME_DIR)\b/,
    only: /(^|\/)tools\/remote\/.*\.sh$/,
    skip: /\.test\.sh$/,
    use: 'runuser -u <that user> -- ... (as_user in deploy-root.sh); what root needs from there comes over a pipe and is checked in a folder of root',
  },
  {
    id: 'task-folder-without-link-check',
    // finding 160: Codex writes in the working folder of its task and can put a link there; the server joined a path onto it and followed the link
    pattern: /Path\.Combine\(\s*task\.(?:Workspace|ProjectDir)\s*,(?!\s*"project"\))|\.Resolve\([^;]*\btask\.(?:Workspace|ProjectDir)\b/,
    only: /(^|\/)src\/Ample\.Server\//,
    skip: /(^|\/)TaskFiles\.cs$/,
    use: 'TaskFiles.InProject or TaskFiles.InWork for the path, and TaskFiles.ReadText, Open, WriteText, CopyIn for the file',
  },
  {
    id: 'task-file-opened-by-name',
    // finding 163: the path was checked and the file then opened by its name, so a folder swapped for a link in between led outside the task folder
    pattern: /\b(?:File\.(?!Exists)\w+|new FileStream|LinkWalk\.\w+|Directory\.(?:Get|Enumerate|Move)\w*)\([^;]*(?:TaskFiles\.In(?:Project|Work)\(|\btask\.(?:Workspace|ProjectDir)\b)/,
    only: /(^|\/)src\/Ample\.Server\//,
    skip: /(^|\/)TaskFiles\.cs$/,
    use: 'TaskFiles (ReadText, ReadBytes, Open, Write, Move, ProjectFiles), or TaskFiles.Copy and Snapshot for a library that wants a path',
  },
  {
    id: 'browser-without-public-proxy',
    // finding 161: Playwright's route rule is not asked for a redirect or a WebSocket, so a browser held by it alone reached the home network
    pattern: /\.(?:Chromium|Firefox|Webkit)\.(?:Launch|Connect)\w*\((?!.*\bBrowserLaunch\()/,
    only: /(^|\/)src\//,
    use: 'AiService.BrowserLaunch(proxy, headed): every connection of the browser goes through PublicOnlyProxy',
  },
  {
    id: 'public-check-without-turn',
    // finding 164: the language routes of the public Remix worked out the songs of strangers without a turn and without a limit for the whole request
    pattern: /\.Map(?:Post|Get|Put)?\("\/api\/remix\/(?:components|notes)\/|new LspServer\((?!.*hostLimits:)/,
    only: /(^|\/)src\/Ample\.Server\//,
    use: 'Route(...) in LiteLanguage.Map for a request, and LspHostLimits for the language server: a turn of LiteChecks and its allowance',
  },
  {
    id: 'consent-in-the-project',
    // finding 231: the yes of the person (the risks of the assistant, the unsafe mode, the web without asking) stood in project.json, so a received project brought its own
    pattern: /"(?:acknowledged|unsafeAcknowledged|webWithoutApproval)"/,
    only: /(^|\/)src\/Ample\.Storage\//,
    use: 'ProjectAccessStore (this user\'s own folder, by project id and path), read through AiProjectSettings.Of',
  },
  {
    id: 'saved-task-believed',
    // finding 233: the record of a task lies in the project, so its paths can be planted: a rejected proposal deleted any folder of the person
    pattern: /\bWorkspace = saved\.|\bAudioFile = saved\.|\bFile = saved\.|(?<!static void )\bDeleteStage\(/,
    only: /(^|\/)src\/Ample\.Server\//,
    use: 'WorkFolderOf(saved) for the working copy, OwnClips for the clips, and DeleteWork(folder), which refuses everything that is no work folder of this project',
  },
  {
    id: 'windows-message-box',
    // plan/native-studio-dialogs.md SD3: the Windows message box is grey and unthemed; the Studio has one styled box
    pattern: /\bMessageBox\.Show\(/,
    only: /(^|\/)src\/Ample\.Serendipity\//,
    use: 'StudioMessage.Ask, Confirm or Tell (only the crash handler may keep the Windows box, with "// security-ok: <reason>")',
  },
  {
    id: 'decode-without-limit',
    // finding 226: a few megabytes of packed silence unpack to gigabytes, so whatever unpacks a file of somebody else says where it stops
    pattern: /^(?!.*(?:"-fs"|\.\. limit\b)).*"-c:a",[^,]*"pcm_s\d+le"|\b(?:Decoded|DecodeWav|ReadWavWithin)\([^;]*long\.MaxValue/,
    only: /(^|\/)src\//,
    use: '"-fs" with PackedAudio.MostBytes(size of the file) on the same line, and a refusal when the result is that long',
  },
  {
    id: 'opl-patch-from-a-short-read',
    // finding 227: Take gives what is left of the file, and an FM sound of fewer than 12 bytes ends its player
    pattern: /new OplPatch\(\[\.\. \w+\.Take\(/,
    only: /(^|\/)src\/Ample\.Tracker\//,
    use: 'ReadContext.Opl(number, at): it fills the sound and reports the sample that is cut off',
  },
  {
    id: 'remote-answer-without-limit',
    // finding 258: a server can send more than it listed; the answer is read with a counted limit (RemoteClient.GetBytesAsync(path, maxBytes))
    pattern: /\.ReadAsByteArrayAsync\(/,
    only: /(^|\/)(editors\/visualstudio\/src\/Ample\.ProjectSystem\/Remote|src\/Ample\.Serendipity\/Remote)\//,
    use: 'RemoteClient.GetBytesAsync(path, maxBytes): it stops reading at the limit',
  },
  {
    id: 'received-rounds-without-limit',
    // finding 257: the rounds of a key come from a file that travels with the project
    pattern: /Crypto\.Derive\([^;]*\bconfig\.Iterations\b/,
    only: /(^|\/)src\//,
    skip: /(^|\/)ProjectEncryption\.cs$/,
    use: 'ProjectEncryption.Unwrap: it refuses a count above MaxIterations before any round runs',
  },
  {
    id: 'database-opened-aside',
    // finding 261: SQLite runs the triggers, views and expressions of a database that came with a project, and six readers opened it without the check
    pattern: /\bSqliteConnectionStringBuilder\b|\bnew SqliteConnection\(|\bSqliteConnection\??\s+\w+\s*=\s*new\(/,
    only: /(^|\/)src\//,
    skip: /(^|\/)Takes\/TakeDatabase\.cs$/,
    use: 'TakeDatabase.Open / OpenReadOnly, or HistoryPeek.OpenReadOnly(file): they refuse a schema AMPLE did not write (SchemaGuard)',
  },
  {
    id: 'glue-on-shared-pipes',
    // finding 276: a plugin prints on the standard streams of the program it is loaded in
    pattern: /\bConsole\.(Out|Error|In|Write|WriteLine|Read|ReadLine|OpenStandard\w+)\b/,
    only: /(^|\/)src\/Ample\.Plugins\.Glue\//,
    skip: /(^|\/)OwnPipes\.cs$/,
    use: 'the streams of OwnPipes: the plugin gets empty ones',
  },
];

function files() {
  const out = execFileSync('git', ['ls-files', '*.cs', 'tools/remote/*.sh', 'web/*.js', 'web/*.mjs', 'editors/vscode/extension.js'], { cwd: root, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  return out.split('\n').filter((f) => f && !/(^|\/)(bin|obj|tests|vendor)\//.test(f) && !/^web\/.*(^|\/)test\//.test(f));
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
