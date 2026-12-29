// The tracker workspace: the transport, the orders, the pattern, the side panels and the status line. It stands on its own: a page (the web Studio, Remix) gives it
// what belongs to a page. The twin of src/Ample.Serendipity/Tracker/TrackerView.cs. @ample:tracker-view
import { click, rowsOf, statusLine, TrackerColumn, typeKey } from '../../lib/tracker-host/grid-model.mjs';
import { chordOf, keyMeaning } from '../../lib/tracker-host/keys.mjs';
import { beside } from '../../lib/tracker-host/paths.mjs';
import { wavOf } from '../../lib/tracker-host/take.mjs';
import { TrackerAround } from './around.js';
import { TrackerController } from './controller.js';
import { showMenu } from '../../lib/menu-shell.mjs';
import { ask } from './dialogs.js';
import { el, small } from './dom.js';
import { TrackerGrid } from './grid.js';
import { TrackerHeads } from './heads.js';
import { TrackerOrders } from './orders.js';
import { TrackerPads } from './pads.js';
import { TrackerEnvelopePanel } from './panel-envelope.js';
import { TrackerInstrumentPanel } from './panel-instrument.js';
import { TrackerSamplePanel } from './panel-sample.js';
import { TrackerCompatibilityPanel, TrackerMessagePanel, TrackerPluginPanel, TrackerSongPanel, TrackerTuningPanel } from './panels-song.js';
import { tool } from './parts.js';
import { changeSettings, onSettings, openSettings, trackerSettings } from './settings.js';
import { shown, TrackerCommands } from './view-commands.js';
import { TrackerTransport } from './view-play.js';

const SAID_FOR = 6000;   // how long a line stays before the place comes back, in ms
const SOUNDS = ['.wav', '.flac', '.mp3', '.ogg', '.aif', '.aiff'];
const PANELS = [
  ['Instrument', TrackerInstrumentPanel], ['Sample', TrackerSamplePanel], ['Envelope', TrackerEnvelopePanel], ['Song', TrackerSongPanel], ['Tuning', TrackerTuningPanel],
  ['Plugins', TrackerPluginPanel], ['Compatibility', TrackerCompatibilityPanel], ['Message', TrackerMessagePanel],
];
let made = 0;

/**
 * page: { menu(x, y, items)?, file({ accept, title })? → a path of the project or null, pack()?, record(use)?, playInSong(block)?, openExport(view)?, plugins()?, context() → an
 * audio context, onMidi(listener, wants)? → what stops it, reopen(what)? }.
 */
export class TrackerView {
  #saidTimer = 0; #offs = []; #asked = false; #moving = false; #hinted = false; #panel = 'Instrument'; #pendingTimer = 0;

  constructor(host, page) {
    this.host = host;
    this.page = page;
    this.id = `tracker-${++made}`;
    this.statusText = '';
    const s = trackerSettings();
    this.controller = new TrackerController(host, {
      changed: () => this.#changed(), moved: () => this.#moved(), said: (text) => this.say(text), refused: () => this.#refresh(), pending: (on) => this.#pending(on),
    }, { keepTiming: s.keepTiming, wrapOrders: s.wrapOrders, chordChannels: s.chordChannels });
    this.around = new TrackerAround(this);
    this.commands = new TrackerCommands(this);
    this.grid = new TrackerGrid(this.controller, () => ({ ...trackerSettings(), ...(small() && this.phoneFont ? { fontSize: this.phoneFont } : {}) }), {
      command: (id) => this.commands.do(id), piano: (offset, down) => this.transport.piano(offset, down), typed: (character) => this.type(character), menu: (x, y) => this.commands.open(x, y),
      fontSize: (n) => this.fontSize(n), laidOut: () => this.heads?.read(),
    });
    this.heads = new TrackerHeads(this);
    this.transport = new TrackerTransport(this, () => page.context());
    this.orders = new TrackerOrders(this);
    this.panels = new Map(PANELS.map(([name, Panel]) => [name, new Panel(this)]));
    this.pads = new TrackerPads(this);
    this.#build();
    const listen = (target, type, f, options) => { target.addEventListener(type, f, options); this.#offs.push(() => target.removeEventListener(type, f, options)); };
    listen(this.element, 'keydown', (e) => this.#keys(e));
    listen(this.grid.element, 'paste', (e) => { const text = e.clipboardData?.getData('text/plain'); if (text) { e.preventDefault(); this.commands.pasteText(text); } });
    listen(globalThis, 'resize', () => this.#resized());
    this.#offs.push(onSettings((now) => {
      this.controller.set((g) => ({ ...g, keepTiming: now.keepTiming, wrapOrders: now.wrapOrders, chordChannels: now.chordChannels }));
      this.grid.restyle();
    }), host.onChange(() => this.controller.refresh()), host.onBlock?.(() => { this.#refreshPanel(); this.transport.changed(); }) ?? (() => {}));
    const hasKeys = () => this.element.contains(document.activeElement) && this.grid.element === document.activeElement;
    const midi = page.onMidi?.((kind, pitch, velocity) => this.transport.midi(kind, pitch, velocity), hasKeys);
    if (midi) this.#offs.push(midi);
  }

  #build() {
    const { host } = this;
    this.original = el('div', { className: 'tknotice', hidden: true }, [
      el('span', { textContent: 'This is the original file. Make it editable to change it.' }),
      ...(host.makeEditable ? [tool('Make it editable', 'Make it editable', 'Writes the module as text with its samples next to it. The original file stays as it is.',
        () => this.makeEditable())] : []),
    ]);
    this.broken = el('div', { className: 'tknotice bad', role: 'alert', hidden: true });
    this.patternTitle = el('h2', { className: 'tktitle' });
    this.wait = el('span', { className: 'tkpending', role: 'status', hidden: true, textContent: 'Reading…' });
    this.status = el('div', { className: 'tkstatus', role: 'status' });
    this.tabs = el('div', { className: 'tktabs', role: 'tablist', 'aria-label': 'Panels' }, PANELS.map(([name]) => {
      const tab = el('button', { type: 'button', role: 'tab', id: `${this.id}-tab-${name}`, textContent: name, 'aria-controls': `${this.id}-side`, onclick: () => this.showPanel(name) });
      tab.addEventListener('keydown', (e) => {
        const names = PANELS.map(([n]) => n), at = names.indexOf(name), to = { ArrowRight: at + 1, ArrowLeft: at - 1, Home: 0, End: names.length - 1 }[e.key];
        if (to === undefined) return;
        const next = names[(to + names.length) % names.length];
        this.showPanel(next);
        document.getElementById(`${this.id}-tab-${next}`).focus();
        e.preventDefault();
        e.stopPropagation();
      });
      return tab;
    }));
    this.sideBody = el('div', { className: 'tksidebody', role: 'tabpanel', id: `${this.id}-side`, tabIndex: -1 });
    this.side = el('section', { className: 'tkside', 'aria-label': 'Values' }, [this.tabs, this.sideBody]);
    this.patternArea = el('section', { className: 'tkpattern', 'aria-label': 'Pattern' }, [
      el('div', { className: 'tkbar' }, [
        this.patternTitle, this.wait, tool('-', 'Smaller text', 'Smaller text (Ctrl and the wheel)', () => this.fontSize(this.#fontNow - 1)),
          tool('+', 'Larger text', 'Larger text (Ctrl and the wheel)', () => this.fontSize(this.#fontNow + 1)),
        tool('Pattern…', 'Pattern menu', 'Everything that can be done with the pattern', (e) => { const box = e.currentTarget.getBoundingClientRect(); this.commands.open(box.left, box.bottom); }),
      ]), this.heads.element, this.grid.element,
    ]);
    // on a phone the areas stand one at a time
    this.areas = el('div', { className: 'tkareas', role: 'group', 'aria-label': 'Part of the editor' }, [['pattern', 'Pattern'], ['orders', 'Orders'], ['side', 'Values']]
      .map(([area, textContent]) => el('button', { type: 'button', textContent, 'data-area': area, onclick: () => this.showArea(area) })));
    this.element = el('div', { className: 'tktracker', id: this.id, 'data-area': 'pattern' }, [
      this.original, this.broken, this.transport.element, this.areas, el('div', { className: 'tkmain' }, [this.orders.element, this.patternArea, this.side]), this.pads.element, this.status,
    ]);
    this.showArea('pattern');
    this.showPanel('Instrument', false);
  }

  get playing() { return this.transport.playing; }
  /** The player, or null while nothing sounded yet. */
  get sound() { return this.transport.player; }
  play(what) { return this.transport.play(what); }
  settings() { return openSettings(); }
  menu(x, y, items) { (this.page.menu ?? showMenu)(x, y, items); }
  commandItems(menu, start = null, at = {}) { return this.commands.items(menu, start, at); }
  askCommand(op, start = null, at = {}) { return this.commands.ask(op, start, at); }

  /** Reads the text for the first time. The pattern has the keys from the start: it keeps them until there is a module. */
  async open(place = null) {
    this.focus();
    await this.controller.refresh(true);
    if (this.controller.closed) return false;
    if (place) this.goTo(place);
    if (!this.element.contains(document.activeElement)) this.focus();
    this.grid.answer();
    return Boolean(this.controller.module);
  }

  /** The keys go to the pattern; on a phone that would only bring the keyboard up. */
  focus() { if (!small()) this.grid.element.focus(); }

  get #fontNow() { return small() && this.phoneFont ? this.phoneFont : trackerSettings().fontSize; }
  fontSize(size) {
    const to = Math.min(24, Math.max(9, Math.round(size)));
    if (small()) { this.phoneFont = to; this.grid.restyle(); } else changeSettings({ fontSize: to });
  }

  /** Types a sign in the pattern: a digit, a letter of an effect. */
  type(character) { return this.controller.do((g, m) => (g.record && !this.allowed() ? null : typeKey(g, m, character))); }

  showArea(area) {
    this.element.dataset.area = area;
    for (const button of this.areas.children) button.setAttribute('aria-pressed', String(button.dataset.area === area));
    if (area === 'pattern') this.grid.layOut();
    if (area === 'side' && this.controller.module) this.#refreshPanel();
  }

  showPanel(name, bring = true) {
    this.#panel = name;
    for (const tab of this.tabs.children) { const on = tab.textContent === name; tab.setAttribute('aria-selected', String(on)); tab.tabIndex = on ? 0 : -1; }
    this.sideBody.setAttribute('aria-labelledby', `${this.id}-tab-${name}`);
    this.sideBody.replaceChildren(this.panels.get(name).element);
    if (bring && small()) this.showArea('side');
    this.#refreshPanel();
  }

  #refreshPanel() { if (this.controller.module) this.panels.get(this.#panel).refresh(); }

  #changed() {
    const { controller, host } = this, { module, problem } = controller;
    this.original.hidden = !host.readOnly?.() || host.kind !== 'module';
    this.broken.hidden = !problem;
    this.broken.textContent = problem ? `${module ? 'This text cannot be read, so the last module that could be read is shown. ' : ''}${problem}` : '';
    this.element.classList.toggle('empty', !module);
    if (!module) return;
    this.grid.layOut();
    this.#refresh();
    this.transport.changed();
  }

  #refresh() {
    if (!this.controller.module) return;
    this.grid.draw();
    this.orders.read();
    this.heads.read();
    this.transport.read();
    this.pads.read();
    this.#refreshPanel();
    this.#showPlace();
  }

  #moved() {
    if (!this.controller.module) return;   // a setting may change while the text is still read; what is drawn then has it
    // a hand that moves the cursor stops the pattern from walking away under it
    if (this.playing && this.controller.grid.follow && !this.controller.grid.record && !this.#moving && this.#leftTheRow()) {
      this.controller.grid = { ...this.controller.grid, follow: false };
      if (!this.#hinted) { this.#hinted = true; this.say('Follow is off, because you moved the cursor. "Follow" goes along with the music again.'); }
    }
    this.grid.draw();
    this.orders.show();
    this.transport.read();
    if (this.#moving) return;   // the panels do not change with the row that sounds
    this.heads.read();
    this.pads.read();
    this.#refreshPanel();
    if (!this.#saidTimer) this.#showPlace();
  }

  #leftTheRow() {
    const { grid } = this.controller, last = this.#lastPlace;
    return last !== null && (grid.order !== last.order || grid.pattern !== last.pattern || grid.row !== last.row);
  }
  #lastPlace = null;

  /** Moves the cursor with the music: change() may set the state. */
  following(change) {
    this.#moving = true;
    try { change(); } finally { this.#moving = false; }
    const { order, pattern, row } = this.controller.grid;
    this.#lastPlace = { order, pattern, row };
  }

  /** The row that sounds, the frames since it began and the rate; null when it stops. */
  showPlaying(row, frames, rate) {
    this.grid.play(row);
    if (!row) this.#lastPlace = null;
    this.panels.get('Envelope').playing(row, frames, rate);
  }

  #showPlace() {
    const { grid, module } = this.controller, { name } = module.patterns[grid.pattern] ?? { name: '' };
    this.patternTitle.textContent = `Pattern ${String(grid.pattern).padStart(2, '0')}${name ? ` ${name}` : ''} (${rowsOf(grid, module)} rows)`;
    if (!this.#saidTimer) this.status.textContent = statusLine(grid, module);
  }

  /** Says something in the status line; after a while the place comes back. */
  say(text) {
    if (!text) return;
    this.statusText = text;
    this.status.textContent = text;
    clearTimeout(this.#saidTimer);
    this.#saidTimer = setTimeout(() => { this.#saidTimer = 0; if (this.controller.module && !this.controller.closed) this.#showPlace(); }, SAID_FOR);
  }

  // a large text takes a moment to read: that is only said when it does
  #pending(on) {
    clearTimeout(this.#pendingTimer);
    if (on) this.#pendingTimer = setTimeout(() => { this.wait.hidden = false; }, 150);
    else this.wait.hidden = true;
  }

  /** Whether a change may be made now; in a module file the first key with Record on asks whether it must be made editable. */
  allowed() {
    if (this.controller.editable) return true;
    if (this.controller.grid.record && !this.#asked && this.host.makeEditable) { this.#asked = true; this.makeEditable(true);
      } else this.say(this.controller.problem ?? 'This is the original file. Make it editable first.');
    return false;
  }

  async makeEditable(first = false) {
    const { module } = this.controller;
    if (!this.host.makeEditable || !module) return false;
    if (first && !(await ask('Make it editable?', 'The original file stays as it is. AMPLE writes the module as text, with its samples next to it, and this opens instead.', [
      { label: 'Make it editable', value: true, primary: true }, { label: 'Cancel', value: false }]))) return false;
    try {
      const what = await this.host.makeEditable(module);
      if (what) this.page.reopen?.(what);
      return true;
    } catch (error) { this.say(error.message); return false; }
  }

  /** Goes to a place in the module, or to a line of the text. */
  goTo(place) {
    const { controller } = this, { module } = controller;
    if (!module) return;
    if (place.pattern >= 0 && place.pattern < module.patterns.length) {
      controller.do((g, m) => ({ next: click(shown(g, m, place.pattern), m, { row: Math.max(0, place.row ?? 0), channel: Math.max(1, place.channel ?? 1), column: 0 }),
        command: null, status: '', notes: [], refused: false }));
      if (small()) this.showArea('pattern');
      this.grid.element.focus();
    } else if (place.line >= 0) this.host.showSource?.(controller.document.lineOf(place) ?? place.line);
  }

  /** The line of the text that has the row under the cursor. */
  lineOfCursor() {
    const { document, grid } = this.controller;
    return document?.isText ? document.lineOf({ pattern: grid.pattern, row: grid.row, channel: grid.channel, line: -1 }) ?? 0 : 0;
  }

  // Ctrl+F6 goes round the areas, so nobody is caught in the pattern, where Tab goes to the next channel
  nextArea(by) {
    const areas = [this.grid.element, this.tabs, this.orders.sequence, this.orders.list, this.transport.octave], now = areas.findIndex((a) => a.contains(document.activeElement));
    for (let i = 1; i <= areas.length; i++) {
      const next = areas[(Math.max(0, now) + by * i + areas.length * 2) % areas.length];
      if (!next.checkVisibility()) continue;
      const target = next.tabIndex >= 0 ? next : next.querySelector('[tabindex="0"], input, select, button:not([tabindex="-1"])');
      // a select with one choice is disabled and takes no focus: then the next area has its turn
      if (target) { target.focus(); if (document.activeElement === target) return; }
    }
  }

  // Undo belongs to the text behind the module, whatever has the focus; a text box keeps its own Undo while something is typed in it
  #keys(e) {
    if (e.defaultPrevented || e.altKey || !(e.ctrlKey || e.metaKey)) return;
    // the grid does its own keys; from any other area the same keys go on round the areas
    const { scheme, ownKeys } = trackerSettings(), { command } = keyMeaning(chordOf(e), scheme, TrackerColumn.Volume, ownKeys);
    if (command === 'area-next' || command === 'area-previous') { this.nextArea(command === 'area-next' ? 1 : -1); e.preventDefault(); e.stopPropagation(); return; }
    const key = e.key.toLowerCase(), undo = key === 'z' && !e.shiftKey, redo = key === 'y' || (key === 'z' && e.shiftKey);
    if ((!undo && !redo) || /^(TEXTAREA)$/.test(e.target.tagName) || (e.target.tagName === 'INPUT' && e.target.type === 'text' && e.target.value !== e.target.defaultValue)) return;
    e.preventDefault();
    e.stopPropagation();
    this.controller.idle.then(() => (undo ? this.host.undo() : this.host.redo()));
  }

  #resized() { this.grid.layOut(); this.pads.read(); }

  // Files

  /** A path of the project as the text of the module writes it: from the folder of the text when it is in there. */
  written(path) {
    const { folder } = this.host;
    return folder && path.startsWith(`${folder}/`) && beside(folder, path.slice(folder.length + 1)) === path ? path.slice(folder.length + 1) : path;
  }

  /** Asks for a sound; one that is no WAV gets one next to the module's own. Gives the path as the text writes it, or null. */
  async browseSample() {
    try {
      const path = await this.page.file({ accept: SOUNDS, title: 'Choose a sound' });
      if (!path) return null;
      if (path.toLowerCase().endsWith('.wav')) return this.written(path);
      const bytes = await this.host.sampleFile(path);
      return bytes ? await this.takeBytes(path.slice(path.lastIndexOf('/') + 1), bytes) : null;
    } catch (error) { this.say(error.message); return null; }
  }

  /** Puts a sound in the project, next to the module's own. A kind that is no WAV is read by the browser, at 44100 Hz. */
  async takeBytes(name, bytes) {
    if (!bytes) return null;
    try {
      let wav = bytes;
      if (!/\.wav$/i.test(name)) {
        const sound = await new OfflineAudioContext(1, 1, 44100).decodeAudioData(bytes.slice().buffer), channels = Math.min(2, sound.numberOfChannels), data = new Int16Array(sound.length * channels);
        for (let c = 0; c < channels; c++) { const from = sound.getChannelData(c);
          for (let i = 0; i < sound.length; i++) data[i * channels + c] = Math.max(-32768, Math.min(32767, Math.round(from[i] * 32768))); }
        wav = wavOf({ channels, frames: sound.length, c5Rate: 44100, data, encoding: 1 });
      }
      const stem = name.replace(/\.[^.]+$/, '').normalize('NFKD').replace(/[^\w -]+/g, '').trim().replace(/\s+/g, '-') || 'sample',
        path = await this.host.freePath(`${this.host.sampleFolder}/${stem}.wav`);
      await this.host.writeNewFiles([{ path, bytes: wav }]);
      return this.written(path);
    } catch (error) { this.say(`${name} cannot be read: ${error.message}`); return null; }
  }

  /** Gives a file to the person. */
  download(name, bytes, type) {
    const url = URL.createObjectURL(new Blob([bytes], { type })), link = el('a', { href: url, download: name });
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 10_000);
  }

  /** Closes the editor; what is still on its way is written first. */
  async close() {
    for (const off of this.#offs) off();
    this.#offs = [];
    this.exporter?.close();
    this.commands.close();
    this.around.close();
    this.transport.close();
    this.panels.get('Message').close();
    await this.controller.idle;
    this.controller.close();
    clearTimeout(this.#saidTimer);
    clearTimeout(this.#pendingTimer);
    for (const [name, panel] of this.panels) if (name !== 'Message') panel.close();
    this.grid.close();
    this.element.remove();
    await this.host.close();
  }
}
