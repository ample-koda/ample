// The sample that is chosen: its file, its wave, its loops, its values, and the dials of an FM sound. The twin of src/Ample.Serendipity/Tracker/TrackerSamplePanel.cs.
// @ample:tracker-sample
import { LoopKind, SampleEncoding, trackerLoop } from '../../lib/tracker/model/sample.mjs';
import { OplPatches, oplPatchesFourOperators, oplPatchesGet } from '../../lib/tracker/foundations/opl-patch.mjs';
import { OPL_CONNECTIONS } from '../../lib/tracker-host/opl-sound.mjs';
import { wavOf } from '../../lib/tracker-host/take.mjs';
import { ask, tell } from './dialogs.js';
import { el } from './dom.js';
import { bar, choice, commandButton, fieldBox, fieldPanel, line, moreButton, title, toggle, tool } from './parts.js';
import { OplPanel } from './panel-opl.js';
import { TrackerWave } from './wave.js';

const MOST = 2147483647;
const field = (name, text, kind, initial, words = '') => ({ name, title: text, kind, type: kind, optional: false, min: kind === 'int' ? 0 : null, max: kind === 'int' ? MOST : null,
  initial, words: words ? words.split(',') : [] });
const stemOf = (path) => path.slice(path.lastIndexOf('/') + 1).replace(/\.[^.]+$/, '');

export class TrackerSamplePanel {
  #loops = new Map(); #loopsOf = 0;

  constructor(view) {
    this.view = view;
    const { controller, around, page } = view;
    this.which = choice('Sample', (n) => { controller.context.sample = n; this.refresh(); });
    this.facts = line();
    this.wave = new TrackerWave({
      selected: () => this.#showSelected(), said: (text) => view.say(text), looped: (sustain, start, end) => this.setLoop(this.#number, sustain, { start, end }),
      drew: (at, values) => { if (view.allowed()) controller.run({ op: 'draw', sample: this.#number, at, values, side: 0 }, 'Drew in the wave'); },
    });
    this.looks = bar(
      toggle('Draw', 'Draw', 'Draw in the wave with the mouse or a finger', (on) => { this.wave.drawing = on; }), tool('-', 'Zoom out', 'Shows more of the sample', () => this.wave.zoom(1 / 0.7)),
      tool('+', 'Zoom in', 'Shows it from nearer', () => this.wave.zoom(0.7)), tool('All', 'Show all', 'The whole sample', () => this.wave.look(false)),
      tool('Loop', 'Show the loop', 'The loop from near', () => this.wave.look(true)),
        ...[['Crop', 'crop'], ['Reverse', 'reverse-sample'], ['Normalize', 'normalize-sample'], ['Fade…', 'fade'], ['Silence', 'silence']]
        .map(([text, op]) => commandButton(view, text, op)),
    );
    this.selected = line();
    this.loopArea = el('div', { className: 'tkloops' });
    this.fields = fieldPanel(controller, 'sample');
    this.opl = new OplPanel({
      say: (text) => view.say(text),
      change: (name, value, words) => this.#oplValues([[name, value]], words),
      connect: (word) => {
        const [, four, first, second] = OPL_CONNECTIONS.find(([name]) => name === word);
        return this.#oplValues([['additive', first], ...(four ? [['additive2', second]] : [])], 'connection');
      },
      replace: (patch, words) => this.#oplValues(OplPatches.Fields.filter((f) => oplPatchesFourOperators(patch) || !/^(modulator2|carrier2|feedback2|additive2)/.test(f.name))
        .map((f) => [f.name, oplPatchesGet(patch, f.name)]), words),
    });
    this.fromSong = tool('From the song…', 'Sample from the song', 'Some bars of a block of a song, as it plays them',
      async () => { const made = await around.bars(); if (made) await this.load(await view.takeBytes(made.name, made.bytes)); });
    this.element = el('div', {}, [
      this.which, bar(
        tool('Load…', 'Load a sample', 'A sound of the project or of this computer', async () => this.load(await view.browseSample())),
        ...(page.pack ? [tool('From a pack…', 'Load from a pack', 'A sound of the installed audio packs',
          async () => { const got = await page.pack(); if (got) await this.load(await view.takeBytes(got.name, got.bytes)); })] : []),
        this.fromSong, ...(page.record ? [tool('Record…', 'Record a sample', 'Records the microphone or a line',
          () => page.record(async (bytes) => this.load(await view.takeBytes('recording.wav', bytes))))] : []),
        tool('New FM sound', 'New FM sound', 'A sound of two waves that is made while it plays, behind the last sample', () => this.newFm()),
        tool('Save…', 'Save the sample', 'Saves it as a WAV file on this computer', () => this.save()), moreButton(view, 'Sample', 'Sound'),
      ), this.facts, this.wave.element, this.looks, this.selected, this.loopArea, this.fields, this.opl.element,
    ]);
  }

  get #number() { return this.view.controller.context.sample; }
  get #sample() { return this.view.controller.module?.samples[this.#number - 1] ?? null; }

  refresh() {
    const { controller, around } = this.view, { module } = controller, s = this.#sample, sound = Boolean(s && !s.opl);
    this.which.fill(module.samples.map((x, i) => [i + 1, x.name]), this.#number);
    this.facts.textContent = s ? this.#factsOf(s) : 'This module has no samples yet. Load one.';
    this.wave.element.hidden = this.looks.hidden = this.selected.hidden = this.loopArea.hidden = !sound;
    this.wave.show(sound ? s : null);
    this.#showSelected();
    if (sound) this.#showLoops(s);
    this.fields.show(s ? this.#number : null);
    this.#showOpl(s?.opl ?? null);
    this.fromSong.hidden = !around.there;
  }

  #factsOf(s) {
    if (s.opl) return 'An FM sound: two waves, one bends the other. The dials below make it.';
    if (s.missing) return `The file of this sample is not there: ${s.externalPath}. Load one, or pick the file in Compatibility.`;
    if (s.frames === 0) return 'Empty. Load a sound.';
    const seconds = Math.round(s.frames / Math.max(1, s.c5Rate) * 1000) / 1000, bits = s.encoding === SampleEncoding.Pcm8 ? 8 : 16;
    return `${s.frames} frames, ${seconds} s at C-5, ${bits} bits, ${s.channels === 2 ? 'stereo' : 'mono'}${s.textPath ? `. File: ${s.textPath}` : ''}`;
  }

  /** The part that is selected, or the whole sample, as the values of a command. */
  rangeValues() {
    const { from, to } = this.wave.range;
    return to > from ? { from: String(from), to: String(to) } : { from: '0', to: String(Math.max(1, this.#sample?.frames ?? 1)) };
  }

  #showSelected() {
    const { from, to } = this.wave.range;
    this.selected.textContent = to > from ? `Selected: ${from} to ${to} (${to - from} frames)` : 'Drag to select a part; without one a command takes the whole sample.';
  }

  /** Puts a file (as the text of the module writes it) in the sample that is chosen, or in a new one. */
  async load(path) {
    const { controller } = this.view, number = this.#number, there = this.#sample;
    if (!path || !this.view.allowed()) return false;
    const full = there && (there.frames > 0 || there.opl), answer = full ? await ask('Load a sample', `Sample ${number} has a sound.`, [
      { label: 'Replace it', value: 'replace', primary: true }, { label: 'As a new sample', value: 'add' }, { label: 'Cancel', value: null },
    ]) : 'here';
    if (!answer) return false;
    const command = answer === 'replace' ? { op: 'sample-replace', sample: number, path } : { op: 'sample-add', path, name: stemOf(path), at: answer === 'here' && there ? number : null };
    if (!(await controller.run(command, 'Loaded a sample'))) return false;
    if (command.op === 'sample-add' && command.at === null) controller.context.sample = controller.module.samples.length;
    this.refresh();
    return true;
  }

  /** Puts a plain FM sound behind the last sample; the dials then make it another one. */
  async newFm() {
    const { controller } = this.view;
    if (!controller.module || !this.view.allowed()) return false;
    const sample = controller.module.samples.length + 1;
    if (!(await controller.run({ op: 'opl-set', sample, field: 'feedback', value: '0' }, 'Made an FM sound'))) return false;
    controller.context.sample = sample;
    this.refresh();
    return true;
  }

  async save() {
    const s = this.#sample;
    if (!s) return;
    if (s.opl || s.frames === 0) { await tell('Save the sample', s.opl ? 'An FM sound is made while it plays; it has no wave.' : 'There is no sound in it.'); return; }
    this.view.download(`${s.name.replace(/[^\w -]+/g, '').trim() || 'sample'}.wav`, wavOf(s), 'audio/wav');
  }

  // the loops as numbers, next to the handles in the wave
  #showLoops(s) {
    if (this.#loopsOf !== this.#number) {
      this.#loopsOf = this.#number;
      this.#loops.clear();
      this.loopArea.replaceChildren(...[false, true].map((sustain) => this.#loopRow(this.#number, sustain)));
    }
    const { editable } = this.view.controller;
    for (const sustain of [false, true]) {
      const boxes = this.#loops.get(sustain), l = sustain ? s.sustain : s.loop;
      boxes.kind.show(!l ? 'off' : l.kind === LoopKind.PingPong ? 'forth and back' : 'forward');
      boxes.start.show(String(l?.start ?? 0));
      boxes.end.show(String(l?.end ?? 0));
      boxes.start.enable(Boolean(l) && editable);
      boxes.end.enable(Boolean(l) && editable);
      boxes.kind.enable(editable && s.frames > 1);
    }
  }

  #loopRow(number, sustain) {
    const name = sustain ? 'Loop while the key is down' : 'Loop', boxes = {
      kind: fieldBox(field('kind', name, 'choice', 'off', 'off,forward,forth and back'), name, 'off', (kind) => this.setLoop(number, sustain, { kind })),
      start: fieldBox(field('start', 'First frame', 'int', '0'), `${name} start`, '0', (text) => this.setLoop(number, sustain, { start: Number(text), typed: true })),
      end: fieldBox(field('end', 'Behind the last', 'int', '0'), `${name} end`, '0', (text) => this.setLoop(number, sustain, { end: Number(text), typed: true })),
    };
    this.#loops.set(sustain, boxes);
    return el('div', { className: 'tkloop' }, [[name, boxes.kind], ['First frame', boxes.start],
      ['Behind the last', boxes.end]].map(([text, box]) => el('span', {}, [el('span', { className: 'tklabel', textContent: text }), box])));
  }

  /** Changes a loop: { kind, start, end }, what is left out stays. A typed frame that makes no loop is refused with the reason. */
  async setLoop(number, sustain, { kind = null, start = null, end = null, typed = false }) {
    const done = this.view.allowed() && await this.view.controller.run((module) => {
      const s = module.samples[number - 1];
      if (!s) return null;
      if (kind === 'off') return { op: 'loop-set', sample: number, start: 0, end: 0, sustain };
      const now = (sustain ? s.sustain : s.loop) ?? trackerLoop(0, s.frames), a = start ?? now.start, b = end ?? now.end;
      if (typed && (a >= b || b > s.frames)) return { refused: `A loop goes from a first frame to a later one, at most ${s.frames}.` };
      const pingPong = kind === null ? now.kind === LoopKind.PingPong : kind === 'forth and back';
      return { op: 'loop-set', sample: number, start: a, end: b, pingPong, sustain, firstWhole: Boolean(now.oneShotFirst) && !sustain };
    }, sustain ? 'Set the loop while the key is down' : 'Set the loop');
    if (!done && number === this.#number) this.refresh();   // a refusal: the boxes show the module again
    return done;
  }

  #showOpl(patch) { this.opl.show(patch, this.view.controller.editable); }

  // the values of an FM sound that are not the ones it has, as one change
  async #oplValues(values, words) {
    const { view } = this, number = this.#number;
    if (!view.allowed()) return false;
    const now = view.controller.module.samples[number - 1].opl;
    const commands = values.filter(([name, value]) => oplPatchesGet(now, name) !== value).map(([name, value]) => ({ op: 'opl-set', sample: number, field: name, value: String(value) }));
    return commands.length === 0 || view.controller.runAll(commands, words);
  }

  close() { this.wave.close(); }
}
