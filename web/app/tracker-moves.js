// The moves of the music of a tracker block, in the menu of its card: into the song, out to a file, from a module to a text, and its tempo for the song.
// The server works them out (/api/tracker/song, TrackerMusicMoves.cs); the page writes the new files first and then the song, as one step of Undo. The Studio of Windows has the
// same lines in the same menu (SongDocument.Tracker.cs). @ample:tracker-moves
import { api } from './api.js';
import { applyText, flushEditor, readOnly, S } from './store.js';
import { toast } from './ui.js';

const bytesOf = (text) => Uint8Array.from(atob(text), (c) => c.charCodeAt(0));

/** Does a move ('extract', 'embed', 'editable' or 'tempo') on a block. Gives whether the song changed. */
export async function moveTracker(block, action) {
  if (readOnly()) { toast('This song is read-only.'); return false; }
  await flushEditor();
  const song = S.path, before = S.doc.text;
  try {
    const made = await api.post('/api/tracker/song', { action, song, block, baseVersion: S.doc.version });
    if (S.path !== song || S.doc.text !== before) throw new Error('The song changed meanwhile, so nothing was done. Do it again.');
    const files = made.files.map((f) => ({ path: f.path, bytes: bytesOf(f.data) })), text = files.map((f) => f.path).find((p) => p.endsWith('.ampletracker'));
    const { writeNewFiles } = await import('./tracker/hosts.js');
    await writeNewFiles(files);
    if (!(await applyText(made.text))) {
      if (files.length > 0) toast(`The song changed meanwhile. The new files are there: ${files.map((f) => f.path).join(', ')}.`);
      return false;
    }
    const said = {
      extract: `The music of ${block} is in ${text} now, and the block plays that file.`, embed: `The music of ${block} is kept in the song now. The file is still there.`,
      editable: `${block} plays ${text} now, which can be edited. The module stays as it is.`, tempo: 'The song has the tempo of the module.',
    }[action];
    toast([said, ...made.lost].join(' '));
    if (action === 'editable') await (await import('./tracker.js')).openTracker(block);
    return true;
  } catch (error) { toast(error.message); return false; }
}

/** The lines for the menu of a tracker block. */
export function trackerMoveItems(node) {
  if (readOnly()) return [];
  const file = String(node.params.file ?? '').replace(/\s#.*$/, '').trim().replace(/^"(.*)"$/, '$1'), text = /\.ampletracker$/i.test(file);
  const item = (label, action, title) => ({ label, title, fn: () => moveTracker(node.id, action) });
  return [
    ...(file && !text ? [item('Make it editable', 'editable', 'Writes the module as text with its samples next to it. The module stays as it is.')] : []),
    file ? item('Keep the music in the song', 'embed', 'The song then has everything but the samples. The file stays.')
      : item('Extract the music to a file', 'extract', 'Other songs can then use it too.'),
    item('Take the tempo of the module', 'tempo', 'The song gets the tempo and the meter of the module.'),
  ];
}
