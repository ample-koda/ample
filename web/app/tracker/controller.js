// The tracker editor without its picture: the text that is open, the grid state, and the changes one after another. The twin of
// src/Ample.Serendipity/Tracker/TrackerController.cs. A host (hosts.js) gives the text and takes the changes. @ample:tracker-controller
import { trackerEdit } from '../../lib/tracker/index.mjs';
import { LOOK_AT_SONGS } from '../../lib/tracker-host/tracker-document.mjs';
import { gridState, inside } from '../../lib/tracker-host/grid-model.mjs';
import { fillStatements, hasFill } from '../../lib/tracker-host/fill.mjs';

export const MEANWHILE = 'The text was changed meanwhile, so this change was not made. Do it again.';
export const NOT_EDITABLE = 'This is the original file. Make it editable first.';

/**
 * host: { name, readOnly, text(), read(text, signal) → document or null, apply(patches, files, text) → true or false, reading }.
 * on: { changed(), moved(), said(text), refused() }: changed after another module, moved after another place of the cursor.
 */
export class TrackerController {
  #work = Promise.resolve(); #stop = new AbortController(); #reads = 0;

  constructor(host, on, start = {}) {
    this.host = host;
    this.on = on;
    this.grid = gridState(start);
    /** The document of the text as it is now; its module may be null while the text cannot be read. */
    this.document = null;
    /** The last module that could be read: what the grid shows. */
    this.module = null;
    this.lost = [];       // what the last conversion lost, for the compatibility panel
    this.context = { sample: 1, slot: 1, tuning: 1 };
    this.waiting = false;  // a change is on its way
    this.closed = false;
  }

  get editable() { return !this.host.readOnly?.() && Boolean(this.document?.isText && this.document.module); }
  get problem() { return this.document && !this.document.module ? this.document.load.message : null; }
  /** Ends when everything that was asked is done. */
  get idle() { return this.#work; }

  #enqueue(job) {
    const next = this.#work.then(() => (this.closed ? false : job()));
    this.#work = next.catch((error) => { if (error?.name !== 'AbortError' && !this.closed) this.on.said(error?.message ?? String(error)); return false; });
    return this.#work;
  }

  /** Reads the text again, when it is another one. */
  refresh(force = false) { return this.#enqueue(() => this.#read(force)); }

  async #read(force) {
    const text = this.host.text(), read = ++this.#reads;
    if (!force && this.document && this.document.host === text) return true;
    this.waiting = true;
    this.on.pending?.(true);
    try {
      const now = await this.host.read(text, this.#stop.signal);
      if (this.closed || read !== this.#reads) return false;
      this.#take(now);
      return true;
    } finally {
      this.waiting = false;
      this.on.pending?.(false);
    }
  }

  #take(document) {
    this.document = document;
    if (document?.module) {
      this.module = document.module;
      this.grid = inside(this.grid, this.module);
    }
    this.on.changed();
  }

  /** Changes the grid state only. */
  set(change) {
    const next = change(this.grid);
    if (next === this.grid) return;
    this.grid = next;   // the first row may be anywhere: scrolling does not move the cursor
    this.on.moved();
  }

  /** Does a step: make(grid, module) gives { next, command, status, refused } or null. A step without a command is done at once. */
  do(make) {
    if (!this.module) return Promise.resolve(false);
    if (!this.waiting) {
      const step = make(this.grid, this.module);
      if (!step) return Promise.resolve(false);
      if (step.command === null) { this.#moved(step); return Promise.resolve(!step.refused); }
      // the cursor moves at once; the cell follows when the text took it
      this.grid = step.next;
      this.on.moved();
      return this.#enqueue(() => this.#run([step.command], step.status, [], step.next));
    }
    return this.#enqueue(async () => {
      const step = make(this.grid, this.module);
      if (!step) return false;
      this.#moved(step);
      return step.command === null ? !step.refused : this.#run([step.command], step.status, [], step.next);
    });
  }

  #moved(step) {
    this.grid = step.next;
    this.on.moved();
    if (step.status) this.on.said(step.status);
    if (step.refused) this.on.refused();
  }

  /** Runs one command, or one that make() gives when its turn comes. */
  run(command, done = '', files = []) { return this.runAll([command], done, files); }

  /** Runs commands as one step for Undo: all of them or none. A command may be a function of the module at that moment, which may answer { refused: why }. */
  runAll(commands, done = '', files = []) { return this.#enqueue(() => this.#run(commands, done, files, null)); }

  async #run(commands, done, files, next) {
    if (!this.document?.isText || this.host.readOnly?.()) return this.#refuse(NOT_EDITABLE);
    if (this.document.host !== this.host.text() && !(await this.#read(false))) return false;
    if (!this.document.module) return this.#refuse(`Repair the text first: ${this.document.load.message}`);
    const before = this.document, all = [...files], said = [];
    let now = before, selection = null, changed = false, elsewhere = false;
    for (const file of files) this.host.reading.put(file.path, file.bytes);
    for (const wanted of commands) {
      const command = typeof wanted === 'function' ? wanted(now.module) : wanted;
      if (!command) continue;
      if (command.refused) { this.#forgetFiles(all); return this.#refuse(command.refused); }
      const result = await this.host.reading.here.withSamples(now.folder, (samples) => now.apply(command, trackerEdit, samples), this.#stop.signal);
      said.push(...result.issues);
      if (result.problem) { this.#forgetFiles(all); return this.#refuse(result.problem); }
      if (result.selection) ({ selection } = result);
      if (result.patches.length === 0 && result.files.length === 0) continue;
      changed = true;
      if (result.elsewhere) elsewhere = true;
      for (const file of result.files) { all.push(file); this.host.reading.put(file.path, file.bytes); }
      const read = await this.host.read(now.patched(result.patches), this.#stop.signal);
      if (!read?.module) { this.#forgetFiles(all); return this.#refuse(read?.load.message ?? 'The change makes a text that cannot be read, so it was not made.'); }
      now = read;
    }
    if (!changed) { if (said[0]) this.on.said(said[0].message); return true; }
    if (this.host.text() !== before.host) { this.#forgetFiles(all); return this.#refuse(MEANWHILE); }
    if (!(await this.host.apply(now.host, all))) { this.#forgetFiles(all); await this.#read(true); return false; }
    if (next) this.grid = next;
    if (selection) this.grid = { ...this.grid, selection };
    if (commands.some((c) => c?.op === 'convert-format')) this.lost = said;
    this.#take(this.host.text() === now.host ? now : await this.host.read(this.host.text(), this.#stop.signal));
    const heard = said.filter((i) => i.severity > 0);
    if (heard.length > 0) this.on.said(`${heard[0].message}${heard.length > 1 ? ` (and ${heard.length - 1} more, see Compatibility)` : ''}`);
    else if (elsewhere) this.on.said(`${done ? `${done}. ` : ''}${LOOK_AT_SONGS}`);
    else if (done) this.on.said(`${done}.`);
    return true;
  }

  #forgetFiles(files) { for (const file of files) this.host.reading.forget(file.path); }

  #refuse(why) {
    this.on.said(why);
    this.on.refused();
    return false;
  }

  /** Changes the text itself (a fill line, the settings of the block): make(document) gives { patches, problem }; then(document) may change the result. */
  changeText(make, done = '', then = null) {
    return this.#enqueue(async () => {
      if (!this.document?.isText || this.host.readOnly?.()) return this.#refuse(NOT_EDITABLE);
      if (this.document.host !== this.host.text() && !(await this.#read(false))) return false;
      const before = this.document, { patches, problem } = make(before);
      if (problem) return this.#refuse(problem);
      if (patches.length === 0) return true;
      let read = await this.host.read(before.patched(patches), this.#stop.signal);
      const more = read?.module && then ? then(read) : null;   // a second change of the text that the first one makes, in the same step for Undo
      if (more?.problem) return this.#refuse(more.problem);
      if (more?.patches.length > 0) read = await this.host.read(read.patched(more.patches), this.#stop.signal);
      if (!read?.module) return this.#refuse(read?.load.message ?? 'The change makes a text that cannot be read, so it was not made.');
      if (this.host.text() !== before.host) return this.#refuse(MEANWHILE);
      if (!(await this.host.apply(read.host, []))) return false;
      this.#take(read);
      if (done) this.on.said(done);
      return true;
    });
  }

  /** Writes the notes of fill lines out as cells; lines is a Set of lines of the tracker text, or null for all. */
  bake(lines) { return this.changeText((d) => d.bake(lines, this.host.song ?? null), 'Baked the fill lines'); }

  /** Puts fill lines behind the last one, or in front of the first pattern; asCells writes their notes out in the same step. */
  addFills(lines, asCells, done) {
    let first = 0;
    return this.changeText((d) => {
      const old = d.text.split('\n'), fills = hasFill(d.text) ? fillStatements(d.text) : [];
      first = fills.length > 0 ? fills.at(-1).line + 1 : old.findIndex((l) => /^\s*pattern\s+\d/.test(l));
      if (first < 0) return { patches: [], problem: 'There is no pattern to fill.' };
      const start = old.slice(0, first).reduce((n, l) => n + l.length + 1, 0), indent = /^\s*/.exec(old[Math.min(first, old.length - 1)])[0], end = d.text.includes('\r\n') ? '\r\n' : '\n';
      const patch = [{ start: Math.min(start, d.text.length), length: 0, replacement: lines.map((l) => `${indent}${l}${end}`).join('') }];
      return { patches: d.part ? d.part.toSong(patch) : patch, problem: null };
    }, done, asCells ? (d) => d.bake(new Set(lines.map((_, i) => first + i)), this.host.song ?? null) : null);
  }

  close() {
    this.closed = true;
    this.#stop.abort();
  }
}
