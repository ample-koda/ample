// Starts a real "ample serve" on a temporary project that holds the demo song.
import { spawn, spawnSync, ChildProcess } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { cliBuild, describeBuild } from '../../tools/cli-build.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const ample = path.resolve(here, '..', '..');

/** The newest of the Debug and Release CLI builds (or AMPLE_CLI_DLL); refused when missing or older than any source it is built from (tools/cli-build.mjs). */
function cliDll(): string {
  const build = cliBuild({ root: ample });
  if (!cliAnnounced) { cliAnnounced = true; console.log(`ample serve uses ${describeBuild(build)}`); }
  return build.dll;
}
let cliAnnounced = false;

export const demoSong = () => fs.readFileSync(path.join(here, 'fixtures', 'demo.amplet'), 'utf8');

export interface ServerOptions {
  /** The song instead of the demo song. */
  song?: string;
  /** Extra files of the project (path to text). */
  files?: Record<string, string>;
  /** Run the command line tool on the project before the server starts (for example a simulated crash). */
  prepare?: (cli: (...args: string[]) => void, folder: string) => void;
  /** Extra environment variables of this server only (never set them on process.env of the test run: other files would inherit them). */
  env?: Record<string, string>;
  /** Keep the first-time setup wizard of the project pending (the specs of the wizard); every other spec starts with it done. */
  firstRun?: boolean;
  /** Start as the public Lite does (serve --lite-only): only the Lite page and its static allowlist exist. */
  liteOnly?: boolean;
}

/** The audio packs of this user (the General MIDI bank among them): every server gets its own empty home, so without this the packs of the PC
 * are not found and every spec that plays General MIDI fails with AMP5311. The folder is only read; the clean-up removes only the temporary project and home. */
function userPacks(): Record<string, string> {
  if (process.env.AMPLE_PACKS) return {};
  const local = process.env.LOCALAPPDATA || (process.platform === 'darwin' ? path.join(os.homedir(), 'Library', 'Application Support') : path.join(os.homedir(), '.local', 'share'));
  const packs = path.join(local, process.platform === 'win32' ? 'AMPLE' : 'ample', 'audio-packs');   // AmpleHome.DefaultPath: "ample" under LocalApplicationData; Windows does not tell the cases apart, Linux does
  if (fs.existsSync(packs)) return { AMPLE_PACKS: packs };
  // the CI fetches the packs into the repository (tools/fetch-gm-soundfont.mjs --download --into)
  const own = path.join(ample, 'audio-packs');
  return fs.existsSync(path.join(own, 'licensed', 'musescore-general', 'MuseScore_General.sf2')) ? { AMPLE_PACKS: own } : {};
}

export async function startServer(options: ServerOptions = {}): Promise<{ launch: string; folder: string; home: string; stop: () => Promise<void> }> {
  const dll = cliDll();
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-web-'));
  const home = `${folder}-home`;
  const made = spawnSync('dotnet', [dll, 'new', folder, '--name', 'demo', ...(options.firstRun ? [] : ['--no-first-run'])], { encoding: 'utf8' });
  if (made.status !== 0) throw new Error(`ample new failed (${made.error?.message ?? `exit ${made.status}`}): ${made.stdout}${made.stderr}`);
  if (!options.firstRun) fs.rmSync(path.join(folder, 'demo.amplet'), { force: true });   // `ample new` gives every project the demo song; these specs bring their own song
  fs.writeFileSync(path.join(folder, 'song.amplet'), options.song ?? demoSong());
  for (const [rel, text] of Object.entries(options.files ?? {})) {
    fs.mkdirSync(path.dirname(path.join(folder, rel)), { recursive: true });
    fs.writeFileSync(path.join(folder, rel), text);
  }

  const env = { ...process.env, ...userPacks(), ...options.env, AMPLE_HOME: home };
  if (options.prepare) options.prepare((...args) => {
    const r = spawnSync('dotnet', [dll, ...args], { encoding: 'utf8', env });
    if (r.status !== 0) throw new Error(`ample ${args.join(' ')} failed: ${r.stdout}${r.stderr}`);
  }, folder);
  const serveArgs = [dll, 'serve', '--project', folder, '--root', ample, '--no-browser', ...(options.liteOnly ? ['--lite-only'] : [])];
  const child: ChildProcess = spawn('dotnet', serveArgs, { stdio: ['ignore', 'pipe', 'pipe'], env });
  const launch: string = await new Promise((resolve, reject) => {
    let out = '';
    const timer = setTimeout(() => reject(new Error(`ample serve did not start: ${out}`)), 30000);
    child.stdout!.on('data', (d) => {
      out += d.toString();
      const m = /Open: (\S+)/.exec(out);
      if (m) { clearTimeout(timer); resolve(m[1]); }
    });
    child.on('exit', (code) => reject(new Error(`ample serve exited with ${code}: ${out}`)));
  });
  return {
    launch,
    folder,
    home,
    stop: async () => {
      child.kill();
      await new Promise((r) => setTimeout(r, 300));
      for (const f of [folder, home]) { try { fs.rmSync(f, { recursive: true, force: true }); } catch { /* the folder may still be locked on Windows */ } }
    },
  };
}
