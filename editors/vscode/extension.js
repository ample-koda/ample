// The VS Code extension: starts "ample lsp" and talks to it over stdio. All intelligence is in the server; this file only
// starts it, restarts it and offers a few commands. (Plain JavaScript on purpose: nothing to compile.)
'use strict';
const vscode = require('vscode');
const { LanguageClient } = require('vscode-languageclient/node');
const os = require('node:os');
const { invocation, resolveProgram } = require('./commands');

/** @type {LanguageClient | undefined} */
let client;

function start() {
  const cfg = vscode.workspace.getConfiguration('ample');
  // the full path from PATH, and a current folder outside the opened folder: a program of that name in the folder is never started (finding 248)
  const command = resolveProgram(cfg.get('server.command', 'ample'));
  const args = cfg.get('server.args', ['lsp']);
  const helpBase = cfg.get('help.base', '');
  client = new LanguageClient(
    'ample',
    'AMPLE language server',
    // no transport here: the client then talks over stdio, while TransportKind.stdio also adds an argument --stdio, which "ample lsp" refuses
    { command, args, options: { cwd: os.homedir() } },
    { documentSelector: [{ language: 'amplet' }, { language: 'ampletracker' }], initializationOptions: helpBase ? { helpBase } : {} },
  );
  return client.start();
}

// The commands start the tool as a process with an argument list (a task with a ProcessExecution), never as a line of text typed into a shell:
// the name of a song can contain $( ), quotes or ; and must stay one argument. They also refuse to run in a folder that is not trusted,
// because building a song starts whatever the project says (plugins, samples, tools).
function run(name, kind, file) {
  if (!vscode.workspace.isTrusted) {
    vscode.window.showWarningMessage('AMPLE: this folder is not trusted, so the AMPLE commands are switched off. Trust the folder to use them.');
    return undefined;
  }

  const cfg = vscode.workspace.getConfiguration('ample');
  const { command, args } = invocation(kind, resolveProgram(cfg.get('server.command', 'ample')), file);
  const folder = file ? vscode.workspace.getWorkspaceFolder(vscode.Uri.file(file)) : vscode.workspace.workspaceFolders && vscode.workspace.workspaceFolders[0];
  const task = new vscode.Task(
    { type: 'process', ample: kind },
    folder || vscode.TaskScope.Workspace,
    name,
    'ample',
    new vscode.ProcessExecution(command, args, folder ? { cwd: folder.uri.fsPath } : undefined),
  );
  return vscode.tasks.executeTask(task);
}

async function activate(context) {
  await start();
  context.subscriptions.push(
    vscode.commands.registerCommand('ample.build', () => {
      const doc = vscode.window.activeTextEditor && vscode.window.activeTextEditor.document;
      if (doc && (doc.isUntitled || doc.uri.scheme !== 'file')) {
        vscode.window.showWarningMessage('AMPLE: save the song to a file before building it.');
        return undefined;
      }
      return run('Ample build', 'build', doc ? doc.fileName : undefined);
    }),
    vscode.commands.registerCommand('ample.openHelp', () => run('Ample help', 'help')),
    vscode.commands.registerCommand('ample.showHistory', () => run('Ample history', 'history')),
    vscode.commands.registerCommand('ample.restartServer', async () => {
      if (client) await client.stop();
      await start();
    }),
  );
}

function deactivate() {
  return client ? client.stop() : undefined;
}

module.exports = { activate, deactivate };
