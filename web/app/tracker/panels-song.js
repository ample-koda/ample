// The panels about the whole module: the song, its message, the tunings, the plugins, and how well it fits other programs.
// Twins: TrackerSongPanel.cs, TrackerMessagePanel.cs, TrackerTuningPanel.cs, TrackerPluginPanel.cs, TrackerCompatibilityPanel.cs. @ample:tracker-panels
import { trackerDependencies, trackerFormats } from '../../lib/tracker/index.mjs';
import { Profiles } from '../../lib/tracker/model/profiles.mjs';
import { FORMAT_NAMES } from '../../lib/tracker-host/cells.mjs';
import { panelOf } from '../../lib/tracker-host/command-table.mjs';
import { pickLocal, tell } from './dialogs.js';
import { el } from './dom.js';
import { bar, choice, commandButton, dial, fieldBox, fieldPanel, line, moreButton, title, tool } from './parts.js';

const FIRST = ['title', 'artist', 'tempo', 'speed', 'volume', 'rows-per-beat', 'rows-per-measure', 'swing'];
const MOST_SCALA = 1 << 20;
const cents = (ratio) => (ratio <= 0 ? 0 : 1200 * Math.log2(ratio));
const two = (n) => String(n).padStart(2, '0');

/** A line that a click may take somewhere. */
const row = (text, go = null) => (go ? el('button', { type: 'button', className: 'tkgo', textContent: text, title: 'Go to the first one', onclick: go }) : line(text));

export class TrackerSongPanel {
  constructor(view) {
    this.view = view;
    const { controller } = view;
    this.counts = line();
    this.song = fieldPanel(controller, 'song', FIRST);
    this.rules = fieldPanel(controller, 'song', panelOf('song').fields.map((f) => f.name).filter((name) => !FIRST.includes(name)));
    this.pattern = fieldPanel(controller, 'pattern');
    this.sequence = fieldPanel(controller, 'sequence');
    this.element = el('div', {}, [
      bar(commandButton(view, 'Change the format…', 'convert-format'), commandButton(view, 'Clean up…', 'clean-up'), moreButton(view, 'Song')), this.counts, this.song,
      title('This pattern'), this.pattern, title('This order list'), this.sequence, el('details', {}, [el('summary', { textContent: 'How it plays' }), this.rules]),
    ]);
  }

  refresh() {
    const { module, grid } = this.view.controller;
    const counts = ['channels', 'patterns', 'samples', 'instruments'].map((name) => `${module[name].length} ${name}`).join(', ');
    this.counts.textContent = `${FORMAT_NAMES[module.profile.format]}: ${counts}.`;
    this.song.show(0);
    this.rules.show(0);
    this.pattern.show(grid.pattern);
    this.sequence.show(grid.sequence);
  }

  close() {}
}

export class TrackerMessagePanel {
  #shown = '';

  constructor(view) {
    this.view = view;
    this.message = el('textarea', { rows: 12, maxLength: 65536, 'aria-label': 'Song message', spellcheck: false, className: 'tkmono' });
    this.names = el('textarea', { rows: 16, readOnly: true, 'aria-label': 'Names of samples and instruments', className: 'tkmono' });
    this.message.addEventListener('blur', () => this.#write());
    this.message.addEventListener('keydown', (e) => { if (e.key === 'Escape' && this.message.value !== this.#shown) { this.message.value = this.#shown; e.preventDefault(); e.stopPropagation(); } });
    this.element = el('div', {}, [title('Message'), this.message, title('Names'), this.names]);
  }

  refresh() {
    const { module, editable } = this.view.controller, now = module.message.replace(/\r\n?/g, '\n');
    this.message.readOnly = !editable;
    // a message that is being written stays; it is compared with what was shown when it is left
    if (document.activeElement !== this.message || this.message.value === this.#shown) { this.#shown = now; if (this.message.value !== now) this.message.value = now; }
    const names = [...module.instruments.map((x, i) => `Instrument ${two(i + 1)}  ${x.name}`), ...module.samples.map((x, i) => `Sample ${two(i + 1)}  ${x.name}`)].join('\n');
    if (this.names.value !== names) this.names.value = names;
  }

  async #write() {
    const text = this.message.value, before = this.#shown;
    if (text === before || this.message.readOnly) return;
    this.#shown = text;
    if (!(await this.view.controller.run({ op: 'message-set', text }, 'Changed the message'))) { this.#shown = before; this.message.value = before; }
  }

  close() { this.#write().catch(() => {}); }
}

/** A tuning as the text of a Scala file. */
export function scalaOf(tuning) {
  const { ratios, groupSize, groupRatio, name } = tuning, first = ratios[0];
  // a group from its first note on, closed by its own ratio; a table without groups is written as it is
  const steps = groupSize > 0 && groupSize <= ratios.length ? [...Array.from(ratios).slice(1, groupSize).map((r) => r / first), groupRatio] : Array.from(ratios).slice(1).map((r) => r / first);
  return `! ${fileStem(name)}.scl\n!\n${name.replace(/[\r\n]+/g, ' ')}\n${steps.length}\n!\n${steps.map((s) => ` ${cents(s).toFixed(6)}\n`).join('')}`;
}
const fileStem = (name) => name.replace(/[^\w -]+/g, '').trim().replace(/\s+/g, '-') || 'tuning';

export class TrackerTuningPanel {
  constructor(view) {
    this.view = view;
    const { controller } = view;
    this.which = choice('Tuning', (n) => { controller.context.tuning = n; this.refresh(); });
    this.save = tool('Save as Scala…', 'Save as a Scala file', 'Writes the scale to a .scl file', () => {
      const tuning = controller.module.tunings[controller.context.tuning - 1];
      if (tuning) view.download(`${fileStem(tuning.name)}.scl`, new TextEncoder().encode(scalaOf(tuning)), 'text/plain');
    });
    this.none = line('The module uses twelve equal steps. Add a scale, or open a Scala file.');
    this.uses = line();
    this.fields = fieldPanel(controller, 'tuning');
    this.table = el('textarea', { rows: 14, readOnly: true, 'aria-label': 'Steps in cents', className: 'tkmono' });
    this.element = el('div', {}, [
      this.which, bar(commandButton(view, 'Add…', 'tuning-add'), tool('Open a Scala file…', 'Open a Scala file', 'Adds the scale of a .scl file', () => this.open()), this.save,
        commandButton(view, 'Give it to the instrument…', 'instrument-tuning'), moreButton(view, 'Tuning')), this.none, this.uses, this.fields, this.table,
    ]);
  }

  refresh() {
    const { module, context } = this.view.controller, n = context.tuning = Math.min(Math.max(1, context.tuning), Math.max(1, module.tunings.length)), tuning = module.tunings[n - 1] ?? null;
    this.which.fill(module.tunings.map((t, i) => [i + 1, t.name]), n);
    this.none.hidden = Boolean(tuning);
    this.which.hidden = this.uses.hidden = this.table.hidden = this.fields.hidden = !tuning;
    this.save.disabled = !tuning;
    this.fields.show(tuning ? n : null);
    if (!tuning) return;
    const by = module.instruments.flatMap((x, i) => (x.tuning === n ? [i + 1] : []));
    this.uses.textContent = by.length === 0 ? 'No instrument uses it.' : `Used by instrument ${by.join(', ')}.`;
    this.table.value = Array.from(tuning.ratios).slice(0, 1024).map((r, i) => `${String(i).padStart(4)}  ${cents(r).toFixed(3).padStart(10)} cents  ${Number(r).toFixed(6)}`).join('\n');
  }

  /** Adds the scale of a Scala file of this computer. */
  async open() {
    const { controller } = this.view, file = this.view.allowed() ? await pickLocal('.scl') : null;
    if (!file) return false;
    if (file.size > MOST_SCALA) { await tell('Open a Scala file', 'This is too large for a Scala file.'); return false; }
    if (!(await controller.run({ op: 'tuning-add', name: file.name.replace(/\.[^.]+$/, ''), type: 'scala', value: await file.text() }, 'Added a tuning'))) return false;
    controller.context.tuning = controller.module.tunings.length;
    this.refresh();
    return true;
  }

  close() {}
}

const IN_A_BLOCK = ': a build of the song uses it where it is installed and may run, and there the native Studio also plays it live, approximate';

export class TrackerPluginPanel {
  constructor(view) {
    this.view = view;
    const { controller } = view, set = (option, value) => {
      const { slot } = controller.context;
      return view.host.setBlock?.([[`plugin${slot}.${option}`, value]], `Plugin ${slot}: ${option}`);
    };
    this.which = choice('Plugin slot', (n) => { controller.context.slot = n; this.refresh(); });
    this.none = line('This module uses no plugins.');
    this.state = line();
    this.state.setAttribute('aria-live', 'polite');
    this.plays = el('input', { type: 'checkbox', 'aria-label': 'Plugin plays', onchange: () => set('enabled', this.plays.checked ? 'on' : 'off') });
    this.used = fieldBox({ name: 'id', title: 'Plugin to use', kind: 'text', type: 'text', optional: false, min: null, max: null, initial: '', words: [] }, 'Plugin to use', '',
      (id) => set('id', JSON.stringify(id)));
    this.used.input.placeholder = 'what the module asks for';
    this.mix = dial('Plugin mix', 0, 100, (v) => set('mix', `${v} %`), { unit: '%' });
    this.inBlock = el('div', {}, [
      el('label', { className: 'tkcheck' }, [this.plays, document.createTextNode(' Plays')]), line('Plugin to use: its id (this block only)'), this.used, line('Mix'), this.mix,
    ]);
    this.fields = fieldPanel(controller, 'plugin');
    this.element = el('div', {}, [
      this.which, bar(commandButton(view, 'Add or change…', 'plugin-set'),
        ...(view.page.plugins ? [tool('Plugins of the computer…', 'Plugins of the computer', 'Which plugins are installed, and which may run', () => view.page.plugins())] : []),
        moreButton(view, 'Plugins')), this.none, this.state, this.inBlock, this.fields, line('A plugin has its own window only in the native Studio. Here you see and change its values.'),
    ]);
  }

  refresh() {
    const { controller, host } = this.view, { module, context } = controller;
    if (module.plugins.length > 0 && !module.plugins.some((p) => p.slot === context.slot)) context.slot = module.plugins[0].slot;
    const { slot } = context, there = module.plugins.some((p) => p.slot === slot);
    this.which.fill(module.plugins.map((p) => [p.slot, p.name || p.library]), slot);
    this.none.hidden = there;
    this.which.hidden = this.state.hidden = !there;
    this.fields.show(there ? slot : null);
    this.inBlock.hidden = !there || !host.setBlock;
    this.#show();
  }

  #show() {
    const { host, controller } = this.view, { slot } = controller.context, need = trackerDependencies.plugins(controller.module).find((p) => p.slot === slot);
    const section = host.sections?.().find((s) => s.kind === 'plugin' && Number(s.label) === slot);
    const value = (name) => section?.parameters?.find((p) => p.name === name)?.value?.trim().replace(/^"(.*)"$/, '$1') ?? '';
    this.state.textContent = !need || ['dmo', 'builtin'].includes(need.format) ? 'AMPLE plays this one itself.'
      : `${need.name || need.library} is a plugin of a computer${host.block ? IN_A_BLOCK : ''}. In this editor the slot is silent.`;
    this.plays.checked = value('enabled') !== 'off';
    this.mix.show(value('mix') ? Math.round(Number.parseFloat(value('mix'))) : 100);
    this.used.show(value('id'));
    this.plays.disabled = !controller.editable && !host.setBlock;
  }

  close() {}
}

export class TrackerCompatibilityPanel {
  #shown = null;

  constructor(view) {
    this.view = view;
    this.what = line();
    this.hear = el('select', { className: 'tkchoice', 'aria-label': 'Hear it as',
      title: 'Plays the module by the rules of another program, for the ear only. "Play as another program" in the Song menu writes it.' },
      [el('option', { value: '', textContent: 'What the module says' }), ...Profiles.AllNames.map((name) => el('option', { value: name, textContent: name }))]);
    this.hear.onchange = () => view.transport.hearAs(this.hear.value);
    this.ticks = el('select', { className: 'tkchoice', 'aria-label': 'Length of a tick', title: 'Written in the block. The module itself does not change.' },
      [el('option', { value: 'exact', textContent: 'Exact: in time with the song' }), el('option', { value: 'openmpt', textContent: 'As long as in OpenMPT' })]);
    this.ticks.onchange = () => view.host.setBlock?.([['ticks', this.ticks.value === 'exact' ? '' : this.ticks.value]], this.ticks.value === 'exact' ? 'Exact ticks' : 'Ticks as in OpenMPT');
    this.inBlock = el('div', {}, [title('Length of a tick'), this.ticks,
      line('OpenMPT cuts every tick to whole frames, except with the modern tempo. Beside other blocks the module then slowly runs ahead; how much depends on the tempo and the sample rate '
        + '(137 bpm at 44100 Hz: 0.09 %, 0.1 s after 112 s).')]);
    this.missing = el('div');
    this.issues = el('div');
    this.extras = line();
    this.target = el('select', { className: 'tkchoice', 'aria-label': 'Format' }, FORMAT_NAMES.map((name, i) => el('option', { value: String(i), textContent: name })));
    this.target.selectedIndex = -1;
    this.target.onchange = () => this.#losses();
    this.losses = el('div', { 'aria-live': 'polite' });
    this.element = el('div', {}, [
      this.what, title('Hear it as'), this.hear, bar(commandButton(view, 'Play as another program…', 'profile-set'), commandButton(view, 'Switch a behaviour…', 'quirk-set')),
        this.inBlock, title('Not here'), this.missing,
      title('Messages'), this.issues, title('Kept, not used'), this.extras, title('As another format'), this.target, this.losses,
    ]);
  }

  refresh() {
    const { controller, host } = this.view, { module, document } = controller;
    this.inBlock.hidden = !host.block || !host.setBlock;
    this.ticks.value = /^\s*"?openmpt\b/.test(host.params?.().ticks ?? '') ? 'openmpt' : 'exact';
    if (module === this.#shown || !document?.module) return;
    this.#shown = module;
    const { load } = document, { sniff } = load, format = FORMAT_NAMES[module.profile.format], from = module.provenance;
    const maker = sniff?.madeWith ? `Made with ${sniff.madeWith}: ${sniff.certain ? 'sure' : 'a guess'}.` : 'The program that made it is not known.';
    this.what.textContent = sniff ? `${format}, ${sniff.dialect}. ${maker} It plays by the rules "${sniff.profile}".`
      : `A text with the rules of ${format}.${from?.fileName ? ` It was made from ${from.fileName} (${from.dialect})${from.edited ? ' and changed since' : ''}.` : ''}`;
    const gone = (load.missing ?? []).map((m) => {
      const pick = tool('Pick the file…', `Pick the file of sample ${m.sample}`, "It is copied next to the module's own samples", () => this.#pick(m.sample));
      pick.disabled = !(m.sample > 0) || (!controller.editable && !host.makeEditable);
      return el('div', { className: 'tkmissing' }, [el('span', { textContent: m.sentence }), pick]);
    });
    const plugins = trackerDependencies.plugins(module).map((p) => row(`Slot ${p.slot} uses the plugin ${p.name} (${p.format}).`, () => this.view.showPanel('Plugins')));
    this.missing.replaceChildren(...(gone.length + plugins.length > 0 ? [...gone, ...plugins] : [line('Every sample is here, and it needs no plugin.')]));
    const issues = (load.issues ?? []).slice(0, 100), somewhere = (p) => p && (p.pattern >= 0 || p.line >= 0);
    this.issues.replaceChildren(...(issues.length > 0 ? issues.map((i) => row(`${i.code}: ${i.message}`, somewhere(i.place) ? () => this.view.goTo(i.place) : null)) : [line('Nothing to say.')]));
    // what a file says of itself is shown as text and nothing else; signs that cannot be printed become a full stop
    this.extras.textContent = module.extras.length === 0 ? 'Everything in the module is used.' : module.extras.map((e) => `${e.id.replace(/\p{Cc}/gu, '.')} (${e.data.length} bytes)`).join(', ');
    if (this.target.selectedIndex < 0) this.target.selectedIndex = module.profile.format;
    this.#losses();
  }

  async #pick(sample) {
    if (!this.view.allowed()) return;
    const chosen = await this.view.browseSample();
    if (!chosen) return;
    // a file from elsewhere in the project gets a copy next to the others, so the module and its samples stay together
    const { host } = this.view, near = host.folder !== '' && await host.sampleFile(`${host.folder}/${chosen}`).catch(() => null);
    const bytes = near ? null : await host.sampleFile(chosen), path = near || !bytes ? chosen : await this.view.takeBytes(chosen.slice(chosen.lastIndexOf('/') + 1), bytes);
    if (path) await this.view.controller.run({ op: 'sample-replace', sample, path }, 'Put a file in the place of the missing sample');
  }

  #losses() {
    const { module } = this.view.controller;
    let lines;
    try {
      const plan = trackerFormats.planWrite(module, { target: this.target.selectedIndex });
      lines = [...plan.refusals.map((r) => row(`Not possible: ${r.message}`)),
        ...plan.losses.map((l) => row(`${l.what} (${l.count}x)${l.changesSound ? ', you can hear it' : ''}`, l.first?.pattern >= 0 ? () => this.view.goTo(l.first) : null))];
    } catch (error) { lines = [row(error.message)]; }
    this.losses.replaceChildren(...(lines.length > 0 ? lines : [line('Nothing is lost.')]));
  }

  close() {}
}
