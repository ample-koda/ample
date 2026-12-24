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

module.exports = { invocation };
