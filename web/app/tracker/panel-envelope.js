// The envelopes of the instrument under the cursor: points to drag, loops, and where it is while a note plays.
// Twins: TrackerEnvelopePanel.cs and TrackerEnvelopeEditor.cs of src/Ample.Serendipity/Tracker/. @ample:tracker-envelope
import { TrackerNote } from '../../lib/tracker/model/cell.mjs';
import { cellAt } from '../../lib/tracker-host/cells.mjs';
import { byInstruments } from '../../lib/tracker-host/routing.mjs';
import { envelopeText } from '../../lib/tracker-host/take.mjs';
import { dragPoint } from '../../lib/tracker-host/wave-model.mjs';
import { el } from './dom.js';
import { bar, drawing, line, moreButton, tool } from './parts.js';

const HEIGHT = 170, TOP = 16, BOTTOM = 14, NEAR = 7;
const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
const STEPS = [1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384];

/** The value of an envelope at a tick. */
export function envelopeValueAt(points, tick) {
  for (let i = 1; i < points.length; i++) {
    const a = points[i - 1], b = points[i];
    if (tick <= b.tick) return a.value + Math.trunc((b.value - a.value) * Math.max(0, tick - a.tick) / Math.max(1, b.tick - a.tick));
  }
  return points.at(-1)?.value ?? 0;
}

/** Where an envelope is, some ticks after its note began, with its loop while the key is down. */
export function envelopePlaceAt(e, ticks) {
  if (e.points.length === 0) return -1;
  const round = e.sustain ?? e.loop;
  if (round && round.end < e.points.length) {
    const from = e.points[round.start].tick, to = e.points[round.end].tick;
    if (ticks > to) return from + (to > from ? (ticks - from) % (to - from) : 0);
  }
  return Math.min(ticks, e.points.at(-1).tick);
}

/** Draws one envelope and lets it be changed. on: { edited(action, point, tick, value), chosen() }. */
class EnvelopeEditor {
  #envelope = { points: [], on: false, loop: null, sustain: null, releaseNode: null }; #low = 0; #high = 64; #dragged = null; #playing = -1;

  constructor(on) {
    this.on = on;
    this.at = -1;
    this.element = drawing('Envelope', HEIGHT, (g, w, h, c) => this.#draw(g, w, h, c));
    const { element } = this;
    element.addEventListener('pointerdown', (e) => {
      const hit = this.#hitAt(element.at(e));
      if (e.button !== 0) return;
      element.focus();
      if (hit >= 0) { this.at = hit; this.#dragged = { ...this.#envelope.points[hit] }; element.setPointerCapture(e.pointerId); this.#tell(); }
      e.preventDefault();
    });
    element.addEventListener('dblclick', (e) => { const at = element.at(e); if (this.#hitAt(at) < 0) on.edited('add', 0, this.#tickAt(at.x), this.#valueAt(at.y)); });
    element.addEventListener('pointermove', (e) => {
      const at = element.at(e);
      element.style.cursor = this.#dragged || this.#hitAt(at) >= 0 ? 'move' : 'crosshair';
      if (!this.#dragged) return;
      this.#dragged = dragPoint(this.#envelope.points, this.at, this.#tickAt(at.x), this.#valueAt(at.y), this.#low, this.#high);
      this.#tell();
    });
    element.addEventListener('pointerup', () => {
      const to = this.#dragged, was = this.#envelope.points[this.at];
      this.#dragged = null;
      if (to && was && (to.tick !== was.tick || to.value !== was.value)) on.edited('move', this.at, to.tick, to.value);
      element.redraw();
    });
    element.addEventListener('pointercancel', () => { this.#dragged = null; element.redraw(); });
    element.addEventListener('keydown', (e) => this.#key(e));
  }

  show(envelope, low, high) {
    if (this.#dragged || (envelope === this.#envelope && low === this.#low)) return;
    this.#envelope = envelope;
    this.#low = low;
    this.#high = high;
    if (this.at >= envelope.points.length) this.at = envelope.points.length - 1;
    this.#tell();
  }

  play(tick) { if (Math.abs(tick - this.#playing) < 0.01) return; this.#playing = tick; this.element.redraw(); }

  get status() {
    const points = this.#points, p = points[this.at];
    return p ? `Point ${this.at + 1} of ${points.length}: tick ${p.tick}, value ${p.value}` : `${points.length} points`;
  }

  // the points as they are drawn: the one in the hand where the hand is
  get #points() { return this.#dragged ? this.#envelope.points.map((p, i) => (i === this.at ? this.#dragged : p)) : this.#envelope.points; }
  get #length() { const last = this.#envelope.points.at(-1)?.tick; return Math.max(16, last === undefined ? 16 : last + Math.max(4, Math.floor(last / 8))); }
  get #perTick() { return Math.max(0.001, (this.element.clientWidth - 8) / this.#length); }
  #x(tick) { return 4 + tick * this.#perTick; }
  #y(value) { return TOP + (this.#high - value) / (this.#high - this.#low) * (HEIGHT - TOP - BOTTOM); }
  #tickAt(x) { return clamp(Math.round((x - 4) / this.#perTick), 0, 65535); }
  #valueAt(y) { return clamp(Math.round(this.#high - (y - TOP) / (HEIGHT - TOP - BOTTOM) * (this.#high - this.#low)), this.#low, this.#high); }
  #hitAt({ x, y }) { return this.#envelope.points.findLastIndex((p) => Math.abs(this.#x(p.tick) - x) <= NEAR && Math.abs(this.#y(p.value) - y) <= NEAR); }
  #tell() { this.element.say(this.status); this.on.chosen(); this.element.redraw(); }

  #key(e) {
    const { points } = this.#envelope, by = e.shiftKey ? 8 : 1, p = points[this.at], dx = { ArrowLeft: -by, ArrowRight: by }[e.key] ?? 0, dy = { ArrowUp: by, ArrowDown: -by }[e.key] ?? 0;
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    if ((e.key === 'PageDown' || e.key === 'PageUp') && points.length > 0) { this.at = clamp(this.at + (e.key === 'PageDown' ? 1 : -1), 0, points.length - 1); this.#tell();
      } else if ((dx || dy) && p) {
      const to = dragPoint(points, this.at, p.tick + dx, p.value + dy, this.#low, this.#high);
      if (to.tick !== p.tick || to.value !== p.value) this.on.edited('move', this.at, to.tick, to.value);
    } else if (e.key === 'Delete' && this.at > 0 && p) this.on.edited('delete', this.at, 0, 0);
    else if (e.key === 'Insert') {
      if (this.at < 0 && points.length > 0) this.at = 0;   // no point is chosen yet: the new one goes behind the first
      const from = points[this.at]?.tick ?? 0, to = points[this.at + 1]?.tick ?? from + 16, middle = Math.floor((from + to) / 2);
      if (points.length === 0) this.on.edited('add', 0, 0, this.#high);
      else if (to - from > 1) this.on.edited('add', 0, middle, envelopeValueAt(points, middle));
    } else return;
    e.preventDefault();
    e.stopPropagation();
  }

  #draw(g, w, h, c) {
    const points = this.#points, e = this.#envelope, step = STEPS.find((s) => s * this.#perTick >= 34) ?? 16384, bottom = h - BOTTOM;
    g.fillStyle = c.back;
    g.fillRect(0, 0, w, h);
    for (let t = 0; t <= this.#length; t += step) { g.fillStyle = c.line; g.fillRect(this.#x(t), TOP, 1, bottom - TOP); g.fillStyle = c.muted; g.fillText(String(t), this.#x(t) + 2, bottom + 1); }
    if (this.#low < 0) { g.fillStyle = c.line; g.fillRect(0, this.#y(0), w, 1); }
    if (points.length === 0) { g.fillStyle = c.muted; g.fillText('No points. A double click adds one.', 8, TOP + 4); return; }
    const part = (range, name, y, colour) => {
      if (!range || range.end >= points.length) return;
      const a = this.#x(points[range.start].tick), b = this.#x(points[range.end].tick);
      g.fillStyle = colour;
      g.fillRect(a, y, Math.max(2, b - a), 2);
      g.fillStyle = c.text;
      g.fillText(name, b + 3, y - 5);
    };
    part(e.loop, 'loop', TOP, c.loop);
    part(e.sustain, 'sustain', TOP + 12, c.sustain);
    g.strokeStyle = e.on ? c.wave : c.muted;
    g.lineWidth = 2;
    g.beginPath();
    points.forEach((p, i) => g[i ? 'lineTo' : 'moveTo'](this.#x(p.tick), this.#y(p.value)));
    g.lineTo(w, this.#y(points.at(-1).value));
    g.stroke();
    points.forEach((p, i) => {
      g.fillStyle = i === this.at ? c.text : c.wave;
      g.fillRect(this.#x(p.tick) - 4, this.#y(p.value) - 4, 8, 8);
      if (i === this.at) { g.strokeStyle = c.cursor; g.strokeRect(this.#x(p.tick) - 5, this.#y(p.value) - 5, 10, 10); }
      if (e.releaseNode === i) { g.fillStyle = c.text; g.fillText('release', this.#x(p.tick) + 5, this.#y(p.value) - 14); }
    });
    if (this.#playing >= 0) { g.fillStyle = c.text; g.fillRect(this.#x(this.#playing), TOP, 1.5, bottom - TOP); }
  }

  close() { this.element.close(); }
}

const WORDS = [['volume', 'Volume'], ['pan', 'Pan'], ['pitch', 'Pitch or filter']];
const KEYS = { volume: 'volumeEnvelope', pan: 'panEnvelope', pitch: 'pitchEnvelope' };

export class TrackerEnvelopePanel {
  #word = 'volume'; #row = null; #struck = -1; #ticks = 0;

  constructor(view) {
    this.view = view;
    this.which = el('select', { className: 'tkchoice', 'aria-label': 'Which envelope' }, WORDS.map(([value, textContent]) => el('option', { value, textContent })));
    this.which.onchange = () => { this.#word = this.which.value; this.refresh(); };
    const check = (name, text, change) => {
      const input = el('input', { type: 'checkbox', 'aria-label': text, onchange: () => this.#change((e) => ({ ...e, [name]: input.checked }), change) });
      return Object.assign(el('label', { className: 'tkcheck' }, [input, document.createTextNode(` ${text}`)]), { input });
    };
    this.isOn = check('on', 'On', 'Switched the envelope');
    this.carry = check('carry', 'Carry', 'Changed carry');
    this.filter = check('isFilter', 'Moves the filter', 'Changed what the envelope moves');
    this.editor = new EnvelopeEditor({ edited: (action, point, tick, value) => this.#edit({ op: 'envelope-point', action, point, tick, value }, 'Changed the envelope'),
      chosen: () => { this.point.textContent = this.editor.status; } });
    this.point = line();
    const mark = (text, name, make) => tool(text, name, name, () => {
      if (this.editor.at < 0) { this.view.say('Choose a point of the envelope first.'); return; }
      this.#change(make, name);
    });
    const range = (key, end) => (e, at) => {
      const now = e[key] ?? { start: at, end: at };
      return { ...e, [key]: end ? { start: Math.min(now.start, at), end: at } : { start: at, end: Math.max(now.end, at) } };
    };
    this.marks = bar(
      mark('Loop from here', 'Loop from this point', range('loop', false)), mark('Loop to here', 'Loop to this point', range('loop', true)),
        mark('No loop', 'Take the loop away', (e) => ({ ...e, loop: null })),
      mark('Hold from here', 'Hold from this point', range('sustain', false)), mark('Hold to here', 'Hold to this point', range('sustain', true)),
        mark('No hold', 'Take the hold away', (e) => ({ ...e, sustain: null })),
      mark('Release here', 'Release at this point', (e, at) => ({ ...e, releaseNode: e.releaseNode === at ? null : at })), moreButton(view, 'Envelope'),
    );
    this.none = line('Only instruments have envelopes. "Use instruments" in the Instrument panel makes them.');
    this.body = el('div', {}, [this.which, bar(this.isOn, this.carry, this.filter), this.editor.element, this.point, this.marks]);
    this.element = el('div', {}, [this.none, this.body]);
  }

  get #number() { return Math.max(1, this.view.controller.grid.instrument); }
  get #now() { const { module } = this.view.controller, i = byInstruments(module) ? module.instruments[this.#number - 1] : null; return i ? i[KEYS[this.#word]] : null; }
  // the pitch envelope is written as filter when it moves the filter
  #name(e) { return this.#word === 'pitch' && e.isFilter ? 'filter' : this.#word; }

  refresh() {
    const now = this.#now, { editable } = this.view.controller, signed = this.#word !== 'volume';
    this.none.hidden = Boolean(now);
    this.body.hidden = !now;
    if (!now) return;
    this.isOn.input.checked = now.on;
    this.carry.input.checked = now.carry;
    this.filter.input.checked = now.isFilter;
    this.filter.hidden = this.#word !== 'pitch';
    for (const box of [this.isOn, this.carry, this.filter]) box.input.disabled = !editable;
    this.editor.element.setAttribute('aria-label', `${WORDS.find(([w]) => w === this.#word)[1]} envelope`);
    this.editor.show(now, signed ? -32 : 0, signed ? 32 : 64);
    this.point.textContent = this.editor.status;
  }

  async #edit(command, done, e = this.#now) {
    if (!e || !this.view.allowed() || !(await this.view.controller.run({ ...command, instrument: this.#number, envelope: this.#name(e) }, done))) this.refresh();
  }

  #change(make, done) {
    const e = this.#now;
    if (!e) return;
    const next = make(e, this.editor.at);
    this.#edit({ op: 'envelope-set', value: envelopeText(next) }, done, next);
  }

  /** The row that sounds, the frames since it began and the rate: the line in the drawing follows the last note of this instrument. */
  playing(row, frames, rate) {
    const { module } = this.view.controller, number = this.#number;
    if (!row || !module) { this.#row = null; this.#struck = -1; this.#ticks = 0; this.editor.play(-1); return; }
    if (this.#row?.frame !== row.frame) {
      if (this.#row) { if (row.frame < this.#row.frame) this.#struck = -1; this.#ticks += Math.max(1, this.#row.speed); }
      this.#row = row;
      const pattern = module.patterns[row.pattern];
      for (let c = 1; pattern && row.row < pattern.rows && c <= pattern.channels; c++) {
        const cell = cellAt(module, row.pattern, row.row, c);
        if (cell.instrument === number && cell.note >= TrackerNote.Min && cell.note <= TrackerNote.Max) this.#struck = this.#ticks;
      }
    }
    if (this.#struck < 0 || !this.#now || !this.element.checkVisibility()) return;
    const perTick = rate * 2.5 / Math.max(1, row.tempoTenThousandths / 10000);
    this.editor.play(envelopePlaceAt(this.#now, this.#ticks - this.#struck + Math.min(Math.max(1, row.speed), frames / perTick)));
  }

  close() { this.editor.close(); }
}
