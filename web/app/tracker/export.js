// The export of a module: a file for another tracker with everything that file cannot hold in a list, or its sound. The button says when something is lost, and what was seen is
// what is written: when the music changes in between, the new list is shown first. The same in the Studio and in Remix.
// The twin of src/Ample.Serendipity/Tracker/TrackerExportWindow.cs. @ample:tracker-export
import { lossCount, lossLine, planExport, TARGETS, writeExport } from '../../lib/tracker-host/export-plan.mjs';
import { safeStem } from '../../lib/tracker-host/paths.mjs';
import { loadedOf } from '../../lib/tracker-host/reader.mjs';
import { trackerSoundFiles } from '../../lib/tracker-host/sound-file.mjs';
import { makeZip } from '../../lib/zip.mjs';
import { choiceRow, shell } from './dialogs.js';
import { el } from './dom.js';
import { line } from './parts.js';

const PARTS = [['none', 'The mix'], ['channels', 'A file for every channel'], ['instruments', 'A file for every instrument']];
const LENGTHS = [['exact', 'As long as the module, to the sample'], ['bars', 'Whole bars of the song']], DEPTHS = [['float', '32-bit float'], ['16', '16-bit']];
const RATE = 44100;
let shown = null;

/** Hands a file to the browser as a download. */
export function save(blob, name) {
  const url = URL.createObjectURL(blob), anchor = el('a', { href: url, download: name, hidden: true });
  document.body.append(anchor);
  anchor.click();
  anchor.remove();
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

const choice = (name, options) => el('select', { 'aria-label': name }, options.map(([value, text]) => el('option', { value, textContent: text })));

/** The window; one at a time. */
class TrackerExport {
  #work = null; #plan = null; #songs = -1;

  constructor(view) {
    this.view = view;
    this.name = safeStem(view.host.name.replace(/\.[^.]+$/, ''));
    // the page may have more kinds of sound than the browser can make itself: exportSound of page
    const sounds = [['wav', 'Sound: WAV'], ...(view.page.exportSound ? [['flac', 'Sound: FLAC'], ['mp3', 'Sound: MP3']] : [])];
    this.target = choice('Export as', [...TARGETS.map((t) => [t.id, t.title]), ...sounds]);
    this.subsong = choice('Song in the module', []);
    this.parts = choice('Parts', PARTS);
    this.length = choice('Length', LENGTHS);
    this.depth = choice('Samples', DEPTHS);
    const row = (text, box) => choiceRow(text, box);
    this.rows = { subsong: row('Song in the module', this.subsong), parts: row('Parts', this.parts), length: row('Length', this.length), depth: row('Samples', this.depth) };
    this.said = el('p', { className: 'tkline', role: 'status' });
    this.head = el('p', { className: 'tkline' });
    this.losses = el('div', { role: 'list', className: 'tklosses', tabIndex: 0, 'aria-label': 'What is lost' });
    this.bar = el('progress', { max: 1, value: 0, hidden: true, 'aria-label': 'Progress' });
    this.go = el('button', { type: 'button', className: 'primary', textContent: 'Export', onclick: () => this.write() });
    this.shut = el('button', { type: 'button', textContent: 'Close', onclick: () => { if (this.#work) this.#work.abort(); else this.window.close(); } });
    this.window = shell(`Export ${view.host.name}`, [row('Export as', this.target), ...Object.values(this.rows), this.said, this.head, this.losses, this.bar], [this.go, this.shut], false);
    this.target.onchange = this.subsong.onchange = () => { this.said.textContent = ''; this.look(); };
    this.stopLooking = view.host.onChange?.(() => this.#again()) ?? (() => {});
    // the cross, Esc and the button all end here: what is running stops with the window that shows it
    this.ended = this.window.ended.then(() => { this.#work?.abort(); this.stopLooking(); clearTimeout(this.later); });
    this.look();
  }

  get sound() { return TARGETS.some((t) => t.id === this.target.value) ? null : this.target.value; }
  close() { this.window.close(); }
  focus() { this.target.focus(); }

  // the music changed while the window stands next to it: the list follows a moment later, but never under work that is going on
  #again() {
    clearTimeout(this.later);
    this.later = setTimeout(() => { if (!this.#work && !this.sound) this.look(); }, 400);
  }

  // the bytes of the module file itself, or null for a text
  async #original() {
    const { host, controller } = this.view;
    if (controller.document?.isText !== false) return null;
    const bytes = host.moduleBytes ? await host.moduleBytes() : await host.sampleFile(host.path);
    return bytes ? { bytes, extension: (/\.[^./]+$/.exec(host.path)?.[0] ?? '').toLowerCase() } : null;
  }

  #subsongs(module) {
    const { sequences } = module, kept = this.subsong.value;
    if (this.#songs !== sequences.length) {
      this.#songs = sequences.length;
      this.subsong.replaceChildren(...sequences.map((s, i) => el('option', { value: String(i + 1), textContent: `${i + 1}${s.name ? ` ${s.name}` : ''}` })));
      this.subsong.value = Number(kept) > 0 && Number(kept) <= sequences.length ? kept : '1';
    }
  }

  /** Works the list out for what is chosen. */
  look() {
    const { module, document: music } = this.view.controller, { sound } = this, manyFor = !['original', 'ampletracker'].includes(this.target.value);
    this.#plan = null;
    this.losses.replaceChildren();
    if (module) this.#subsongs(module);
    this.rows.subsong.hidden = Boolean(sound) || !manyFor || (module?.sequences.length ?? 0) < 2;
    this.rows.parts.hidden = this.rows.length.hidden = !sound;
    this.rows.depth.hidden = sound !== 'wav';
    this.go.textContent = 'Export';
    this.go.disabled = !module || Boolean(this.#work);
    if (!module) { this.head.textContent = this.view.controller.problem ?? 'There is no music to export.'; return; }
    if (sound) { this.head.textContent = 'The sound of the module from its beginning, with the settings of the block.'; return; }
    try {
      // the original is only fetched when it is written; here it is enough to know that there is one
      const original = music?.isText === false ? { bytes: null, extension: (/\.[^./]+$/.exec(this.view.host.path)?.[0] ?? '').toLowerCase() } : null;
      this.#show(planExport({ module, missing: music?.load?.missing ?? [] }, original, this.name, this.target.value, Number(this.subsong.value) || 1), module);
    } catch (error) {
      this.head.textContent = error.message;
      this.go.disabled = true;
    }
  }

  #show(plan, module) {
    const refused = plan.refusals.length > 0;
    this.#plan = refused ? null : { plan, module };
    this.go.disabled = refused || Boolean(this.#work);
    this.go.textContent = plan.losses.length > 0 ? 'Export with these losses' : 'Export';
    this.head.textContent = refused ? 'This cannot be exported like this:'
      : plan.losses.length > 0 ? `This format cannot hold everything. You lose ${lossCount(plan)}:` : 'Nothing is lost.';
    this.losses.replaceChildren(...plan.refusals.map((text) => el('div', { role: 'listitem', textContent: text })), ...plan.losses.map((loss) => {
      const go = el('button', { type: 'button', textContent: 'Go to first', 'aria-label': `Go to first: ${lossLine(loss)}`, onclick: () => this.view.goTo(loss.first) });
      return el('div', { role: 'listitem', className: 'tkloss' }, [el('span', { textContent: lossLine(loss) }), ...(loss.first?.pattern >= 0 ? [go] : [])]);
    }));
  }

  /** Does what the button says. */
  async write() {
    const { sound, view } = this, seen = this.#plan;
    if (this.#work || (!sound && !seen)) return;
    // the plan belongs to the music that was looked at
    if (!sound && seen.module !== view.controller.module) { this.look(); this.said.textContent = 'The music changed. Look at the list again.'; return; }
    const work = this.#work = new AbortController(), { signal } = work;
    for (const box of [this.go, this.target, this.subsong, this.parts, this.length, this.depth]) box.disabled = true;
    this.shut.textContent = 'Stop';
    this.bar.value = 0;
    this.bar.hidden = !sound;
    let done;
    try {
      done = sound ? await this.#writeSound(sound, signal) : await this.#writeModule(seen, signal);
    } catch (error) {
      done = signal.aborted ? 'Stopped; nothing was saved.' : error.message;
    } finally {
      this.#work = null;
      for (const box of [this.target, this.subsong, this.parts, this.length, this.depth]) box.disabled = false;
      this.shut.textContent = 'Close';
      this.bar.hidden = true;
    }
    if (!this.window.dialog.isConnected) return;
    this.look();
    this.said.textContent = done;
  }

  async #writeModule({ plan, module }, signal) {
    const original = plan.target === 'original' ? await this.#original() : null;
    signal.throwIfAborted();
    if (plan.target === 'original' && !original) throw new Error('The file of this module is not there any more.');
    const files = writeExport({ module }, original, plan, signal);
    if (files.length === 1) { save(new Blob([files[0].bytes]), files[0].path); return `Saved ${files[0].path}.`; }
    const name = files[0].path.replace(/\.[^.]+$/, '.zip');
    save(new Blob([makeZip(files.map((f) => ({ path: f.path, data: f.bytes })))], { type: 'application/zip' }), name);
    return `Saved ${name}: the text and ${files.length - 1} sample${files.length === 2 ? '' : 's'}.`;
  }

  async #writeSound(format, signal) {
    const options = { name: this.name, format, stems: this.parts.value, wholeBars: this.length.value === 'bars', floats: format === 'wav' && this.depth.value === 'float' };
    const { page, host, controller } = this.view, warnings = [];
    if (page.exportSound) {
      this.bar.removeAttribute('value');   // the server does not say how far it is
      await host.save?.();
      signal.throwIfAborted();
      const got = await page.exportSound(this.view, options, signal);
      signal.throwIfAborted();
      save(got.blob, got.name);
      return [`Saved ${got.name}.`, ...got.warnings].join(' ');
    }
    const state = await host.state(loadedOf(controller.document.load), RATE);
    const files = await trackerSoundFiles(state, options, (part) => { this.bar.value = part; }, signal, warnings);
    if (files.length === 1) save(new Blob(files[0].parts, { type: 'audio/wav' }), files[0].name);
    else {
      const parts = await Promise.all(files.map(async (f) => ({ path: f.name, data: new Uint8Array(await new Blob(f.parts).arrayBuffer()) })));
      signal.throwIfAborted();
      save(new Blob([makeZip(parts)], { type: 'application/zip' }), `${this.name}.zip`);
    }
    return [files.length === 1 ? `Saved ${files[0].name}.` : `Saved ${this.name}.zip: ${files.length} files.`, ...new Set(warnings)].join(' ');
  }
}

/** Opens the export of the editor, next to the pattern so that a loss can be looked at; format chooses what stands in it first. */
export function openTrackerExport(view, format = null) {
  if (shown && shown.view === view) shown.focus();
  else {
    shown?.close();
    const mine = shown = new TrackerExport(view);
    view.exporter = mine;   // it goes away with the editor
    mine.ended.then(() => { view.exporter = null; if (shown === mine) shown = null; });
  }
  if (format) { shown.target.value = format; shown.look(); }
  return shown;
}
