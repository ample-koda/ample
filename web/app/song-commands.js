// What the commands of the song and its files do (the palette, the File menu and the key sets call these; web/app/keymap.js names them). Every one goes through the function
// the button of the page already uses, so there is no second way to save, build or export.
import { api } from './api.js';
import { ask, el, toast } from './ui.js';
import { S, redo, undo } from './store.js';
import { behaviour } from './workflow.js';
import { nextVersion } from '../lib/next-version.mjs';

const open = (path) => document.dispatchEvent(new CustomEvent('ample:open', { detail: path }));

/** A new song: at once, with a name that is asked at the first save, or by the form that asks for the name first (the behaviour `song.new`). */
export async function newSong() {
  if (behaviour('song.new') === 'at-once') {
    const { openUntitled } = await import('./tabs.js');
    await openUntitled(behaviour('song.template'));
    return;
  }
  const [{ addNew }, kinds] = await Promise.all([import('./projectpanel.js'), api.get('/api/project/kinds')]);
  await addNew(kinds.find((kind) => kind.id === 'song'), '');
}

/** The form with the templates: a name and what the song starts from. The one of the workflow stands first. */
export async function newSongFromTemplate() {
  const { templates } = await api.get('/api/songs/templates'), first = behaviour('song.template');
  const ordered = [...templates.filter((t) => t.id === first), ...templates.filter((t) => t.id !== first)];
  const name = el('input', { id: 'new-song-name', type: 'text', value: 'new-song', 'aria-label': 'Name of the new song' });
  const about = el('p', { className: 'note', id: 'new-song-about', textContent: ordered[0].description });
  const kind = el('select', { id: 'new-song-template', 'aria-label': 'Start from' }, ordered.map((t) => el('option', { value: t.id, textContent: t.label })));
  kind.onchange = () => { about.textContent = ordered.find((t) => t.id === kind.value).description; };
  const rows = [el('label', { className: 'untitled-row' }, ['name ', name]), el('label', { className: 'untitled-row' }, ['start from ', kind]), about];
  if (!(await ask('New song from template', 'A name is letters, digits, _ and -.', [{ label: 'Cancel', value: false }, { label: 'Create', value: true, primary: true }], rows))) return;
  const made = await api.post('/api/songs', { name: name.value.trim(), template: kind.value });
  open(made.path);
  toast(`Created ${made.path}`);
}

export const openProjectList = () => import('./projects.js').then((m) => m.openProjects('recent'));
export const openProjectSettings = () => import('./projects.js').then((m) => m.openProjects('settings'));
export const saveAllFiles = () => import('./tabs.js').then((m) => m.saveAll());
/** Save as the Save button does: a new song is asked for its name first. */
export const saveSong = () => {
  const button = document.querySelector('#btn-save');
  if (button?.disabled) { toast('There is nothing to save.'); return; }
  button?.click();
};
export const undoStep = () => (S.undo.length ? undo() : toast('Nothing to undo.'));
export const redoStep = () => (S.redo.length ? redo() : toast('Nothing to redo.'));

/** Writes the song as it is now to the next free name (song_2, song_3 ...) and goes on in that one. The song before it stays as it is. */
export async function saveNewVersion() {
  if (!S.path || S.peek) { toast('Open a song first.'); return; }
  const { applyBeforeSave } = await import('./savecontrol.js');
  await applyBeforeSave();
  const slash = S.path.lastIndexOf('/'), folder = slash < 0 ? '' : S.path.slice(0, slash);
  const names = (await api.get('/api/docs')).filter((path) => (path.lastIndexOf('/') < 0 ? '' : path.slice(0, path.lastIndexOf('/'))) === folder)
    .map((path) => path.slice(folder ? folder.length + 1 : 0).replace(/\.amplet$/i, ''));
  const name = nextVersion(S.path.slice(slash + 1).replace(/\.amplet$/i, ''), names);
  const made = await api.post('/api/doc/save-as', { path: S.path, name, folder });
  open(made.path);
  toast(`Saved a new version: ${made.path}`);
}

export const exportWav = () => import('./project-export.js').then((m) => m.exportSong('wav'));
export const exportMp3 = () => import('./project-export.js').then((m) => m.exportSong('mp3'));
export const exportOptions = () => import('./project-export.js').then((m) => m.exportOptionsDialog());

/** Closes the windows that float over the page (AMPLE Jam, the panels of blocks, the keyboard); a question that waits for an answer stays, and no song is closed. */
export async function closeWindows() {
  const windows = [...document.querySelectorAll('dialog[open]')].filter((d) => !d.matches(':modal'));
  for (const dialog of windows) {
    const cross = dialog.querySelector('.mls-close, .window-close, [data-close]');
    if (cross) cross.click(); else dialog.close();
  }
  if (!windows.length) toast('No loose window is open.');
}

/** The tempo box of the transport, or the source of the composition line when the bar has none. */
export async function focusTempo() {
  const box = document.querySelector('#tb-tempo, [data-transport="tempo"]');
  if (box) { box.focus(); box.select?.(); return; }
  (await import('./source.js')).gotoLine(1);
}
