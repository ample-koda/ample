// The wave of a sample: select, loops with handles, zoom, and drawing in it. The twin of src/Ample.Serendipity/Tracker/TrackerSampleWave.cs. @ample:tracker-wave
import { SampleEncoding } from '../../lib/tracker/model/sample.mjs';
import { dragLoop, snapToZero, waveFrameAt, waveFrom, waveShow, waveWhole, waveXOf, waveZoom } from '../../lib/tracker-host/wave-model.mjs';
import { drawing } from './parts.js';

const NEAR = 6, HEIGHT = 150, MOST_DRAWN = 2 ** 20;
const HANDLES = ['Loop start', 'Loop end', 'Sustain start', 'Sustain end'];
const clamp = (n, low, high) => Math.min(high, Math.max(low, n));

/** on: { selected(), looped(sustain, start, end), drew(at, values), said(text) }. */
export class TrackerWave {
  #sample = null; #view = waveWhole(0, 1); #hold = null; #moved = 0; #peaks = null; #touches = new Map(); #pinch = 0;

  constructor(on) {
    this.on = on;
    this.range = { from: 0, to: 0 };
    this.drawing = false;   // the pen
    this.element = drawing('Wave of the sample', HEIGHT, (g, w, h, c) => this.#draw(g, w, h, c));
    this.element.resized = () => {
      const width = Math.max(1, this.element.clientWidth), v = this.#view, whole = v.perPixel * v.width >= v.frames - 1;
      this.#look(whole ? waveWhole(v.frames, width) : waveFrom({ ...v, width }, v.first));
    };
    const listen = (type, f, options) => this.element.addEventListener(type, f, options);
    listen('pointerdown', (e) => this.#down(e));
    listen('pointermove', (e) => this.#move(e));
    listen('pointerup', (e) => this.#up(e));
    listen('pointercancel', (e) => { this.#touches.delete(e.pointerId); this.#hold = null; this.element.redraw(); });
    listen('wheel', (e) => {
      if (document.activeElement !== this.element && !e.ctrlKey) return;   // the panel scrolls past it until it is chosen
      const v = this.#view;
      this.#look(e.shiftKey ? waveFrom(v, v.first + Math.sign(e.deltaY || e.deltaX) * v.width * v.perPixel / 8) : waveZoom(v, e.deltaY < 0 ? 0.7 : 1 / 0.7, this.element.at(e).x));
      e.preventDefault();
    }, { passive: false });
    listen('keydown', (e) => this.#key(e));
  }

  // a sample of 8 bits holds -128 to 127
  get #full() { return this.#sample?.encoding === SampleEncoding.Pcm8 ? 128 : 32768; }

  #look(view) { this.#view = view; this.#peaks = null; this.element.redraw(); }

  show(sample) {
    if (sample === this.#sample) return;
    const other = !this.#sample || !sample || sample.frames !== this.#sample.frames || sample.textPath !== this.#sample.textPath;
    this.#sample = sample;
    this.#hold = null;
    if (other) { this.range = { from: 0, to: 0 }; this.#view = waveWhole(sample?.frames ?? 0, Math.max(1, this.element.clientWidth)); }
    this.#look(this.#view);
  }

  zoom(factor) { this.#look(waveZoom(this.#view, factor, this.#view.width / 2)); }

  /** Shows the whole sample, or the loop from near. */
  look(loop) {
    const l = loop ? this.#sample?.loop ?? this.#sample?.sustain : null;
    if (loop && !l) this.on.said('This sample has no loop.');
    this.#look(l ? waveShow(this.#view, l.start, l.end) : waveWhole(this.#view.frames, Math.max(1, this.element.clientWidth)));
  }

  select(a, b) {
    const { frames } = this.#view, [from, to] = [clamp(Math.min(a, b), 0, frames), clamp(Math.max(a, b), 0, frames)];
    this.range = from === to ? { from: 0, to: 0 } : { from, to };
    this.element.say(from === to ? 'Nothing selected' : `Frames ${from} to ${to} selected`);
    this.on.selected();
    this.element.redraw();
  }

  #handleAt({ x, y }) {
    const s = this.#sample, low = y > HEIGHT / 2;
    for (const sustain of [low, !low]) {   // where both stand on one place, the sustain loop has its handles in the lower half
      const l = sustain ? s?.sustain : s?.loop;
      if (l && Math.abs(waveXOf(this.#view, l.start) - x) <= NEAR) return { sustain, handle: 'start', start: l.start, end: l.end };
      if (l && Math.abs(waveXOf(this.#view, l.end) - x) <= NEAR) return { sustain, handle: 'end', start: l.start, end: l.end };
    }
    return null;
  }

  #down(e) {
    if (e.button !== 0 || !(this.#sample?.frames > 0)) return;
    this.element.focus();
    this.element.setPointerCapture(e.pointerId);
    const at = this.element.at(e);
    this.#touches.set(e.pointerId, at);
    e.preventDefault();
    if (this.#touches.size === 2) { const [a, b] = [...this.#touches.values()]; this.#hold = null; this.#pinch = Math.abs(a.x - b.x) || 1; return; }
    if (this.drawing) {
      this.#hold = { drawn: new Map(), last: Math.min(waveFrameAt(this.#view, at.x), this.#sample.frames - 1) };
      this.#drawTo(at);
      return;
    }
    this.#hold = this.#handleAt(at) ?? { anchor: waveFrameAt(this.#view, at.x) };
    if (this.#hold.anchor !== undefined) this.select(this.#hold.anchor, this.#hold.anchor);
  }

  #move(e) {
    const at = this.element.at(e), hold = this.#hold;
    if (this.#touches.has(e.pointerId)) this.#touches.set(e.pointerId, at);
    if (this.#touches.size === 2) {
      const [a, b] = [...this.#touches.values()], far = Math.abs(a.x - b.x) || 1;
      this.#look(waveZoom(this.#view, this.#pinch / far, (a.x + b.x) / 2));
      this.#pinch = far;
    } else if (!hold) this.element.style.cursor = this.drawing ? 'crosshair' : this.#handleAt(at) ? 'ew-resize' : 'text';
    else if (hold.drawn) this.#drawTo(at);
    else if (hold.handle) {
      let frame = waveFrameAt(this.#view, at.x);
      // the wave is joined where it goes through zero; Alt gives every frame
      if (!e.altKey) frame = snapToZero(this.#sample.data, this.#sample.channels, frame, Math.floor(Math.max(1, this.#view.perPixel * NEAR)));
      Object.assign(hold, dragLoop(this.#sample.frames, hold.start, hold.end, hold.handle, frame), { changed: true });
      this.element.redraw();
    } else this.select(hold.anchor, waveFrameAt(this.#view, at.x));
  }

  #up(e) {
    this.#touches.delete(e.pointerId);
    const hold = this.#hold;
    this.#hold = null;
    this.element.redraw();
    if (hold?.changed) this.on.looped(hold.sustain, hold.start, hold.end);
    if (hold?.drawn?.size > 0) {
      const first = hold.low, values = Array.from({ length: hold.drawn.size }, (_, i) => hold.drawn.get(first + i) ?? 0);
      this.on.drew(first, values);
    }
  }

  // every frame between two places of the pointer gets a value
  #drawTo({ x, y }) {
    const hold = this.#hold, half = HEIGHT / 2, frame = clamp(waveFrameAt(this.#view, x), 0, this.#sample.frames - 1);
    const value = clamp(Math.trunc((half - y) / (half - 2) * this.#full), -this.#full, this.#full - 1), before = hold.drawn.get(hold.last) ?? value, length = frame - hold.last;
    if (hold.drawn.size + Math.abs(length) > MOST_DRAWN) { this.#hold = null; this.on.said('That is too much to draw at once: zoom in first.'); this.element.redraw(); return; }
    for (let i = 0; i <= Math.abs(length); i++) hold.drawn.set(hold.last + Math.sign(length) * i, length === 0 ? value : before + Math.trunc((value - before) * i / Math.abs(length)));
    hold.low = Math.min(hold.low ?? frame, frame, hold.last);
    hold.last = frame;
    this.element.redraw();
  }

  #key(e) {
    const s = this.#sample;
    if (!(s?.frames > 0) || e.altKey) return;
    const by = ({ ArrowLeft: -1, ArrowRight: 1 }[e.key] ?? 0) * Math.floor(Math.max(1, this.#view.perPixel)), ctrl = e.ctrlKey || e.metaKey;
    if (by !== 0 && ctrl) {
      const sustain = this.#moved >= 2, l = sustain ? s.sustain : s.loop, start = this.#moved % 2 === 0;
      if (!l) return;
      const to = dragLoop(s.frames, l.start, l.end, start ? 'start' : 'end', (start ? l.start : l.end) + by);
      this.on.looped(sustain, to.start, to.end);
    } else if (by !== 0 && e.shiftKey) {
      const none = this.range.to === this.range.from, from = none ? waveFrameAt(this.#view, 0) : this.range.from;
      this.select(from, (none ? from : this.range.to) + by);
    } else if (by !== 0) this.#look(waveFrom(this.#view, this.#view.first + by * 20));
    else if (e.key === 'PageUp' || e.key === 'PageDown') { this.#moved = (this.#moved + (e.key === 'PageDown' ? 1 : 3)) % 4; this.element.say(HANDLES[this.#moved]);
      this.on.said(`Ctrl with the arrows moves: ${HANDLES[this.#moved].toLowerCase()}.`); }
    else if (['+', '='].includes(e.key) && !ctrl) this.zoom(0.7);
    else if (e.key === '-' && !ctrl) this.zoom(1 / 0.7);
    else if (ctrl && e.key.toLowerCase() === 'a') this.select(0, s.frames);
    else return;
    e.preventDefault();
    e.stopPropagation();
  }

  // the lowest and the highest value of every pixel, both sides together
  #build(width) {
    const s = this.#sample, v = this.#view, low = new Float32Array(width), high = new Float32Array(width);
    for (let x = 0; x < width; x++) {
      const from = Math.max(0, Math.floor(v.first + x * v.perPixel)), to = Math.min(s.frames, Math.max(from + 1, Math.ceil(v.first + (x + 1) * v.perPixel)));
      let a = 0, b = 0;
      if (from < to) { a = 32767; b = -32768; }
      const jump = Math.max(1, Math.floor((to - from) / 512));   // a long sample is looked at in 512 places per pixel
      for (let f = from; f < to; f += jump) for (let c = 0; c < s.channels; c++) { const value = s.data[f * s.channels + c]; if (value < a) a = value; if (value > b) b = value; }
      low[x] = a;
      high[x] = b;
    }
    return { low, high, width };
  }

  #draw(g, w, h, c) {
    const s = this.#sample, half = h / 2, y = (value) => half - value / this.#full * (half - 2), x = (frame) => waveXOf(this.#view, frame);
    g.fillStyle = c.back;
    g.fillRect(0, 0, w, h);
    g.fillStyle = c.line;
    g.fillRect(0, half, w, 1);
    if (!(s?.frames > 0)) return;
    const between = (from, to, top, height, colour) => { const a = clamp(x(from), 0, w), b = clamp(x(to), 0, w); g.fillStyle = colour; g.fillRect(a, top, Math.max(0, b - a), height); };
    if (this.range.to > this.range.from) between(this.range.from, this.range.to, 0, h, c.select);
    if (this.#peaks?.width !== Math.ceil(w)) this.#peaks = this.#build(Math.ceil(w));
    g.fillStyle = c.wave;
    for (let i = 0; i < this.#peaks.width; i++) { const top = y(this.#peaks.high[i]); g.fillRect(i, top, 1, Math.max(1, y(this.#peaks.low[i]) - top)); }
    const hold = this.#hold, loop = (l, name, top, colour) => {
      if (!l) return;
      between(l.start, l.end, top + 12, 2, colour);
      for (const [frame, text] of [[l.start, name], [l.end, '']]) {
        const at = x(frame);
        if (at < -1 || at > w + 1) continue;
        g.fillStyle = colour;
        g.fillRect(at - 1, 0, 2, h);
        g.fillStyle = c.text;
        if (text) g.fillText(text, at + 3, top);
      }
    };
    loop(hold?.handle && !hold.sustain ? hold : s.loop, 'loop', 0, c.loop);
    loop(hold?.handle && hold.sustain ? hold : s.sustain, 'sustain', h - 14, c.sustain);
    (s.cues ?? []).forEach((frame, i) => {
      const at = x(frame);
      if (at < 0 || at > w) return;
      g.fillStyle = c.muted;
      g.fillRect(at, 14, 1, h - 28);
      g.fillStyle = c.text;
      g.fillText(String(i + 1), at + 2, 14);
    });
    if (hold?.drawn) { g.fillStyle = c.bad; for (const [frame, value] of hold.drawn) { const at = x(frame); if (at >= -2 && at <= w) g.fillRect(at - 1, y(value) - 1, 3, 3); } }
  }

  close() { this.element.close(); }
}
