// The rules of check-security-patterns.mjs catch the patterns that caused findings and leave the safe forms alone.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { RULES } from './check-security-patterns.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const rule = (id) => RULES.find((r) => r.id === id);
const hit = (id, text) => rule(id).pattern.test(text);

test('a project path resolved without the file system is caught, with it is not', () => {
  assert.ok(hit('path-without-link-check', 'string full = ProjectPath.Resolve(s.Root, rel);'));
  assert.ok(hit('path-without-link-check', 'string full = ProjectPath.Resolve(context.ProjectRoot, relativePath);'));
  assert.ok(!hit('path-without-link-check', 'string full = ProjectPath.Resolve(s.Fs, s.Root, rel);'));
  assert.ok(hit('path-without-link-check', 'string full = ProjectPath.Resolve(task.ProjectDir, rel);'))   // finding 68: every two-argument call;
});

test('an engine file read without the file system is caught, the engine helper is not (finding 64)', () => {
  const id = 'engine-path-without-link-check';
  assert.ok(hit(id, 'string full = ProjectPath.Resolve(projectRoot, value);'));
  assert.ok(hit(id, 'string path = Ample.Audio.IO.ProjectPath.Resolve(r.ProjectRoot, value);'));
  assert.ok(hit(id, 'return ProjectPath.Resolve( projectRoot, folder);'));
  assert.ok(!hit(id, 'return ProjectPath.Resolve(Disk, projectRoot, relative, roots);'));
  assert.ok(!hit(id, 'string full = EngineFiles.Resolve(projectRoot, value);'));
  assert.ok(rule(id).only.test('src/Ample.Audio/Engine/ImportAudio.cs') && rule(id).only.test('src/Ample.Engine/Engine/BuildEngine.cs'));
  assert.ok(!rule(id).only.test('src/Ample.Server/Routes.cs'));
});

test('the private folder tested by the text of the path is caught', () => {
  assert.ok(hit('private-folder-by-text', 'if (rel.StartsWith(".ample", StringComparison.Ordinal)) return;'));
  assert.ok(hit('private-folder-by-text', 'if (rel.StartsWith(ProjectLayout.AmpleFolder, StringComparison.OrdinalIgnoreCase)) return;'));
  assert.ok(!hit('private-folder-by-text', 'if (ProjectPath.IsPrivate(rel)) return;'));
  assert.ok(!hit('private-folder-by-text', 'if (name.StartsWith(".amplet")) return;'));
});

test('zip extraction, cmd.exe, shell execute and a package path joined to the root are caught', () => {
  assert.ok(hit('zip-without-limits', 'ZipFile.ExtractToDirectory(zip, folder);'));
  assert.ok(hit('zip-without-limits', 'entry.ExtractToFile(target, true);'));
  assert.ok(!hit('zip-without-limits', 'SafeZip.ExtractAll(zip, folder, 1L << 30, 20_000);'));
  assert.ok(hit('cmd-exe', 'ProcessStartInfo info = new("cmd.exe") { };'));
  assert.ok(!hit('cmd-exe', 'ProcessStartInfo info = new("ffmpeg") { };'));
  assert.ok(hit('shell-execute', 'Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });'));
  assert.ok(!hit('shell-execute', 'new ProcessStartInfo(exe) { UseShellExecute = false };'));
  assert.ok(hit('path-from-text-combined', 'string target = Path.Combine(targetRoot, item.Destination);'));
});

test('a plain write in the private folder of a project is caught (finding 221)', () => {
  const id = 'private-file-plain-write';
  assert.ok(hit(id, 'File.WriteAllText(Path.Combine(folder, "credits.json"), ToJson(sheet));'));
  assert.ok(hit(id, 'File.AppendAllText(file, line.ToJsonString() + "\\n");'));
  assert.ok(!hit(id, 'PrivateFile.ReplaceText(projectRoot, file, next);'));
  assert.ok(!hit(id, 'string text = File.ReadAllText(file);'));
  const named = 'private-file-plain-write-by-name';
  assert.ok(hit(named, 'File.AppendAllText(HistoryFile, record.ToJsonString());'));
  assert.ok(hit(named, 'File.AppendAllText(Path.Combine(folder, "gpu.log"), text);'));
  assert.ok(hit(named, 'File.WriteAllText(Path.Combine(s.Root, ProjectLayout.AmpleFolder, "x.json"), text);'));
  assert.ok(!hit(named, 'File.WriteAllText(target, text, new UTF8Encoding(false));'));
});

test('text from outside as the replacement of a regex is caught (finding 219)', () => {
  const id = 'text-as-regex-replacement';
  assert.ok(hit(id, 'x = Regex.Replace(line, "(?<!a)" + Regex.Escape(old) + "(?!b)", now.Replace("$", "$", StringComparison.Ordinal));'));
  assert.ok(hit(id, 'x = Regex.Replace(line, Regex.Escape(old), now);'));
  assert.ok(!hit(id, 'x = Regex.Replace(line, Regex.Escape(old), _ => now);'));
  assert.ok(!hit(id, 'x = Regex.Replace(line, Regex.Escape(old), now.Replace("$", "$$", StringComparison.Ordinal));'));
  assert.ok(!hit(id, 'x = Regex.Replace(line, "\\\\s+", " ");'));
});

test('a search for a line that reads the empty lines before it is caught (finding 208)', () => {
  const id = 'line-start-with-any-space';
  assert.ok(hit(id, String.raw`const m = /^\s*composition\b[^\n{]*\{([^}\n]*)\}/m.exec(text);`));
  assert.ok(hit(id, String.raw`if (/^\s*a [/] b/gm.test(text)) return;`));
  assert.ok(hit(id, String.raw`[GeneratedRegex(@"^\s*import\s+""([^""]+)""", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]`));
  assert.ok(!hit(id, String.raw`const m = /^[ \t]*composition\b/m.exec(text);`));
  assert.ok(!hit(id, String.raw`const m = /^\s*notes\s*\{/.test(line);`));
});

test('a plugin folder inside a project is caught, the installed folders are not', () => {
  assert.ok(hit('plugin-from-project', 'PluginHost.Discover([Path.Combine(s.AmpleRoot, "plugins"), Path.Combine(s.Root, "plugins")]);'));
  assert.ok(!hit('plugin-from-project', 'PluginHost.Discover([Path.Combine(s.AmpleRoot, "plugins")]);'));
  assert.ok(!hit('plugin-from-project', 'PluginHost.Discover(InstalledPluginFolders(s.AmpleRoot));'));
});

test('a program started by its bare name is caught, one through ProgramSearch is not (findings 134 and 157)', () => {
  const id = 'program-by-bare-name';
  assert.ok(hit(id, 'ProcessStartInfo start = new("ffmpeg") { };'));
  assert.ok(hit(id, 'ProcessStartInfo info = new("nvidia-smi", "--query-gpu=memory.free") { };'));
  assert.ok(hit(id, '? new ProcessStartInfo("dpkg-deb") { ArgumentList = { "-x", file, stage } }'));
  assert.ok(hit(id, 'System.Diagnostics.ProcessStartInfo info = new("cmd.exe", Arguments(link, target));'));
  assert.ok(hit(id, 'start.FileName = "node";'));
  assert.ok(hit(id, 'Process.Start("winget", arguments);'));
  assert.ok(!hit(id, 'ProcessStartInfo info = new(ProgramSearch.Full("nvidia-smi"), "--query-gpu=memory.free") { };'));
  assert.ok(!hit(id, 'ProcessStartInfo start = new("/sbin/mount") { };'));
  assert.ok(!hit(id, 'public const string FileName = "ample.lock";'));
});

test('an ffmpeg input that may name a network address is caught, a local-only or piped one is not', () => {
  const id = 'ffmpeg-input-without-protocol-whitelist';
  assert.ok(hit(id, 'new[] { "-v", "error", "-y", "-i", path, "-vn" }'));
  assert.ok(!hit(id, 'new[] { "-v", "error", "-y", "-protocol_whitelist", "file", "-i", path, "-vn" }'));
  assert.ok(!hit(id, '["-hide_banner", "-f", "wav", "-i", "pipe:0", "-vn"]'));
});

test('a number of a song read with Parse is caught, TryParse and a parse of a short text are not', () => {
  const id = 'parse-of-song-number-throws';
  assert.ok(hit(id, 'int n = int.Parse(mm.Groups["mn"].Value, CultureInfo.InvariantCulture);'));
  assert.ok(hit(id, 'long whole = long.Parse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture);'));
  assert.ok(hit(id, 'long whole = long.Parse(text.AsSpan(start, Position - start), NumberStyles.None, CultureInfo.InvariantCulture);'));
  assert.ok(!hit(id, 'int n = int.TryParse(mm.Groups["mn"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int tn) ? tn : 0;'));
  assert.ok(!hit(id, 'int times = int.Parse(parts[1], CultureInfo.InvariantCulture);'));
});

test('a JSON file that is read with the parser that takes a doubled key is caught, the strict reader is not', () => {
  const id = 'json-file-with-doubled-key';
  assert.ok(hit(id, 'if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject all) return all;'));
  assert.ok(hit(id, 'return JsonNode.Parse(System.IO.File.ReadAllBytes(path)) as JsonObject;'));
  assert.ok(hit(id, 'JsonObject made = (JsonObject)JsonNode.Parse(Ample.Audio.IO.AtomicFile.ReadShared(projectFile))!;'));
  assert.ok(!hit(id, 'return StrictJson.Parse(File.ReadAllText(file)) is JsonObject all ? all : [];'));
  assert.ok(!hit(id, 'JsonNode? node = JsonNode.Parse(message);'));
});

test('a number pattern with optional digits before an optional dot is caught, the linear form is not', () => {
  const id = 'optional-digits-before-optional-dot';
  assert.ok(hit(id, '[GeneratedRegex(@"^[rR](?::(\\d*\\.?\\d+))?$")]'));
  assert.ok(hit(id, '[GeneratedRegex(@"^([a-gA-G])([#b]?)(-?\\d+)(?::(\\d*\\.?\\d+))?(?::(\\d+))?$")]'));
  assert.ok(!hit(id, '[GeneratedRegex(@"^[rR](?::(\\d+(?:\\.\\d+)?|\\.\\d+))?$")]'));
  assert.ok(!hit(id, '[GeneratedRegex(@"^\\d{1,9}$")]'));
});

test('a folder test by the start of a full path is caught, IsInside is not', () => {
  const id = 'containment-by-startswith-of-fullpath';
  assert.ok(hit(id, 'return full.StartsWith(Path.GetFullPath(s.Root), StringComparison.OrdinalIgnoreCase) && File.Exists(full);'));
  assert.ok(hit(id, 'if (full.StartsWith(Path.GetFullPath(folder), StringComparison.Ordinal))'));
  assert.ok(!hit(id, 'if (ProjectPath.IsInside(Path.GetFullPath(folder), full) && File.Exists(full))'));
  assert.ok(!hit(id, 'return name.StartsWith("ample-", StringComparison.Ordinal);'));
});

test('xml read without a limit on entities is caught, an xml reader with settings is not', () => {
  assert.ok(hit('xml-with-entities', 'XDocument doc = XDocument.Parse(xml);'));
  assert.ok(hit('xml-with-entities', 'XmlDocument document = new XmlDocument();'));
  assert.ok(!hit('xml-with-entities', 'XDocument doc = XDocument.Load(xmlReader);'));
});

test('the page writes no cookie that holds the token (findings 33 and 253: the server sets a key, Secure over https)', async () => {
  const api = new URL('../web/app/api.js', import.meta.url).href;
  const saved = { location: globalThis.location, document: globalThis.document, history: globalThis.history, sessionStorage: globalThis.sessionStorage };
  try {
    const written = {};
    for (const protocol of ['https:', 'http:']) {
      const store = new Map();
      Object.assign(globalThis, {
        location: { protocol, port: '', hash: '#token=abcdef0123456789abcdef', pathname: '/', search: '' },
        history: { replaceState() {} },
        sessionStorage: { setItem: (k, v) => store.set(k, v), getItem: (k) => store.get(k) ?? null },
        document: { get cookie() { return ''; }, set cookie(v) { if (!v.includes('max-age=0')) written[protocol] = v; } },
      });
      (await import(api + '?' + protocol)).initToken();
    }
    assert.equal(written['https:'], undefined);
    assert.equal(written['http:'], undefined);
  } finally {
    for (const [name, value] of Object.entries(saved)) {
      if (value === undefined) delete globalThis[name]; else globalThis[name] = value;
    }
  }
});

test('every rule says what to do instead and where it applies', () => {
  for (const r of RULES) {
    assert.ok(r.id && r.pattern instanceof RegExp && r.only instanceof RegExp && r.use.length > 10, r.id);
  }
});

test('the Windows message box is caught in the Studio only (SD3)', () => {
  const id = 'windows-message-box';
  assert.ok(hit(id, 'if (MessageBox.Show(this, "x", "t", MessageBoxButton.YesNo) == MessageBoxResult.Yes) return;'));
  assert.ok(hit(id, '    MessageBox.Show("x");'));
  assert.ok(!hit(id, 'StudioMessage.Tell(this, "t", "x");'));
  assert.ok(rule(id).only.test('src/Ample.Serendipity/MainWindow.xaml.cs'));
  assert.ok(!rule(id).only.test('src/Ample.Server/Routes.cs'));
});

test('a temporary file under a fixed name next to its file is caught, a random or exclusive one is not (#1841, #2546)', () => {
  const id = 'fixed-temp-name';
  assert.ok(hit(id, 'string temp = path + ".tmp";'));
  assert.ok(hit(id, 'File.WriteAllText(file + ".part", json);'));
  assert.ok(hit(id, 'string temporary = outputPath + ".part";'));
  assert.ok(hit(id, 'string temp = file + "." + Environment.ProcessId + ".tmp";'));   // the process id is known too
  assert.ok(hit(id, 'string kept = target + "-tmp";'));
  assert.ok(hit(id, 'string temp = FilePath + ".tmp";'));
  assert.ok(!hit(id, 'string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";'));
  assert.ok(!hit(id, 'string temp = path + "." + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)) + ".tmp";'));
  assert.ok(!hit(id, 'using FileStream target = AtomicFile.CreateTemp(file, out string part);'));
  assert.ok(!hit(id, 'if (f.Extension is ".ckp" or ".trn" or ".tmp") yield return f;'));
  assert.ok(!hit(id, 'if (name.EndsWith(".part", StringComparison.Ordinal)) continue;'));
  assert.ok(hit(id, 'string partial = destination + ".restore";'));   // the restore of a backup (finding 172)
  assert.ok(!rule(id).skip.test('src/Ample.Storage/Backup/Archive.cs'));
  assert.ok(rule(id).skip.test('src/Ample.Audio/IO/AtomicFile.cs') && !rule(id).skip.test('src/Ample.Storage/Takes/StorageService.cs'));
});

test('a folder or file outside the project taken from a request without ServerPaths is caught (finding 124)', () => {
  const id = 'server-path-from-request';
  assert.ok(hit(id, 'Mount m = s.Library.Relocate(Str(b, "mount"), Str(b, "path"), true);'));
  assert.ok(hit(id, 'return Ok(StorageApi.StartMove(s, Opt(b, "path"), (name, data) => events.Publish(name, data)));'));
  assert.ok(hit(id, 'Str(b, "path"), Opt(b, "mode") ?? "anyway", Opt(b, "targetFolder"), Opt(b, "newFolder"),'));
  assert.ok(!hit(id, 'Mount m = s.Library.Relocate(Str(b, "mount"), folder, force);'));
  assert.ok(!hit(id, 'string f = ServerPaths.Folder(Str(b, "newFolder"), "project folder");'));
  assert.ok(hit(id, 'string folder = Path.GetFullPath(Str(await Body(c), "folder"));'));
  assert.ok(hit(id, 'act = new(new Ample.Storage.Backup.BackupStore(Str(b, "target"), s.Clock), rules);'));
  assert.ok(hit(id, 'new BackupStore( Opt(b, "target") ?? fallback, s.Clock)'));
  assert.ok(hit(id, 'Archive.Export(s.Root, s.Manifest.Id, s.Manifest.Name, Str(b, "file"), true, s.Clock);'));
  assert.ok(!hit(id, 'act = new(new Ample.Storage.Backup.BackupStore(ServerPaths.Folder(Str(b, "target"), "backup target"), s.Clock), rules);'));
  assert.ok(!hit(id, 'string folder = ServerPaths.Folder(Str(await Body(c), "folder"), "project folder");'));
  assert.ok(!hit(id, 'Archive.Export(s.Root, s.Manifest.Id, s.Manifest.Name, file, true, s.Clock);'));
  assert.ok(rule(id).only.test('src/Ample.Server/Routes.cs') && !rule(id).only.test('src/Ample.Cli/Program.cs'));
});

test('an Arguments string made by joining text is caught, also with escaped quotes (#2542)', () => {
  const id = 'argument-string-with-path';
  // the old MP3 encoder line: the escaped quote stopped the first form of the rule before {input}
  const encoder = String.raw`ProcessStartInfo info = new(encoder, $"-y -hide_banner -loglevel error -i \"{input}\" -codec:a libmp3lame \"{output}\"") `
    + '{ UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true };';
  assert.ok(hit(id, encoder));
  assert.ok(hit(id, 'ProcessStartInfo info = new(program, $"-i {input}") { UseShellExecute = false };'));
  assert.ok(hit(id, String.raw`info.Arguments = $"-i \"{input}\"";`));
  assert.ok(!hit(id, 'ProcessStartInfo info = new(encoder, "-version") { UseShellExecute = false, RedirectStandardOutput = true };'));
  assert.ok(!hit(id, 'ProcessStartInfo info = new(program) { UseShellExecute = false };'));
  assert.ok(!hit(id, 'info.ArgumentList.Add(input);'));
  assert.ok(rule(id).only.test('src/Ample.Server/Routes.cs'));
});

test('the file of a library asset joined onto its folder is caught, FileInMount is not (finding 127)', () => {
  const id = 'asset-path-combined';
  assert.ok(hit(id, 'string full = Path.Combine(m.Path, a.RelPath);'));
  assert.ok(hit(id, 'string source = Path.Combine(mount.Path, asset.RelPath );'));
  assert.ok(!hit(id, 'string? full = Library.FileInMount(m, a.RelPath);'));
  assert.ok(!hit(id, 'string relative = "assets/" + asset.RelPath;'));
});

test('a Vorbis stream decoded past the header check is caught (finding 162)', () => {
  const id = 'vorbis-outside-its-reader';
  assert.ok(hit(id, 'using NVorbis.VorbisReader reader = new(stream, true);'));
  assert.ok(hit(id, 'using NVorbis.Contracts;'));
  assert.ok(!hit(id, 'short[]? data = OggVorbis.Decode(bytes, room);'));
});

test('a gate over all routes that looks at the case of the path is caught (finding 145)', () => {
  const id = 'gate-path-with-case';
  assert.ok(hit(id, 'if (!publicPing && (context.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal) || other)'));
  assert.ok(hit(id, 'context.Request.Path.StartsWithSegments("/lsp", StringComparison.Ordinal)) && !TokenOk(context, token, auth)'));
  assert.ok(!hit(id, 'path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)'));
  // what lets a request through stays exact: another spelling of it needs the token
  assert.ok(!hit(id, 'context.Request.Path.StartsWithSegments("/api/ai/context", StringComparison.Ordinal)'));
  assert.ok(rule(id).only.test('src/Ample.Server/AmpleServer.cs'));
});

test('a root script that works in the folder of a user is caught, the same step as that user is not (finding 159)', () => {
  const id = 'root-in-the-folder-of-a-user';
  assert.ok(hit(id, 'install -d -o "$SERVICE_USER" -g "$SERVICE_USER" -m 700 "$DATA/build"'));
  assert.ok(hit(id, 'mkdir -p "$HOME_DIR/.ssh"; chmod 700 "$HOME_DIR/.ssh"; touch "$AUTH"'));
  assert.ok(hit(id, 'ls -1d x | while read -r old; do rm -rf -- "${DATA:?}/build/$old"; done'));
  assert.ok(!hit(id, 'as_user mkdir -p -m 700 "$DATA/build"'));
  assert.ok(!hit(id, 'runuser -u "$NAME" -- chmod -R u+rwX,go-rwx "$DATA/library/audio-packs"'));
  assert.ok(rule(id).only.test('tools/remote/dev/deploy-root.sh') && !rule(id).only.test('src/Ample.Server/Routes.cs'));
});

test('a path joined onto the working folder of a task is caught, TaskFiles is not (finding 160)', () => {
  const id = 'task-folder-without-link-check';
  assert.ok(hit(id, 'string target = Path.Combine(task.Workspace, "assets", "web", name);'));
  assert.ok(hit(id, "string file = System.IO.Path.Combine(task.ProjectDir, rel.Replace('/', System.IO.Path.DirectorySeparatorChar));"));
  assert.ok(hit(id, 'string to = Ample.Audio.Engine.EngineFiles.Resolve(task.ProjectDir, destination);'));
  assert.ok(!hit(id, 'string to = TaskFiles.InProject(task, destination);'));
  assert.ok(!hit(id, 'string root = Path.Combine(task.Workspace, "project");'));
  assert.ok(rule(id).only.test('src/Ample.Server/AiNotes.cs') && rule(id).skip.test('src/Ample.Server/TaskFiles.cs'));
});

test('a language route of the public Remix without a turn is caught (finding 164)', () => {
  const id = 'public-check-without-turn';
  assert.ok(hit(id, 'app.MapPost("/api/remix/notes/origins", async (HttpContext context) =>'));
  assert.ok(hit(id, 'await new LspServer(spec, "/help", parseOptions: options).RunAsync(lite, token);'));
  assert.ok(!hit(id, 'Route("/api/remix/notes/origins", (read, body, cancellation) =>'));
  assert.ok(!hit(id, 'await new LspServer(spec, "/help", parseOptions: options, hostLimits: host)'));
});

test('a file of a task that is opened by its name is caught, TaskFiles is not (finding 163)', () => {
  const id = 'task-file-opened-by-name';
  assert.ok(hit(id, 'byte[] wav = File.ReadAllBytes(TaskFiles.InProject(task, rel));'));
  assert.ok(hit(id, 'File.Move(TaskFiles.InWork(task, source), to);'));
  assert.ok(hit(id, 'foreach (string f in LinkWalk.Files(task.ProjectDir, "*.amplet"))'));
  assert.ok(!hit(id, 'byte[] wav = TaskFiles.ReadBytes(task, TaskFiles.InProject(task, rel));'));
  assert.ok(!hit(id, 'TaskFiles.CopyIn(task, file, TaskFiles.InWork(task, "assets/x.wav"));'));
  assert.ok(rule(id).only.test('src/Ample.Server/AiNotes.cs') && rule(id).skip.test('src/Ample.Server/TaskFiles.cs'));
});

test('a browser that starts without the proxy for public addresses is caught (finding 161)', () => {
  const id = 'browser-without-public-proxy';
  assert.ok(hit(id, 'await browserPlaywright.Chromium.LaunchPersistentContextAsync(profile, new BrowserTypeLaunchPersistentContextOptions { Headless = true });'));
  assert.ok(hit(id, 'await playwright.Chromium.LaunchAsync(options);'));
  assert.ok(hit(id, 'await playwright.Chromium.ConnectOverCDPAsync(address);'));
  assert.ok(!hit(id, 'await browserPlaywright.Chromium.LaunchPersistentContextAsync(profile, BrowserLaunch(browserProxy, browserHeaded));'));
});

test('the name of an import is never joined onto the project folder (finding 170)', () => {
  const id = 'import-path-combined';
  assert.ok(hit(id, 'string full = Path.GetFullPath(Path.Combine(root, current));'));
  assert.ok(hit(id, 'string full = Path.GetFullPath(Path.Combine(s.Root, target));'));
  assert.ok(hit(id, 'string component = Path.GetFullPath(Path.Combine(s.Root, source.Origin));'));
  assert.ok(!hit(id, 'string? full = ComponentsApi.SafeFull(root, current);'));
  assert.ok(!hit(id, 'string file = Path.GetFullPath(Path.Combine(root, "docs", "help"));'));
});

test('a yes of the person is never read from or written to the project file (finding 231)', () => {
  const id = 'consent-in-the-project';
  assert.ok(hit(id, 'WriteOptional(w, "unsafeAcknowledged", m.Settings.Ai.UnsafeAcknowledged);'));
  assert.ok(hit(id, 'ReadOptional(aiJson, "acknowledged")'));
  assert.ok(hit(id, 'aiJson.TryGetProperty("webWithoutApproval", out JsonElement webFree)'));
  assert.ok(!hit(id, 'WriteOptional(w, "linkedAt", m.Settings.Ai.LinkedAt);'));
  assert.ok(rule(id).only.test('src/Ample.Storage/Projects/ProjectModel.cs') && !rule(id).only.test('src/Ample.Server/ProjectAccessStore.cs'));
});

test('a decoder without a limit is caught, one that says where it stops is not (finding 226)', () => {
  const id = 'decode-without-limit';
  assert.ok(hit(id, '"-v", "error", "-i", path, "-vn", "-c:a", "pcm_s16le", "-f", "wav", temp,'));
  assert.ok(hit(id, '"-map_metadata", "-1", "-c:a", bits == 24 ? "pcm_s24le" : "pcm_s16le", "-f", "wav", wav,'));
  assert.ok(hit(id, 'return Decoded(path, Path.GetFileName(path), long.MaxValue, CancellationToken.None);'));
  assert.ok(!hit(id, '"-v", "error", "-i", path, "-vn", "-c:a", "pcm_s16le", "-fs", limit, "-f", "wav", temp,'));
  assert.ok(!hit(id, '"-c:a", bits == 24 ? "pcm_s24le" : "pcm_s16le", .. limit, "-f", "wav", wav,'));
  assert.ok(!hit(id, 'return Decoded(copy, name, most, token);'));
});

test('an FM sound made of what is left of a file is caught (finding 227)', () => {
  const id = 'opl-patch-from-a-short-read';
  assert.ok(hit(id, 'return s with { Opl = new OplPatch([.. b.Take(from, 12)]) };'));
  assert.ok(!hit(id, 'return s with { Opl = r.Opl(number, from) };'));
  assert.ok(!hit(id, 'return new OplPatch([.. whole]);'));
});

test('every number of the security register has one row, and an entry has a row', { skip: !fs.existsSync(path.join(root, 'plan/security-findings.md')) }, () => {
  const text = fs.readFileSync(path.join(root, 'plan/security-findings.md'), 'utf8');
  const twice = (list) => [...new Set(list.filter((n, i) => list.indexOf(n) !== i))];
  const rows = [...text.matchAll(/^\| (\d+) \| 20/gm)].map((m) => m[1]);
  const entries = [...text.matchAll(/^### (\d+)\. /gm)].map((m) => m[1]);
  assert.ok(rows.length > 200, `only ${rows.length} rows were found`);
  assert.deepEqual(twice(rows), [], 'a number with two rows: give the newest one the next free number');
  // from November, before this check: other files name these numbers, so they stay. This list only gets shorter
  const oldTwice = ['80', '81'], oldWithoutRow = ['72', '73', '74', '75', '76', '77', '78', '79', '118', '126'];
  assert.deepEqual(twice(entries), oldTwice, 'a number with two entries');
  assert.deepEqual(entries.filter((n) => !rows.includes(n)), oldWithoutRow, 'an entry without a row');
});

test('the paths of a saved assistant task are worked out, and its folder goes through the delete that checks it (finding 233)', () => {
  const id = 'saved-task-believed';
  assert.ok(hit(id, '                        Workspace = saved.Workspace,'));
  assert.ok(hit(id, '                DeleteStage(task.ValidateRoot);'));
  assert.ok(!hit(id, '                        Workspace = WorkFolderOf(saved),'));
  assert.ok(!hit(id, '                DeleteWork(task.Workspace);'));
  assert.ok(!hit(id, '    internal static void DeleteStage(string root)'));
});

test('a remote answer read without a limit is caught (finding 258)', () => {
  const id = 'remote-answer-without-limit';
  assert.ok(hit(id, 'return await response.Content.ReadAsByteArrayAsync(cancellationToken);'));
  assert.ok(!hit(id, 'await client.GetBytesAsync(path, entry.Size, cancellationToken);'));
  assert.ok(rule(id).only.test('editors/visualstudio/src/Ample.ProjectSystem/Remote/RemoteClient.cs') && rule(id).only.test('src/Ample.Serendipity/Remote/RemoteDocuments.cs'));
  assert.ok(!rule(id).only.test('src/Ample.Server/Routes.cs'));
});

test('key rounds from a received file are caught outside the checked place (finding 257)', () => {
  assert.ok(hit('received-rounds-without-limit', 'byte[] kek = Crypto.Derive(passphrase, salt, config.Iterations);'));
  assert.ok(!hit('received-rounds-without-limit', 'byte[] kek = Crypto.Derive(passphrase, salt, iterations);'));
});

test('the database of a project is opened through the one that looks at its schema (finding 261)', () => {
  const id = 'database-opened-aside';
  assert.ok(hit(id, '            using SqliteConnection c = new(connect);'));
  assert.ok(hit(id, '        db = new SqliteConnection(text);'));
  assert.ok(hit(id, '        string how = new SqliteConnectionStringBuilder { DataSource = file }.ToString();'));
  assert.ok(!hit(id, '            using SqliteConnection c = HistoryPeek.OpenReadOnly(file);'));
});

test('the plugin program does not talk on the streams that a plugin prints on (finding 276)', () => {
  const id = 'glue-on-shared-pipes';
  assert.ok(hit(id, '        Console.Out.WriteLine(JsonSerializer.Serialize(found));'));
  assert.ok(hit(id, '        Serve(format, open, Console.OpenStandardInput(), pipe);'));
  assert.ok(!hit(id, '        OwnPipes.Line(output, JsonSerializer.Serialize(found));'));
});

test('a rule reads a long line of backslashes at once', () => {
  const line = String.raw`/^\s*[` + '\\\\'.repeat(40), began = performance.now();
  assert.ok(!hit('line-start-with-any-space', line));
  // test-pattern-ok: without the repair this takes hours, with it no millisecond
  assert.ok(performance.now() - began < 2000);
});
