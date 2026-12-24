// The small window with the sound of one channel, beside the name that was clicked: of a channel of a sequencer (sequencer.js) and of a voice of a drums block (here). A click beside it or
// Escape closes it. It lies over the view that is in front, so nobody is taken out of that view. @ample:rack
import { el, toast } from './ui.js';
import * as soundPlayer from './sound-player.js';
import { openProjectFilePicker } from './filepicker.js';
import { fieldWrites } from '../lib/field-writes.mjs';
import { parseVoiceMap, voiceSamplePath } from '../lib/stepseq-model.js';

/** Opens the window under a row. rows: its lines, each a list of nodes. Gives back the box; the first button of the first line has the focus. */
export function openSoundBox(name, row, rows) {
  document.querySelector('.sqsound')?.remove();
  const box = el('div', { className: 'sqsound', role: 'dialog', 'aria-label': `Sound of ${name}` }, [
    el('div', { className: 'row' }, [el('strong', { textContent: name }), el('span', { className: 'sp' }),
      el('button', { className: 'seqx', textContent: '✕', title: 'Close', 'aria-label': 'Close' })]),
    ...rows.map((nodes) => el('div', { className: 'row' }, nodes)),
  ]);
  const at = row.getBoundingClientRect();   // before anything is drawn again: the row can be another element then
  const close = () => { box.remove(); removeEventListener('pointerdown', outside, true); };
  const outside = (event) => { if (!box.contains(event.target) && !document.querySelector('dialog[open]')) close(); };
  box.querySelector('.seqx').onclick = close;
  box.onkeydown = (event) => { event.stopPropagation(); if (event.key === 'Escape') close(); };
  document.body.append(box);
  box.style.left = `${Math.max(8, Math.min(at.left + 40, innerWidth - box.offsetWidth - 8))}px`;
  box.style.top = `${Math.max(8, Math.min(at.bottom + 4, innerHeight - box.offsetHeight - 8))}px`;
  setTimeout(() => addEventListener('pointerdown', outside, true), 0);
  box.close = close;
  box.querySelectorAll('.row')[1]?.querySelector('button')?.focus();
  return box;
}

const bare = (text) => String(text ?? '').trim().replace(/^"|"$/g, '').trim();
const FIELDS = [['level', 'Level in dB', -24, 12], ['pan', 'Pan', -32, 32], ['tune', 'Pitch in semitones', -24, 24], ['swing', 'Swing in percent', 0, 60]];

/**
 * The sound of one voice of a drums block: hear it, the sample it plays, its level, place, pitch and swing.
 * @param {HTMLElement} row where it opens
 * @param {{ name: string, locked: boolean, params: () => Record<string, unknown>, voice: () => Record<string, number> | null, change: (patch: Record<string, number>) => Promise<unknown>,
 *   choose: (path: string) => Promise<unknown>, patterns: () => void }} of params: those of the block now; voice: the voice as it is written now; choose: gives it another sample; patterns:
 *   opens the full view of the patterns
 */
export function openVoiceSound(row, { name, locked, params, voice, change, choose, patterns }) {
  const say = (error) => toast(error.message || String(error));
  const map = () => parseVoiceMap(params().map), kit = () => (bare(params().kit).includes('/') ? bare(params().kit) : '');   // a kit without a folder is a built-in one
  const sample = () => {
    const mapped = map().get(name);
    return mapped?.startsWith('pack:') ? `${mapped}.wav` : voiceSamplePath(name, map(), kit());
  };
  const words = () => sample() || `the kit ${bare(params().kit) || 'of the block'}`;
  const path = el('span', { className: 'note', textContent: words(), title: words() });
  const play = () => { const file = sample(); return file ? soundPlayer.play(file) : null; };
  const hear = el('button', { className: 'sqhear', textContent: '▶ Hear it', onclick: () => {
    const heard = play();
    if (heard) heard.catch(say); else toast(`${name} comes from a kit that has no file for each voice: play the pattern to hear it.`);
  } });
  const pick = el('button', { textContent: 'Choose...', disabled: locked, onclick: async () => {
    const chosen = await openProjectFilePicker(sample().startsWith('pack:') ? '' : sample(), ['.wav'], 'file');
    if (chosen !== undefined && await choose(chosen)) { path.textContent = path.title = words(); show(); }
  } });
  const writes = fieldWrites(() => show());
  const inputs = FIELDS.map(([key, label, min, max]) => {
    const input = el('input', { type: 'number', className: 'seqn', min, max, step: 1, 'aria-label': `${label} of ${name}` });
    input.dataset.key = key;
    input.oninput = () => writes.typing(key);
    input.onblur = () => writes.leave(key);   // after its change
    input.onchange = () => {
      const typed = input.value.trim();
      if (input.validity.badInput || (typed === '' && key !== 'swing')) { toast(`${label} takes a number from ${min} to ${max}.`); writes.leave(key); show(); return; }
      const value = typed === '' ? -1 : Math.max(min, Math.min(max, Math.round(Number(typed))));   // an empty swing: that of the block
      writes.write(key, () => change({ [key]: value })).catch(say);
    };
    return input;
  });
  function show() {
    const now = voice() ?? {}, builtin = !kit() && !map().has(name);
    for (const input of inputs) {
      const { key } = input.dataset, unused = builtin && (key === 'pan' || key === 'tune');   // as in the step grid: the built-in sound has neither
      if (writes.free(key)) input.value = key === 'swing' && !(now.swing >= 0) ? '' : String(now[key] ?? 0);
      input.disabled = locked || unused;
      input.title = unused ? 'Not used by the built-in sound' : key === 'swing' ? 'Empty: that of the block' : '';
    }
  }
  show();
  const lines = inputs.map((input, i) => el('label', {}, [`${FIELDS[i][1]} `, input]));
  let box = null;
  const all = el('button', { textContent: 'Patterns view', title: 'All voices of this block with their samples, in a view of its own', onclick: () => { box.close(); patterns(); } });
  box = openSoundBox(name, row, [[hear, path, pick], lines.slice(0, 2), lines.slice(2), [all]]);
  play()?.catch(say);
  return box;
}
