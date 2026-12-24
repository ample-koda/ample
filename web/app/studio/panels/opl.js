// The opl block in its window: the presets, what the sound comes from, and the panel of the FM sound that the tracker has too (tracker/panel-opl.js). Text stays the source:
// every control is one change of the song, one step of Undo. The twin of src/Ample.Serendipity/OplWindow.cs. @ample:opl
import { S, applyText } from '../../store.js';
import { el, toast } from '../../ui.js';
import { blockParameters } from '../../../lib/clientside-sampler-two.mjs';
import { setOplBytes, setOplConnection, setOplField, setOplPreset } from '../../../lib/tracker-host/opl-editing.mjs';
import { OPL_PRESETS, oplFromHex } from '../../../lib/tracker-host/opl-sound.mjs';
import { readOplBlock } from '../../opl-live.js';
import { OplPanel } from '../../tracker/panel-opl.js';
import { registerStudioPanel } from './registry.js';

const headerOf = (block) => S.doc?.blocks.find((b) => b.name === block)?.line;
const linesOf = () => String(S.doc?.text ?? '').split(/\r?\n/);
const plain = (value) => String(value ?? '').trim().replace(/^"(.*)"$/s, '$1').trim();

export function oplPanel(context) {
  if (headerOf(context.block) === undefined) return null;
  let patch = null, asked = 0;
  const note = el('p', { className: 'note', role: 'status' });
  const presets = el('select', { 'aria-label': 'Preset', disabled: context.readOnly, title: 'Takes the place of the sound of the block, also of its file' },
    [el('option', { value: '', textContent: 'own file', hidden: true }), ...['none', ...OPL_PRESETS.map(([name]) => name)].map((name) => el('option', { value: name, textContent: name }))]);

  // one change of the text: from the song as it is at that moment
  const write = async (edit) => {
    const header = headerOf(context.block);
    if (context.readOnly || header === undefined) return false;
    const made = edit(linesOf(), header);
    if (made.error) { toast(made.error); return false; }
    const next = made.lines.join('\n');
    if (next !== S.doc.text && !(await applyText(next))) return false;
    await show();
    return true;
  };
  const panel = new OplPanel({
    grows: true, say: toast,
    change: (field, value) => write((lines, header) => setOplField(lines, header, patch, field, value)),
    connect: (word) => write((lines, header) => setOplConnection(lines, header, word)),
    replace: (next) => write((lines, header) => setOplBytes(lines, header, next)),
  });
  presets.onchange = async () => { if (!(await write((lines, header) => setOplPreset(lines, header, presets.value)))) show(); };

  async function show() {
    const mine = ++asked, header = headerOf(context.block);
    if (header === undefined) { panel.show(null); note.textContent = 'The block is not in the song.'; return; }
    const params = blockParameters(linesOf(), header, undefined, null), file = plain(params.file);
    presets.value = file ? '' : plain(params.preset) || 'none';
    note.textContent = !file ? 'Every value you change is written in the block and goes over the preset.'
      : oplFromHex(file) ? 'The sound is written as bytes.' : `The sound comes from ${file}. A change writes its bytes in the song; the file stays as it is.`;
    try {
      const sound = await readOplBlock({ title: context.block, params });
      if (mine !== asked) return;
      patch = { bytes: sound.bytes };
      panel.show(patch, !context.readOnly);
    } catch (error) {
      if (mine !== asked) return;
      patch = null;
      panel.show(null);
      note.textContent = `${error.message}. Choose a preset, or repair it in the source.`;
    }
  }

  const element = el('section', { className: 'studio-live-panel opl-controls', 'aria-label': 'OPL sound' }, [
    el('div', { className: 'studio-eq-controls' }, [el('label', {}, [el('span', { textContent: 'Preset ' }), presets])]), note, panel.element,
  ]);
  element.onpointerdown = (event) => event.stopPropagation();
  element.onclick = (event) => event.stopPropagation();
  panel.show(null);
  show();
  return element;
}

registerStudioPanel('opl', oplPanel);
