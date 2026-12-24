// The instrument under the cursor: what every key plays, its values, and the bridges to blocks of the song.
// Twins: TrackerInstrumentPanel.cs and TrackerNoteMap.cs of src/Ample.Serendipity/Tracker/. @ample:tracker-instrument
import { cellCodec } from '../../lib/tracker/index.mjs';
import { el } from './dom.js';
import { bar, choice, commandButton, drawing, fieldPanel, line, moreButton, tool } from './parts.js';

const OCTAVES = 10, KEYS = 12, ROW = 15, LEFT = 26;
const noteName = (key) => cellCodec.noteName(key);
const BLACK = new Set([1, 3, 6, 8, 10]);

/** Ten octaves of keys, a row per octave; every key has the colour of its sample. on: { chosen(), asked(from, to) }. */
export class TrackerNoteMap {
  #instrument = null; #from = 61; #to = 61; #drag = false;

  constructor(on) {
    this.on = on;
    this.element = drawing('Keys of the instrument', OCTAVES * ROW + 2, (g, w, h, c) => this.#draw(g, w, h, c));
    const { element } = this;
    element.addEventListener('pointerdown', (e) => {
      const key = this.#keyAt(e);
      if (e.button !== 0 || key === null) return;
      element.focus();
      element.setPointerCapture(e.pointerId);
      this.#drag = true;
      this.#choose(e.shiftKey ? this.#from : key, key);
      e.preventDefault();
    });
    element.addEventListener('pointermove', (e) => { const key = this.#drag ? this.#keyAt(e) : null; if (key !== null) this.#choose(this.#from, key); });
    element.addEventListener('pointerup', () => { if (!this.#drag) return; this.#drag = false; if (this.#from !== this.#to) this.#ask(); });
    element.addEventListener('pointercancel', () => { this.#drag = false; });
    element.addEventListener('dblclick', () => this.#ask());
    element.addEventListener('keydown', (e) => {
      const by = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: KEYS, ArrowDown: -KEYS }[e.key];
      if (by) { const to = Math.min(120, Math.max(1, this.#to + by)); this.#choose(e.shiftKey ? this.#from : to, to); } else if (e.key === 'Enter') this.#ask(); else return;
      e.preventDefault();
      e.stopPropagation();
    });
  }

  show(instrument) { this.#instrument = instrument; this.element.say(this.status); this.element.redraw(); }

  /** What the chosen keys play. */
  get status() {
    if (!this.#instrument) return '';
    const low = Math.min(this.#from, this.#to), high = Math.max(this.#from, this.#to), entry = this.#instrument.map[low - 1];
    const keys = low === high ? noteName(low) : `${noteName(low)} to ${noteName(high)}`;
    if (!(entry?.sample > 0)) return `${keys}: no sample`;
    return `${keys}: sample ${entry.sample} at ${entry.note >= 1 && entry.note <= 120 ? noteName(entry.note) : 'no note'}`;
  }

  #choose(from, to) { this.#from = from; this.#to = to; this.element.say(this.status); this.on.chosen(); this.element.redraw(); }
  #ask() { this.on.asked(Math.min(this.#from, this.#to), Math.max(this.#from, this.#to)); }

  #keyAt(e) {
    const { x, y } = this.element.at(e), octave = OCTAVES - 1 - Math.floor(y / ROW), key = Math.floor((x - LEFT) / ((this.element.clientWidth - LEFT) / KEYS));
    return octave < 0 || octave >= OCTAVES || key < 0 || key >= KEYS ? null : octave * KEYS + key + 1;
  }

  #draw(g, w, h, c) {
    const width = (w - LEFT) / KEYS, low = Math.min(this.#from, this.#to), high = Math.max(this.#from, this.#to);
    g.fillStyle = c.back;
    g.fillRect(0, 0, w, h);
    for (let octave = 0; octave < OCTAVES; octave++) {
      const y = (OCTAVES - 1 - octave) * ROW;
      g.fillStyle = c.muted;
      g.fillText(`C-${octave}`, 2, y + 2);
      for (let k = 0; k < KEYS; k++) {
        const key = octave * KEYS + k + 1, sample = this.#instrument?.map[key - 1]?.sample ?? 0, x = LEFT + k * width;
        g.fillStyle = sample > 0 ? `hsl(${sample * 47 % 360} 45% ${BLACK.has(k) ? 32 : 42}%)` : BLACK.has(k) ? c.dark : c.light;
        g.fillRect(x + 0.5, y + 0.5, width - 1, ROW - 1);
        if (sample > 0 && width >= 14) { g.fillStyle = '#fff'; g.fillText(String(sample), x + 3, y + 2); }
        if (key >= low && key <= high) { g.strokeStyle = c.cursor; g.lineWidth = 2; g.strokeRect(x + 1, y + 1, width - 2, ROW - 2); }
      }
    }
  }

  close() { this.element.close(); }
}

export class TrackerInstrumentPanel {
  constructor(view) {
    this.view = view;
    const { controller, around } = view, number = () => Math.max(1, controller.grid.instrument);
    this.which = choice('Instrument', (n) => controller.set((g) => ({ ...g, instrument: n })));
    this.plain = line('The cells of this module name samples, so there are no instruments. The Sample panel has their values.');
    this.turn = commandButton(view, 'Use instruments', 'modulate-to-instruments');
    this.record = tool('Instrument from a block…', 'Instrument from a block', 'Records a synth or another instrument of a song note by note, and maps the samples to the keys',
      () => around.instrument());
    this.keys = line();
    this.map = new TrackerNoteMap({
      chosen: () => { this.keys.textContent = this.map.status; },
      asked: (from, to) => view.askCommand('map-set', { from: noteName(from), to: noteName(to), sample: String(controller.context.sample) }),
    });
    this.fields = fieldPanel(controller, 'instrument');
    this.bridges = bar(
      tool('Play with an AMPLE block…', 'Play with an AMPLE block', 'The module is silent here and gives its notes to a synth or a sampler', () => around.playWith(number())),
      tool('Use this instrument in the song', 'Use this instrument in the song', 'A second tracker block that plays the notes of a clip with this instrument', () => around.use(number())),
      tool('Make a sampler', 'Make a sampler of this instrument', 'A sampler block with the samples, keys and loops of this instrument', () => around.sampler(number())),
    );
    this.element = el('div', {}, [
      this.which, bar(commandButton(view, 'Add…', 'instrument-add'), commandButton(view, 'Duplicate', 'instrument-duplicate'), commandButton(view, 'Delete…', 'instrument-delete'),
        moreButton(view, 'Instrument')),
      this.plain, bar(this.turn, this.record), this.map.element, this.keys, this.fields, this.bridges,
    ]);
  }

  refresh() {
    const { controller, host, around } = this.view, { module, grid } = controller, number = Math.max(1, grid.instrument), instruments = module.profile.instrumentMode;
    this.which.fill((instruments ? module.instruments : module.samples).map((x, i) => [i + 1, x.name]), number);
    this.plain.hidden = this.turn.hidden = instruments;
    this.turn.disabled = !controller.editable;
    const there = instruments && number <= module.instruments.length;
    this.map.element.hidden = this.keys.hidden = this.fields.hidden = !there;
    this.map.show(there ? module.instruments[number - 1] : null);
    this.keys.textContent = this.map.status;
    this.fields.show(there ? number : null);
    this.record.hidden = !around.there;
    this.bridges.hidden = !around.there || !host.block;
  }

  close() { this.map.close(); }
}
