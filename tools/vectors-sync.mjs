// Keeps web/lib/dsp-vectors/ in step with the server engine (local-preview 6.5, owner decision 2026-11-12): hashes the engine sources, and when the hash differs from the one stored in the
// vectors, regenerates them with the CLI and prints the deviations per block. The engine sources are the .cs files, the project files and the files they
// embed (content/beats, the speech data) of Ample.Engine and every project it references (Audio, Language, Speech, Storage, Core.Abstractions:
// tools/cli-build.mjs projectFiles); the CLI must not be older than any of its inputs (#1817). Not in the hash: the CLI's own projects (Cli, Plugins,
// Server, which run the build) and Directory.Packages.props.
// Run before the audio tests (npm run test:audio:*) so a deliberate engine change never needs a manual step.
//   node tools/vectors-sync.mjs            regenerate when stale, report
//   node tools/vectors-sync.mjs --check    exit 1 when stale (no regeneration)
//   node tools/vectors-sync.mjs --check --pending-ok   the check of check-all: in this private repository a stale hash is a note (exit 0), because
//                                          .github/workflows/vectors.yml renews the vectors for all merges together; in the public tree it is a failure
//   node tools/vectors-sync.mjs --only <prefix,...>   DEV MODE: regenerate only those cases (gen-dsp-vectors.mjs --only); never writes the engine
//                                          hash, so after an engine change --check stays stale until the vectors workflow (or a full run)
// The cases render in parallel (AMPLE_VECTORS_JOBS, default cores - 2 within the free memory).
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { execFileSync, spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { dirname, resolve } from 'node:path';
import { readVectors, writeVectors, readIndex, oversizedShard } from '../web/lib/dsp-vectors-store.mjs';
import { cliBuild, describeBuild, itemFiles, projectFiles, sourceFiles } from './cli-build.mjs';

const root = fileURLToPath(new URL('..', import.meta.url)), target = root + 'web/lib/dsp-vectors/';
/**
 * The hash of the engine sources: path and content of every .cs file, project file and file a project file names (embedded data) of Ample.Engine and
 * the projects it references; .cs and .csproj with line ends as LF.
 */
export function engineHash(base = root) {
  const h = createHash('sha256'), key = (p) => p.slice(resolve(base).length).replaceAll('\\', '/');
  const projects = projectFiles(base + 'src/Ample.Engine/Ample.Engine.csproj');
  const files = [...new Set([...sourceFiles(projects.map((p) => dirname(p)), /\.cs$/), ...projects, ...projects.flatMap((p) => itemFiles(p))])];
  for (const f of files.sort((a, b) => (key(a) < key(b) ? -1 : key(a) > key(b) ? 1 : 0))) {
    h.update(key(f)).update(/\.(cs|csproj)$/.test(f) ? readFileSync(f, 'utf8').replaceAll('\r\n', '\n') : readFileSync(f));
  }
  return h.digest('hex').slice(0, 16);
}
/** The private working repository has the release list; the public tree does not (check-test-patterns.mjs has the same rule, but is not published). */
export const isPrivateTree = (base = root) => existsSync(base + 'release-paths.txt');
/** What a stale hash means: null when it is current, else { fails, text }. Only the private tree may wait for the renewal: what is released is current. */
export function staleness(stored, now, { pendingOk = false, privateTree = false } = {}) {
  if (stored === now) return null;
  const what = `dsp vectors are stale (engine ${now}, vectors ${stored ?? 'none'})`;
  return pendingOk && privateTree && stored
    ? { fails: false, text: `note: ${what}: nothing to do here, the vectors workflow renews them after the merge. `
      + 'Does this change alter the sound? Then renew its own cases: node tools/vectors-sync.mjs --only <prefix,...>' }
    : { fails: true, text: `${what}: run node tools/vectors-sync.mjs` };
}
if (!process.argv[1] || resolve(process.argv[1]) !== resolve(fileURLToPath(import.meta.url))) { /* imported for engineHash only */ } else {
const now = engineHash(), stored = readIndex(target);
const onlyAt = process.argv.findIndex((a) => a === '--only' || a.startsWith('--only='));
if (onlyAt >= 0 && process.argv.includes('--check')) { console.error('--check and --only cannot be used together'); process.exit(1); }
if (onlyAt >= 0) {
  // dev mode: some cases only, the stored engine hash stays as it is (a partial run must never make the vectors look current)
  const only = process.argv[onlyAt].startsWith('--only=') ? [process.argv[onlyAt]] : process.argv.slice(onlyAt, onlyAt + 2);
  let build;
  try { build = cliBuild(); } catch (error) { console.error(`${error.message} The vectors would come from another engine.`); process.exit(1); }
  const result = spawnSync('node', [root + 'tools/gen-dsp-vectors.mjs', ...only], { stdio: 'inherit', env: { ...process.env, AMPLE_CLI_DLL: build.dll } });
  if (result.status !== 0) process.exit(result.status ?? 1);
  const kept = readIndex(target).engineHash;
  console.log(kept === now ? `DEV MODE: engine hash unchanged (${now}); the vectors were already current for this engine.`
    : `DEV MODE: engine hash NOT written (vectors ${kept ?? 'none'}, engine ${now}): --check stays stale until the vectors workflow or a full run.`);
  process.exit(0);
}
const tooBig = oversizedShard(target);
if (tooBig) { console.error(tooBig); process.exit(1); }
if (stored?.engineHash === now) { console.log(`dsp vectors current (engine ${now})`); process.exit(0); }
if (process.argv.includes('--check')) {
  const stale = staleness(stored?.engineHash, now, { pendingOk: process.argv.includes('--pending-ok'), privateTree: isPrivateTree() });
  (stale.fails ? console.error : console.log)(stale.text);
  process.exit(stale.fails ? 1 : 0);
}
console.log(`engine changed (${stored?.engineHash ?? 'none'} -> ${now}): regenerating the vectors`);
let build;
try { build = cliBuild(); } catch (error) { console.error(`${error.message} The vectors would come from another engine.`); process.exit(1); }
console.log(describeBuild(build));
// a failed case makes gen-dsp-vectors exit 1: then the engine hash is not written and the vectors stay stale
const generated = spawnSync('node', [root + 'tools/gen-dsp-vectors.mjs'], { stdio: 'inherit', env: { ...process.env, AMPLE_CLI_DLL: build.dll } });
if (generated.status !== 0) { console.error(`gen-dsp-vectors failed (exit ${generated.status ?? generated.signal}): engine hash not written`); process.exit(1); }
const fresh = readVectors(target); fresh.engineHash = now; writeVectors(fresh, target);
execFileSync('node', [root + 'tools/dsp-deviations.mjs', '--write'], { stdio: 'inherit' });
console.log('vectors regenerated: review the table above and docs/clientside-preview/conformance.md, then commit.');
}
