// A sound that is dropped on the channel rack of the song (issues 9 and 49): on a drum channel or a drum voice it becomes what that row plays; anywhere else it is a channel of its own. A channel
// lives in a sequencer: the one under the mouse, else the first of the song, else a new one with this sound. The Studio has the same rules in ChannelRackSong.DropOf
// (spec-tests/nectar/rack-drop.json). @ample:rack
import { toast } from './ui.js';
import { asWav, undoAction } from './new-sound.js';
import { dragHasFiles, draggedFile } from './dragfile.js';
import { uploadProjectFiles } from './filepicker.js';
import { rackDrop } from '../lib/rack-model.mjs';
import { hideTag, showTag } from './sequencer-gestures.js';

const AUDIO = /\.(wav|mp3|flac|ogg|aif|aiff)$/i;
const baseName = (path) => path.split('/').pop();

/**
 * Lets a rack take sounds.
 * @param {HTMLElement} host what takes them
 * @param {{ rows: () => object[], rowOf: (event: DragEvent) => object | null, why: () => string, replace: (row: object, path: string) => Promise<boolean>, add: (block: string | null, sounds: {
 * name: string,
 *   file: string }[]) => Promise<boolean> }} rack why: why nothing can be dropped now, or ''; replace: the row plays this file; add: channels in a sequencer, or in a new one (null)
 */
export function wireRackDrop(host, rack) {
  const reasonOf = (own, row) => {
    if (rack.why()) return rack.why();
    if (!own) return '';
    if (own.isDir) return 'a folder is no sound: drop one of its files';
    if (!AUDIO.test(own.path)) return 'no channel plays this kind of file';
    return rackDrop(rack.rows(), row, own.path).why ?? '';
  };
  const clear = () => { hideTag(); host.classList.remove('drop-ok'); host.querySelectorAll('.drop-on').forEach((x) => x.classList.remove('drop-on')); };
  host.addEventListener('dragover', (event) => {
    const own = draggedFile();
    if (!own && !dragHasFiles(event)) return;
    event.preventDefault(); event.stopPropagation();
    const row = rack.rowOf(event), why = reasonOf(own, row), name = own ? baseName(own.path) : 'a sound';
    clear();
    event.dataTransfer.dropEffect = why ? 'none' : 'copy';
    if (why) { showTag(event, `${name}: ${why}`, true); return; }
    const plan = rackDrop(rack.rows(), row, own?.path ?? '');
    if (plan.kind === 'replace') event.target.closest('.rack-row')?.classList.add('drop-on'); else host.classList.add('drop-ok');
    showTag(event, plan.kind === 'replace' ? `${name} on ${row.name}` : `${name}: a new channel${plan.block ? ` of ${plan.block}` : ''}`);
  });
  host.addEventListener('dragleave', (event) => { if (!host.contains(event.relatedTarget)) clear(); });
  host.addEventListener('drop', async (event) => {
    const own = draggedFile(), files = [...(event.dataTransfer?.files ?? [])], row = rack.rowOf(event);
    clear();
    if (!own && !files.length) return;
    event.preventDefault(); event.stopPropagation();
    const why = reasonOf(own, row);
    if (why) { toast(`${own ? baseName(own.path) : 'This'}: ${why}.`); return; }
    try {
      const paths = own ? [own.path] : (await uploadProjectFiles(files, 'samples', () => {})).filter(Boolean).map((r) => r.converted || r.path);
      const fit = paths.filter((path) => AUDIO.test(path));
      if (!fit.length) { toast(`${baseName(paths[0] ?? 'This file')} is no sound.`); return; }
      const plan = rackDrop(rack.rows(), row, fit[0]);
      if (plan.why) { toast(`${plan.why}.`); return; }
      if (plan.kind === 'replace' && fit.length === 1) {
        const file = await asWav(fit[0]);
        if (await rack.replace(row, file)) toast(`${row.name} plays ${baseName(file)} now.`, undoAction());
        return;
      }
      const sounds = [];
      for (const path of fit) sounds.push({ name: baseName(path).replace(/\.[^.]+$/, ''), file: await asWav(path) });
      const block = plan.kind === 'replace' ? rackDrop(rack.rows(), null, '').block : plan.block;
      if ((await rack.add(block, sounds)) && block) toast(sounds.length > 1 ? `${sounds.length} new channels of ${block}.` : `${sounds[0].name} is a new channel of ${block}.`, undoAction());
    } catch (error) { toast(error.message || String(error)); }
  });
}
