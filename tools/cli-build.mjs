// The CLI build that tools and tests run, and the sources it was built from (#1817). One rule for tools/vectors-sync.mjs, tools/gen-dsp-vectors.mjs and
// web/tests/server.ts: take the newest of the Debug and Release builds (or AMPLE_CLI_DLL), and refuse it when it is missing, or when the assembly of any
// project of the ProjectReference closure of src/Ample.Cli (next to the CLI) is older than an input of that project: every file of its folder (bin and obj
// left out), the folders themselves (a deleted file), the files its project file names outside the folder, and Directory.Build.props/.targets,
// Directory.Packages.props and global.json. Say which build is used.
// This compares write times; it does not prove which sources a build came from. A build copied with new times, or sources restored with old times, are
// not seen: build again (dotnet build src/Ample.Cli) when in doubt. A reference the reader cannot follow (an Import, a property in a path) is refused.
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { basename, dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const SOURCE = /\.(cs|csproj|resx|json)$/;
/** Files at the root of the tree that every project is built with. */
export const BUILD_FILES = ['Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props', 'global.json'];
const ITEM = /<(?:Compile|EmbeddedResource|None|Content)\b[^>]*?\bInclude\s*=\s*["']([^"']+)["']/g;
const REFERENCE = /<ProjectReference\b[^>]*?\bInclude\s*=\s*["']([^"']+)["']/g;

/** The root of the tree a project file is in: the folder above src/. */
const rootOf = (csproj) => resolve(dirname(csproj), '..', '..');

/** A path a project file names, resolved from its folder; a property ($(...)) or a wildcard in a folder is refused. */
function named(csproj, text) {
  if (text.includes('$(') || text.includes('%(')) throw new Error(`${csproj}: a path with a property is not followed (${text}); extend tools/cli-build.mjs`);
  const path = resolve(dirname(csproj), text.replaceAll('\\', '/'));
  if (/[*?]/.test(dirname(path))) throw new Error(`${csproj}: a wildcard in a folder is not followed (${text}); extend tools/cli-build.mjs`);
  if (!/[*?]/.test(basename(path))) return existsSync(path) ? [path] : [];
  const pattern = new RegExp(`^${basename(path).replace(/[.+^${}()|[\]\\]/g, '\\$&').replaceAll('*', '.*').replaceAll('?', '.')}$`, 'i');
  return existsSync(dirname(path)) ? readdirSync(dirname(path)).filter((n) => pattern.test(n)).map((n) => join(dirname(path), n)) : [];
}

/** The project files of a project and of every project it references, directly or not (the ProjectReference closure), sorted. */
export function projectFiles(csproj) {
  const root = rootOf(resolve(csproj));
  for (const name of BUILD_FILES.filter((n) => n.endsWith('.props') || n.endsWith('.targets'))) {
    const file = join(root, name);
    if (existsSync(file) && /<(ProjectReference|Import)\b/.test(readFileSync(file, 'utf8'))) {
      throw new Error(`${file}: a ProjectReference or Import there is not followed; extend tools/cli-build.mjs`);
    }
  }
  const seen = new Set(), stack = [resolve(csproj)];
  while (stack.length) {
    const file = stack.pop();
    if (seen.has(file)) continue;
    if (!existsSync(file)) throw new Error(`project not found: ${file}`);
    seen.add(file);
    const text = readFileSync(file, 'utf8');
    if (/<Import\b/.test(text)) throw new Error(`${file}: an Import is not followed; extend tools/cli-build.mjs`);
    for (const m of text.matchAll(REFERENCE)) {
      if (/[$%]\(|[*?]/.test(m[1])) throw new Error(`${file}: a reference with a property or wildcard is not followed (${m[1]}); extend tools/cli-build.mjs`);
      stack.push(resolve(dirname(file), m[1].replaceAll('\\', '/')));
    }
  }
  return [...seen].sort();
}

/** The folders of the ProjectReference closure, sorted. */
export const projectClosure = (csproj) => projectFiles(csproj).map((f) => dirname(f)).sort();

/** The files of the folders (bin and obj left out) that match the pattern, sorted by their path from the repository root, so a hash over them is stable. */
export function sourceFiles(folders, pattern = SOURCE, folderTimes = null) {
  const out = [];
  const walk = (folder) => {
    folderTimes?.push(folder);
    for (const entry of readdirSync(folder, { withFileTypes: true })) {
      if (entry.name === 'bin' || entry.name === 'obj') continue;
      const full = join(folder, entry.name);
      if (entry.isDirectory()) walk(full);
      else if (pattern.test(entry.name)) out.push(full);
    }
  };
  for (const f of folders) walk(f);
  const key = (p) => p.slice(ROOT.length).replaceAll('\\', '/');
  return out.sort((a, b) => (key(a) < key(b) ? -1 : key(a) > key(b) ? 1 : 0));
}

/** The files a project file names by path (Compile, EmbeddedResource, None, Content), wildcards in the file name expanded. */
export const itemFiles = (csproj) => [...readFileSync(csproj, 'utf8').matchAll(ITEM)].flatMap((m) => named(csproj, m[1]));

/** Everything the assembly of one project is built from: { files, folders } (folders: their own time changes when a file is added or deleted). */
export function projectInputs(csproj) {
  const folders = [], files = sourceFiles([dirname(csproj)], /./, folders);
  const root = rootOf(csproj);
  return { files: [...new Set([...files, ...itemFiles(csproj), ...BUILD_FILES.map((n) => join(root, n)).filter((p) => existsSync(p))])], folders };
}

/** The newest of the paths: { file, time } (time 0 when there is none). */
function newest(paths) {
  let found = { file: null, time: 0 };
  for (const file of paths) {
    const time = statSync(file).mtimeMs;
    if (time > found.time) found = { file, time };
  }
  return found;
}

/** The newest source file of the folders: { file, time } (time 0 when there is none). */
export const newestSource = (folders) => newest(sourceFiles(folders));

/**
 * The CLI build to run: { dll, time, source } where source is the newest input of the project whose assembly is checked last. Throws when there is no
 * build, when AMPLE_CLI_DLL names a file that is not there, when an assembly of the closure is not next to the CLI, or when one is older than an input of
 * its project. root and env are for tests.
 */
export function cliBuild({ root = ROOT, env = process.env } = {}) {
  const candidates = env.AMPLE_CLI_DLL
    ? [env.AMPLE_CLI_DLL]
    : ['Debug', 'Release'].map((cfg) => join(root, 'src', 'Ample.Cli', 'bin', cfg, 'net9.0', 'Ample.Cli.dll'));
  const builds = candidates.filter((p) => existsSync(p)).map((dll) => ({ dll, time: statSync(dll).mtimeMs })).sort((a, b) => b.time - a.time);
  if (!builds.length) {
    throw new Error(env.AMPLE_CLI_DLL
      ? `AMPLE_CLI_DLL names a file that is not there: ${env.AMPLE_CLI_DLL}`
      : 'No CLI build found (src/Ample.Cli/bin/Debug or Release): dotnet build src/Ample.Cli');
  }
  const build = builds[0];
  let source = null;
  for (const csproj of projectFiles(join(root, 'src', 'Ample.Cli', 'Ample.Cli.csproj'))) {
    const name = basename(csproj, '.csproj'), dll = join(dirname(build.dll), `${name}.dll`);
    if (!existsSync(dll)) throw new Error(`${name}.dll is not next to ${build.dll}: build it again (dotnet build src/Ample.Cli).`);
    const { files, folders } = projectInputs(csproj);
    if (!files.length) throw new Error(`${csproj}: no input found; the check would prove nothing`);
    const time = statSync(dll).mtimeMs, input = newest([...files, ...folders]);
    if (time < input.time) {
      throw new Error(`The CLI build is older than the sources (${dll} from ${new Date(time).toISOString()}, `
        + `${relative(root, input.file)} from ${new Date(input.time).toISOString()}). Build it again: dotnet build src/Ample.Cli, or set AMPLE_CLI_DLL.`);
    }
    if (!source || input.time > source.time) source = input;
  }
  return { ...build, source };
}

/** The line that says which build a run uses. */
export const describeBuild = (build) => `CLI build ${build.dll} (built ${new Date(build.time).toISOString()})`;
