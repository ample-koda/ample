// Opening and saving a preset of mappings or pads: a file the person chooses, never one that a project names (M25). @ample:midi-devices
import { el } from './ui.js';
import { MOST_BYTES } from '../lib/midi-presets.mjs';

/** The text of a file the person chooses, or null; one that is too large is read as an empty text, which is no preset. */
export function openPreset() {
  return new Promise((resolve) => {
    const input = el('input', { type: 'file', accept: '.json,application/json' });
    input.onchange = async () => { const [file] = input.files; resolve(!file ? null : file.size > MOST_BYTES ? '' : await file.text()); };
    input.addEventListener('cancel', () => resolve(null));
    input.click();
  });
}
export function savePreset(name, text) {
  const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }));
  el('a', { href: url, download: name.replace(/[^\w.-]+/g, '-') }).click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
