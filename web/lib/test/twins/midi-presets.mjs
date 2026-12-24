import { loadedText, padsFor, readPreset } from '../../midi-presets.mjs';

export default { read: ({ text }) => readPreset(text), fit: ({ items, voices }) => padsFor(items, voices), said: ({ used, total, what }) => loadedText(used, total, what) };
