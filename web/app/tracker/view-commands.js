// Every command of the tracker editor: from a key, from a menu, and with a question first. The twin of src/Ample.Serendipity/Tracker/TrackerView.Commands.cs.
// @ample:tracker-commands
import { trackerFormats } from '../../lib/tracker/index.mjs';
import { doAction } from '../../lib/tracker-host/actions.mjs';
import { FORMAT_NAMES } from '../../lib/tracker-host/cells.mjs';
import { copyCells, copyForOpenMpt, pasteCells, pasteOverflow } from '../../lib/tracker-host/clipboard.mjs';
import { COMMANDS, commandOf } from '../../lib/tracker-host/command-table.mjs';
import { makeCommand, resizeQuestion, unusedOf } from '../../lib/tracker-host/commands.mjs';
import { fillsTouching, hasFill } from '../../lib/tracker-host/fill.mjs';
import { click, goTo, rangeOf, rowsOf } from '../../lib/tracker-host/grid-model.mjs';
import { KEY_ROWS, keysOf } from '../../lib/tracker-host/keys.mjs';
import { KODA_PHRASES, kodaTrackerSubject } from '../../lib/tracker-host/koda.mjs';
import { panelValues } from '../../lib/tracker-host/panel-values.mjs';
import { planTake, readNumbers } from '../../lib/tracker-host/take.mjs';
import { ask, askText, askValues, openEffectHelp, tell, TrackerFind } from './dialogs.js';
import { line } from './parts.js';
import { trackerSettings } from './settings.js';

// commands that are a gesture in a panel, or that another window asks for: they stand in no menu
const NO_MENU = new Set(['set-many', 'type-note', 'envelope-point', 'draw', 'instrument-set', 'sample-set', 'song-set', 'opl-set', 'find-replace', 'paste']);
const RANGED = new Set(['crop', 'cut-range', 'silence', 'fade', 'amplify-sample', 'normalize-sample', 'reverse-sample', 'invert', 'remove-dc']);
const SUBMENUS = ['Cell', 'Selection', 'Rows', 'Pattern', 'Channel', 'Instrument', 'Envelope', 'Tuning', 'Sample', 'Sound', 'Plugins', 'Song'];
const step = (next) => ({ next, command: null, status: '', notes: [], refused: false });

/** What a person types in "Go to": the move, or null when it is no place in the song. */
export function placeOf(module, text) {
  const found = /^([po]?)(\d{1,5})(?::(\d{1,5}))?$/.exec(text.trim().toLowerCase());
  if (!found) return null;
  const [, kind, one, two] = found, first = Number(one), row = Number(two ?? 0);
  if (kind === 'p') return first < module.patterns.length ? (g, m) => click(shown(g, m, first), m, { row, channel: g.channel, column: g.column }) : null;
  if (kind === 'o') return module.sequences.some((s) => first < s.orders.length) ? (g, m) => goTo(g, m, first, row) : null;
  return two === undefined ? (g, m) => click(g, m, { row: first, channel: g.channel, column: g.column }) : null;
}

/** A state that shows a pattern: at the first order that plays it, or by itself. */
export function shown(grid, module, pattern) {
  if (grid.pattern === pattern) return grid;
  const order = Array.prototype.indexOf.call(module.sequences[grid.sequence]?.orders ?? [], pattern);
  return order >= 0 ? goTo(grid, module, order, 0) : { ...grid, pattern, row: 0, firstRow: 0, selection: null, nibble: 0 };
}

export class TrackerCommands {
  #find = null;

  constructor(view) { this.view = view; }

  /** Does a command of the key table. */
  do(id) {
    const { view } = this, { controller, transport } = view;
    switch (id) {
      case 'copy': this.#copy(); break;
      case 'cut': this.#copy(); if (view.allowed()) controller.do((g, m) => doAction('clear', g.selection ? g : { ...g, selection: rangeOf(g) }, m)); break;
      case 'paste': this.#paste('overwrite'); break;
      case 'paste-mix': this.#paste('mix'); break;
      case 'paste-insert': this.#paste('insert'); break;
      case 'paste-overflow': this.#paste(null); break;
      case 'amplify': this.ask('amplify'); break;
      case 'play-row': case 'play-row-note': transport.play('row'); break;
      case 'play-here': transport.play('here'); break;
      case 'play-pattern': transport.play('pattern'); break;
      case 'stop': transport.stop(); break;
      case 'mute': view.heads.toggleMute(controller.grid.channel); break;
      case 'solo': view.heads.toggleSolo(controller.grid.channel); break;
      case 'go-to': this.#goTo(); break;
      case 'find': this.find(); break;
      case 'effect-help': if (controller.module) openEffectHelp(controller); break;
      case 'area-next': view.nextArea(1); break;
      case 'area-previous': view.nextArea(-1); break;
      default:
        controller.do((g, m) => {
          const made = doAction(id, g, m);
          // the question about a module file belongs to a change, not to a move of the cursor
          return !made || made.command === null || view.allowed() ? made : null;
        });
    }
  }

  find() {
    if (this.#find) { this.#find.focus(); return this.#find; }
    const window = this.#find = new TrackerFind(this.view);
    window.ended.then(() => { if (this.#find === window) this.#find = null; });
    return window;
  }

  /** Runs a command of the menus; one with values asks for them first. at: { order, channel } when it is about another place than the cursor. */
  async ask(op, start = null, at = {}) {
    const { controller, host, page } = this.view, info = commandOf(op), { module } = controller;
    if (!info || !module || !this.view.allowed()) return false;
    // where the command goes to is fixed now: the cursor can be somewhere else when the window closes
    const context = { ...controller.context, grid: { ...controller.grid, order: at.order ?? controller.grid.order, channel: at.channel ?? controller.grid.channel } };
    start ??= this.#startOf(op);   // a button of a panel begins with what is there too, such as the part of the wave that is selected
    const before = Object.fromEntries(info.fields.filter((f) => f.kind !== 'context').map((f) => [f.name, start?.[f.name] ?? f.initial]));
    let values = before;
    if (info.title.endsWith('...')) {
      const extra = op === 'clean-up' ? [line(this.#unused(module), 'tkpre')] : [];
      const given = await askValues(info, values, { extra, browse: page.file ? () => this.view.browseSample() : null });
      if (!given) return false;
      values = { ...values, ...given };
    }
    if (op === 'pattern-resize') {
      const question = resizeQuestion(module, context.grid.pattern, Number(values.rows), values.where);
      if (question && (await ask('Change the length', question, [{ label: 'Change the length', value: true }, { label: 'Cancel', value: false, primary: true }])) !== true) return false;
    }
    if (op === 'convert-format' && !(await this.#lossesAccepted(module, values.to))) return false;
    const { command, problem } = makeCommand(op, context, values, before);
    if (problem) { this.view.say(problem); return false; }
    return host.readOnly?.() ? false : controller.run(command, info.title.replace(/\.+$/, ''));
  }

  // what the other format cannot hold is named before the change, as in the window of the export
  async #lossesAccepted(module, to) {
    const target = ['mod', 's3m', 'xm', 'it', 'mptm'].indexOf(to);
    if (target < 0 || target === module.profile.format) return true;
    const { losses } = trackerFormats.planWrite(module, { target, flavour: 'auto', sequence: 0 }, null);
    if (losses.length === 0) return true;
    const lost = losses.map((l) => `${l.what}${l.count > 1 ? ` (${l.count} times)` : ''}${l.changesSound ? ': can be heard' : ''}`).join('\n');
    return await ask('Change the format', `This gets lost in ${FORMAT_NAMES[target]}:\n${lost}`,
      [{ label: 'Change the format', value: true }, { label: 'Cancel', value: false, primary: true }]) === true;
  }

  #unused(module) {
    const u = unusedOf(module), text = (what, numbers) => (numbers.length === 0 ? `${what}: all are used.`
      : `${what} that nothing uses: ${numbers.slice(0, 40).join(', ')}${numbers.length > 40 ? '…' : ''}.`);
    return [text('Patterns', u.patterns), text('Samples', u.samples), text('Instruments', u.instruments), `Orders behind the end: ${u.orders}.`].join('\n');
  }

  /** The commands of one menu, for ui.js showMenu. */
  items(menu, start = null, at = {}) {
    if (!this.view.controller.editable && !this.view.host.makeEditable) return [{ head: 'This cannot be changed here' }];
    return COMMANDS.filter((c) => c.menu === menu && !NO_MENU.has(c.op)).map((c) => ({ label: c.title, title: c.help, fn: () => this.ask(c.op, start ?? this.#startOf(c.op), at) }));
  }

  // a settings window begins with what is there now
  #startOf(op) {
    const { module, grid, context } = this.view.controller;
    if (!module) return null;
    if (RANGED.has(op)) return this.view.panels.get('Sample').rangeValues();
    const place = { 'pattern-set': ['pattern', grid.pattern], 'sequence-set': ['sequence', grid.sequence], 'channel-set': ['channel', grid.channel],
      'tuning-set': ['tuning', context.tuning], 'plugin-set': ['plugin', context.slot] }[op];
    if (place) return panelValues(module, ...place);
    return op === 'pattern-resize' ? { rows: String(rowsOf(grid, module)) } : op === 'message-set' ? { text: module.message } : null;
  }

  /** The menu of the pattern. */
  open(x, y) {
    const { controller, around } = this.view, { document, grid, module } = controller;
    if (!module) return;
    const { scheme, ownKeys } = trackerSettings(), row = (id) => KEY_ROWS.find((r) => r.id === id);
    const item = (id) => { const key = keysOf(row(id), scheme, ownKeys).split(' ')[0]; return { label: `${row(id).title}${key ? `  (${key})` : ''}`, fn: () => this.do(id) }; };
    const pattern = () => {
      if (!document?.isText) return [];
      const s = rangeOf(grid), touched = fillsTouching(document.text, grid.pattern, [s.row1, s.row2], [s.channel1, s.channel2]);
      return ['-',
        ...(controller.editable && touched.size > 0 ? [{ label: 'Bake the fill lines here', title: 'Writes out the notes that a formula makes, so they can be changed by hand',
          fn: () => controller.bake(touched) }] : []),
        ...(controller.editable && hasFill(document.text) ? [{ label: 'Bake every fill line', fn: () => controller.bake(null) }] : []),
        ...(controller.editable ? [
          { label: 'Take from another module...', title: 'Patterns and instruments of another file, with new numbers', fn: () => this.takeFrom() },
          { label: 'Paste the notes of a clip...', title: 'Notes as a midi-clip writes them, from the cursor on', fn: () => this.pasteNotes() },
          ...(around.there ? [{ label: 'Notes of a block of the song...', title: 'The notes that a clip or an instrument of the song plays', fn: () => around.notes() }] : []),
        ] : []),
      ];
    };
    this.view.menu(x, y, [
      ...['cut', 'copy', 'paste', 'paste-mix', 'paste-overflow', 'paste-insert'].map(item),
      { label: 'Copy for OpenMPT', fn: () => this.#toClipboard(copyForOpenMpt(controller.grid, controller.module)) },
      item('find'), item('effect-help'), '-',
      ...SUBMENUS.map((name) => ({ label: name, children: [...this.items(name), ...(name === 'Pattern' ? pattern() : [])] })),
      ...this.#koda(),
    ]);
  }

  /** The questions for Koda, where the page has one. */
  #koda() {
    const { controller, page, host } = this.view, { grid, module } = controller;
    if (!page.koda || !module.patterns[grid.pattern]) return [];
    return [{ label: 'Koda', children: KODA_PHRASES.filter((p) => !p.changes || controller.editable).map((p) => {
      const about = kodaTrackerSubject(p.id, host.path ?? page.song?.() ?? '', host.block ?? null, module, grid);
      return { label: p.label, title: `Asks Koda about ${about.place}`, fn: () => page.koda(about, p.label, p.changes) };
    }) }];
  }

  #copy() { const { grid, module } = this.view.controller; if (module) this.#toClipboard(copyCells(grid, module)); }

  async #toClipboard(text) {
    try { await navigator.clipboard.writeText(text); this.view.say('Copied.');
      } catch { this.view.say('The browser does not let this page write on the clipboard. Click in the pattern and copy again.'); }
  }

  /** Pastes; mode null is overflow. text is given by the paste event of the browser, which needs no permission. */
  async #paste(mode, text = null) {
    if (!this.view.allowed()) return;
    let cells = text;
    if (cells === null) {
      try { cells = await navigator.clipboard.readText(); } catch { this.view.say('The browser does not let this page read the clipboard. Allow it, or paste with Ctrl+V.'); return; }
    }
    if (cells === '') { this.view.say('There is no text on the clipboard.'); return; }
    this.view.controller.do((g, m) => (mode === null ? pasteOverflow(g, m, cells) : pasteCells(g, m, cells, mode)));
  }

  /** Takes a text of the paste event. */
  pasteText(text) { return this.#paste('overwrite', text); }

  async #goTo() {
    const { controller } = this.view, { module } = controller;
    if (!module) return;
    const text = await askText('Go to', 'A row (12), a pattern and a row (p3:12), or an order and a row (o5:0).', String(controller.grid.row),
      (t) => (placeOf(module, t) ? null : 'Write 12, p3, p3:12 or o5:0, inside the song.'));
    const go = text === null ? null : placeOf(controller.module, text);
    if (go) controller.do((g, m) => step(go(g, m)));
    this.view.grid.element.focus();
  }

  /** Puts patterns and instruments of another module behind those of this one. */
  async takeFrom(given = null) {
    const { view } = this, { controller, host, page } = view;
    if (!view.allowed()) return false;
    const path = given ?? await page.file({ accept: ['.ampletracker', '.mod', '.nst', '.m15', '.stk', '.wow', '.s3m', '.xm', '.it', '.mptm', '.itp'], title: 'Take from another module' });
    if (!path) return false;
    const other = await host.readOther(path);
    if (!other || !controller.module) { view.say('This file is no module that can be read.'); return false; }
    const last = Math.max(0, other.patterns.length - 1);
    const values = await askValues({
      title: 'Take from another module...', help: `${path.slice(path.lastIndexOf('/') + 1)}: patterns 0 to ${last}. What they play comes along and gets new numbers.`,
      fields: [{ name: 'patterns', title: 'Patterns (0+2..4, empty: none)', kind: 'text', type: 'text', initial: `0..${last}`, words: [] },
        { name: 'instruments', title: 'Also these instruments (1+3)', kind: 'text', type: 'text', initial: '', words: [] }],
    });
    if (!values) return false;
    const patterns = readNumbers(values.patterns, 0, last), instruments = readNumbers(values.instruments, 1, other.profile.instrumentMode ? other.instruments.length : other.samples.length);
    if (!patterns || !instruments) { view.say('Write numbers of the other module, as 0+2..4.'); return false; }
    const names = new Set();
    // the files are not there yet while they get their names, so a name that was given counts too
    const free = async (wanted) => {
      for (let i = 1; i < 100; i++) {
        const path2 = await host.freePath(i === 1 ? wanted : `${wanted.slice(0, -4)}-${i}.wav`);
        if (!names.has(path2)) { names.add(path2); return path2; }
      }
      return null;
    };
    const take = await planTake(controller.module, other, patterns, instruments, host.sampleFolder, free, (p) => view.written(p));
    if (take.commands.length === 0 || !(await controller.runAll(take.commands, `Took patterns and instruments from ${path.slice(path.lastIndexOf('/') + 1)}`, take.files))) return false;
    if (take.notes.length > 0) await tell('What does not come along', take.notes.join('\n'));
    return true;
  }

  // notes as AMPLE writes them, from the cursor to the end of the pattern: a fill line, so they can be changed as notes later, or baked
  async pasteNotes() {
    const { controller } = this.view, { grid, module } = controller;
    if (!module || !this.view.allowed()) return false;
    const values = await askValues({
      title: 'Notes from a clip or a formula...', help: 'Notes as a midi-clip writes them, or a formula, from the cursor to the end of the pattern. "Bake" writes them out as cells.',
      fields: [
        { name: 'notes', title: 'Notes', kind: 'lines', type: 'lines', initial: '"c4:1/4 e4:1/4 g4:1/4 c5:1/4"', words: [] },
        { name: 'instrument', title: 'Instrument', kind: 'int', type: 'int', min: 1, max: 255, initial: String(Math.max(1, grid.instrument)), words: [] },
      ],
    });
    const notes = values?.notes.replace(/\s*\r?\n\s*/g, ' ').trim();
    if (!notes) return false;
    return controller.addFills([`fill pattern ${grid.pattern} channel ${grid.channel} rows ${grid.row}..${rowsOf(grid, module) - 1} instrument ${values.instrument} = ${notes}`],
      false, 'Added a fill line.');
  }

  close() { this.#find?.close(); }
}
