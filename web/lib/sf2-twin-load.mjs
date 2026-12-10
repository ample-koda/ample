// The lazy loading of a SoundFont for the browser twin (sf2-twin-*.mjs): GET /api/soundfont/subset sends a small .sf2 with only the presets a
// block plays (and the General MIDI fallbacks the build would take when the font lacks one), so a 215 MB pack is never fetched whole. The server
// keeps each subset by the font's SHA-256 and the preset list; this page keeps the read fonts of the last few requests.
import { readSf2 } from './sf2-twin-font.mjs';

const KEEP = 4;
const loaded = new Map();   // url -> Promise of a read font (the newest last)

/** The preset a gm block asks for: a drum channel (9) with bank 0 plays the kit bank 128, as the build. */
export function presetOf(params) {
  const int = (value, fallback) => { const t = String(value ?? '').replace(/^"|"$/g, '').trim(); return t === '' ? fallback : Math.trunc(Number(t)); };
  const bank = int(params.bank, 0), program = int(params.program, 0), channel = int(params.channel, -1);
  return `${channel === 9 && bank === 0 ? 128 : bank}:${program}`;
}

/** The address of the subset of a font for some presets (bank:program texts). */
export function subsetUrl(file, presets) {
  const list = [...new Set(presets)].sort();
  return `/api/soundfont/subset?${new URLSearchParams({ file, presets: list.join(',') })}`;
}

/**
 * The font (readSf2) with the presets asked, loaded once per page for the same file and presets. Rejects when the server refuses (a 24-bit or SF3 font,
 * a missing file, too many presets): the caller then plays the built take.
 */
export function loadSubset(file, presets, token, fetcher = globalThis.fetch) {
  const url = subsetUrl(file, presets);
  if (loaded.has(url)) {
    const font = loaded.get(url);
    loaded.delete(url); loaded.set(url, font);
    return font;
  }
  const font = (async () => {
    const response = await fetcher(url, { headers: { 'X-Ample-Token': token } });
    if (!response.ok) throw new Error(`The SoundFont ${file} could not be sent to the browser (${response.status}).`);
    return readSf2(new Uint8Array(await response.arrayBuffer()));
  })();
  loaded.set(url, font);
  font.catch(() => { if (loaded.get(url) === font) loaded.delete(url); });   // a failed load is tried again next time
  while (loaded.size > KEEP) loaded.delete(loaded.keys().next().value);
  return font;
}
