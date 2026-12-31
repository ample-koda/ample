// Builds web/vendor/codemirror-ample.js (the editor of the studio and of Remix) from web/codemirror/ample-language.js.
//   node tools/build-codemirror.mjs           writes the bundle
//   node tools/build-codemirror.mjs --check   fails when the committed bundle is not what a fresh build gives (#2799), and says which of the two it is:
//                                             the packages of this machine, or a source that changed after the bundle was built
// The build is pinned so that it gives the same bytes on every machine: the esbuild of package-lock.json, the options below, and every bundled package
// at its package-lock.json version, from node_modules of this repository (`npm ci`). A bundle made from other packages (a shared or older node_modules)
// could not be rebuilt from its source, and #2796 had to patch a function into it by hand.
import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { dirname, join } from 'node:path';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
export const ENTRY = 'web/codemirror/ample-language.js';
export const OUTPUT = 'web/vendor/codemirror-ample.js';

/** The esbuild options; nothing here may depend on the machine (absWorkingDir is the repository, the paths in the metafile are relative to it). */
export const buildOptions = (repository) => ({
  absWorkingDir: repository,
  entryPoints: [ENTRY],
  bundle: true,
  format: 'esm',
  platform: 'browser',
  target: ['es2022'],
  legalComments: 'eof',
  minify: true,
  metafile: true,
  write: false,
  logLevel: 'silent',
});

/** The package a bundled input comes from: "node_modules/@scope/name/..." gives "@scope/name"; an input of the repository itself gives null. */
export function packageOf(input) {
  const m = /^node_modules\/((?:@[^/]+\/)?[^/]+)\//.exec(input.replaceAll('\\', '/'));
  return m ? m[1] : null;
}

/**
 * What keeps the build from being the pinned one: an esbuild or a bundled package at another version than package-lock.json, or an input from
 * outside the repository (a package found through a nodePaths folder or a node_modules higher up).
 */
export function pinProblems({ lock, esbuildVersion, inputs, installedVersion }) {
  const problems = [];
  const locked = (name) => lock.packages?.[`node_modules/${name}`]?.version;
  if (esbuildVersion !== locked('esbuild')) problems.push(`esbuild ${esbuildVersion}, package-lock.json has ${locked('esbuild')}`);
  const packages = new Set();
  for (const input of inputs) {
    const path = input.replaceAll('\\', '/');
    if (path.startsWith('../') || /^[a-zA-Z]:\//.test(path) || path.startsWith('/')) problems.push(`${input} is outside the repository`);
    else if (packageOf(path)) packages.add(packageOf(path));
  }
  for (const name of [...packages].sort()) {
    const want = locked(name), have = installedVersion(name);
    if (!want) problems.push(`${name} is bundled but not in package-lock.json`);
    else if (have !== want) problems.push(`${name} ${have}, package-lock.json has ${want}`);
  }
  return problems;
}

/** The first place two bundles differ, for the message of --check. */
export function firstDifference(a, b) {
  const length = Math.min(a.length, b.length);
  let i = 0;
  while (i < length && a[i] === b[i]) i++;
  return i === length && a.length === b.length ? -1 : i;
}

/**
 * The files of the repository in the bundle (its inputs without the packages) that changed after the bundle was last written, with what is not
 * committed yet; null when git cannot say it (no git, a copy without history). `git` runs git with arguments and gives its output.
 */
export function sourcesAfterBundle(inputs, git) {
  const own = inputs.map((input) => input.replaceAll('\\', '/')).filter((path) => !path.startsWith('../') && !/^(?:[a-zA-Z]:)?\//.test(path) && !packageOf(path));
  try {
    const built = git(['log', '-1', '--format=%H', '--', OUTPUT]).trim();
    return built ? git(['diff', '--name-only', built, '--', ...own]).split('\n').map((line) => line.trim()).filter(Boolean) : null;
  } catch {
    return null;
  }
}

/** The message for packages that are not the pinned ones. It never says that the bundle is right: a source that changed after it is named too. */
export function packagesMessage(problems, changed) {
  const sources = changed === null ? 'Whether a source changed after the bundle was built is not known here (no git history).'
    : changed.length ? `Not only the packages: these sources changed after the bundle was built, so it is probably old on every machine:\n  ${changed.join('\n  ')}`
      : 'No source changed after the bundle was built.';
  return `build-codemirror: THE PACKAGES of this machine are not the pinned ones, so the bundle was not compared:\n  ${problems.join('\n  ')}\n${sources}\n`
    + 'Run npm ci in this repository (no link to another node_modules) and run this again.';
}

/** The message for a bundle that is not the build of its source while the packages are the pinned ones. */
export function bundleMessage(changed, at, committed, fresh) {
  const sources = changed?.length ? `Changed after the bundle was built:\n  ${changed.join('\n  ')}`
    : 'No source changed after it by the history of git: look at package-lock.json, or at a bundle that was patched by hand.';
  return `build-codemirror: THE BUNDLE IS OLD: ${OUTPUT} is not the build of its sources. The packages here are the pinned ones, so it is not this machine.\n`
    + `${sources}\n(first difference at byte ${at}, ${committed} vs ${fresh} bytes)\n`
    + 'Run node tools/build-codemirror.mjs and commit the bundle; never patch it by hand.';
}

async function main(argv) {
  const check = argv.includes('--check');
  const { build, version } = await import('esbuild');
  const result = await build(buildOptions(root));
  const lock = JSON.parse(readFileSync(join(root, 'package-lock.json'), 'utf8'));
  const installedVersion = (name) => JSON.parse(readFileSync(join(root, 'node_modules', name, 'package.json'), 'utf8')).version;
  const problems = pinProblems({ lock, esbuildVersion: version, inputs: Object.keys(result.metafile.inputs), installedVersion });
  const git = (args) => execFileSync('git', args, { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
  const changed = () => sourcesAfterBundle(Object.keys(result.metafile.inputs), git);
  if (problems.length) {
    console.error(packagesMessage(problems, changed()));
    process.exit(1);
  }
  const fresh = Buffer.from(result.outputFiles[0].contents);
  if (check) {
    const committed = readFileSync(join(root, OUTPUT));
    const at = firstDifference(committed, fresh);
    if (at >= 0) {
      console.error(bundleMessage(changed(), at, committed.length, fresh.length));
      process.exit(1);
    }
    console.log(`build-codemirror: ${OUTPUT} is the build of its source (${fresh.length} bytes).`);
    return;
  }
  writeFileSync(join(root, OUTPUT), fresh);
  console.log(`Built local CodeMirror bundle (${fresh.length} bytes).`);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) await main(process.argv.slice(2));
