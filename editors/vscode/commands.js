// The programs the commands of the extension start. Each is a program plus a list of arguments, never a line of text for a shell:
// a file name such as $(touch x).amplet or "; rm -rf ~; ".amplet is then one argument and nothing more. (No dependency on vscode: unit-tested on its own.)
'use strict';

/**
 * @param {'build' | 'help' | 'history'} kind
 * @param {string} exe the configured AMPLE command line tool
 * @param {string | undefined} file the song to build (build only)
 * @returns {{ command: string, args: string[] }}
 */
function invocation(kind, exe, file) {
  if (typeof exe !== 'string' || exe.trim() === '') { throw new Error('ample.server.command is empty'); }
  switch (kind) {
    case 'build': {
      // A name that starts with "-" must not be read as an option.
      const target = file && file.length > 0 ? (file.startsWith('-') ? `./${file}` : file) : '.';
      return { command: exe, args: ['build', target] };
    }
    case 'help': return { command: exe, args: ['serve', '--no-browser'] };
    case 'history': return { command: exe, args: ['history', 'log'] };
    default: throw new Error(`Unknown command: ${kind}`);
  }
}

/**
 * The full path of a program: a full path stays as it is, a bare name is looked up in the absolute folders of PATH only (never in the
 * current folder, which Windows may search first), a relative path is refused (same rule as ProgramSearch.Full in the server, finding 157).
 * @param {string} exe
 * @param {{ path?: string, pathExt?: string, platform?: string, exists?: (p: string) => boolean }} [env]
 * @returns {string} the full path, or throws when the program is not found
 */
function resolveProgram(exe, env = {}) {
  const nodePath = require('node:path');
  const win = (env.platform || process.platform) === 'win32';
  const p = win ? nodePath.win32 : nodePath.posix;
  const exists = env.exists || ((f) => { try { return require('node:fs').statSync(f).isFile(); } catch { return false; } });
  if (typeof exe !== 'string' || exe.trim() === '') { throw new Error('ample.server.command is empty'); }
  if (p.isAbsolute(exe)) { return exe; }
  if (/[\\/]/.test(exe)) { throw new Error(`ample.server.command must be a program name or a full path, not a relative path: ${exe}`); }
  const exts = win ? (env.pathExt || '.COM;.EXE;.BAT;.CMD').split(';').filter(Boolean) : [''];
  const names = win && /\.[^.\\/]+$/.test(exe) ? [exe] : exts.map((x) => exe + x);
  for (const dir of (env.path !== undefined ? env.path : process.env.PATH || '').split(win ? ';' : ':')) {
    if (!dir || !p.isAbsolute(dir)) { continue; }
    for (const name of names) {
      const full = p.join(dir, name);
      if (exists(full)) { return full; }
    }
  }
  throw new Error(`The program "${exe}" was not found in PATH. Set ample.server.command to its full path.`);
}

module.exports = { invocation, resolveProgram };
