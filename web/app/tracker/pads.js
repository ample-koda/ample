// The keys under the pattern on a phone: the channels, moving, the notes, and the digits and letters of the column under the cursor. Every key is 44 px or more.
// The Studio on a computer has a keyboard for this, so there they are not shown. @ample:tracker-pads
import { move, typeKey } from '../../lib/tracker-host/grid-model.mjs';
import { el, small } from './dom.js';

const NOTES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];
const SIGNS = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ#\\';
const only = (next) => ({ next, command: null, status: '', notes: [], refused: false });

/** The signs that the column under the cursor takes, in the order of the keys. */
export function signsOf(grid, module) {
  const at = { ...grid, record: true, nibble: 0 };
  return [...SIGNS].filter((sign) => typeKey(at, module, sign).command !== null);
}

export class TrackerPads {
  #kind = ''; #signs = '';

  constructor(view) {
    this.view = view;
    const { controller } = view, key = (text, name, press, more = {}) => el('button', { type: 'button', className: 'tkpad', textContent: text, 'aria-label': name, onclick: press, ...more });
    const go = (dx, dy, unit) => () => controller.do((g, m) => only(move(g, m, dx, dy, unit)));
    this.channels = el('div', { className: 'tkchannels', role: 'group', 'aria-label': 'Channel' });
    this.moves = el('div', { className: 'tkpadrow', role: 'group', 'aria-label': 'Move and change' }, [
      key('◀', 'Column to the left', go(-1, 0, 'column')), key('▶', 'Column to the right', go(1, 0, 'column')), key('▲', 'Row up', go(0, -1, 'row')), key('▼', 'Row down', go(0, 1, 'row')),
      key('Off', 'Note off', () => view.commands.do('note-off')), key('Clear', 'Clear', () => view.commands.do('clear')), key('+Row', 'Insert a row in the channel', () => view.commands.do('insert')),
      key('Undo', 'Undo', () => controller.idle.then(() => view.host.undo())),
    ]);
    const stepper = (name, field, low, high) => {
      const value = el('output', { 'aria-label': name }), by = (n) => () => controller.set((g) => ({ ...g, [field]: Math.min(high, Math.max(low, g[field] + n)) }));
      return { value, field, element: el('div', { className: 'tkstepper', role: 'group', 'aria-label': name },
        [key('-', `${name} down`, by(-1)), el('span', {}, [`${name} `, value]), key('+', `${name} up`, by(1))]) };
    };
    this.steppers = [stepper('Octave', 'octave', 0, 9), stepper('Step', 'editStep', 0, 64)];
    this.notes = el('div', { className: 'tkkeyspad notes', role: 'group', 'aria-label': 'Notes' }, NOTES.map((name, offset) => this.#noteKey(name, offset)));
    this.signs = el('div', { className: 'tkkeyspad signs', role: 'group', 'aria-label': 'Digits and letters' });
    this.element = el('section', { className: 'tkpads', 'aria-label': 'Keys', hidden: true }, [
      this.channels, this.moves, el('div', { className: 'tkpadrow' }, this.steppers.map((s) => s.element)), this.notes, this.signs,
    ]);
  }

  // a note sounds as long as it is held; a switch device or a screen reader gives a click only, and then it sounds for a moment
  #noteKey(name, offset) {
    const { view } = this, key = el('button', { type: 'button', className: `tkpad${name.includes('#') ? ' black' : ''}`, textContent: name, 'aria-label': name.replace('#', ' sharp') });
    let held = false;
    const end = () => { if (held) { held = false; view.transport.piano(offset, false); } };
    key.addEventListener('pointerdown', (e) => { held = true; key.setPointerCapture?.(e.pointerId); view.transport.piano(offset, true); e.preventDefault(); });
    for (const type of ['pointerup', 'pointercancel', 'lostpointercapture']) key.addEventListener(type, end);
    key.addEventListener('click', (e) => { if (e.detail > 0) return; view.transport.piano(offset, true); setTimeout(() => view.transport.piano(offset, false), 200); });
    return key;
  }

  /** Shows what belongs to the cursor. */
  read() {
    const { controller } = this.view, { grid, module } = controller;
    this.element.hidden = !small() || !module;
    if (this.element.hidden) return;
    const { length } = module.channels;
    if (this.channels.children.length !== length) {
      this.channels.replaceChildren(...module.channels.map((c, i) => el('button', {
        type: 'button', className: 'tkpad', textContent: String(i + 1), 'aria-label': `Channel ${i + 1}${c.name ? ` ${c.name}` : ''}`,
        onclick: () => controller.do((g, m) => only(move(g, m, i + 1 - g.channel, 0, 'channel'))),
      })));
    }
    [...this.channels.children].forEach((button, i) => {
      const on = i + 1 === grid.channel;
      if (on && button.getAttribute('aria-pressed') !== 'true') this.#bring(button);
      button.setAttribute('aria-pressed', String(on));
    });
    for (const s of this.steppers) s.value.value = String(grid[s.field]);
    const kind = grid.column === 0 ? 'notes' : 'signs';
    if (kind !== this.#kind) { this.#kind = kind; this.notes.hidden = kind !== 'notes'; this.signs.hidden = kind !== 'signs'; }
    if (kind === 'notes') return;
    const signs = signsOf(grid, module), now = signs.join('');
    if (now === this.#signs) return;
    this.#signs = now;
    this.signs.replaceChildren(...signs.map((sign) => el('button', { type: 'button', className: 'tkpad', textContent: sign, onclick: () => this.view.type(sign) })));
  }

  // only the strip moves, never the page; no smooth way for who asked for less motion
  #bring(button) {
    const strip = this.channels, behavior = matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth';
    strip.scrollTo({ left: button.offsetLeft - (strip.clientWidth - button.offsetWidth) / 2, behavior });
  }
}
