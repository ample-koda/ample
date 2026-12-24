// The dials of an FM sound: a wave, an envelope and the rest per operator, how the operators are joined, and the bytes to copy and paste. One control for the sample panel of
// a tracker and for the opl block of a song. The twin of src/Ample.Serendipity/Tracker/OplPatchPanel.cs. @ample:opl
import { OplPatches, oplPatchesFourOperators, oplPatchesGet } from '../../lib/tracker/foundations/opl-patch.mjs';
import { OPL_CONNECTIONS, OPL_WAVES, oplConnectionOf, oplFromHex, oplToHex, oplWave } from '../../lib/tracker-host/opl-sound.mjs';
import { el } from './dom.js';
import { bar, dial, line, title, tool } from './parts.js';

const SVG = 'http://www.w3.org/2000/svg';
const NAMES = ['Operator 1', 'Operator 2', 'Operator 3', 'Operator 4'];
const PARTS = ['modulator', 'carrier', 'modulator2', 'carrier2'];

/** One period of a wave of the chip as a picture. */
function wavePicture(wave, name) {
  const box = document.createElementNS(SVG, 'svg'), shape = document.createElementNS(SVG, 'polyline');
  box.setAttribute('viewBox', '0 0 48 20');
  box.setAttribute('class', 'tkoplwave');
  box.setAttribute('aria-hidden', 'true');
  shape.setAttribute('points', Array.from({ length: 97 }, (_, i) => `${(i / 2).toFixed(1)},${(10 - 9 * oplWave(wave, i / 96)).toFixed(2)}`).join(' '));
  box.append(shape);
  return el('span', { className: 'tkoplpicture', title: name }, [box]);
}

export class OplPanel {
  #dials = new Map(); #waves = new Map(); #shape = ''; #patch = null;

  /**
   * change(field, value, label) and replace(patch, label) write and answer whether it was written. connect(word) sets how the operators are joined; `grows` says that the
   * sound can go from two operators to four. say(text) is where a sentence goes.
   */
  constructor({ change, replace, connect, grows = false, say = () => {} }) {
    Object.assign(this, { change, replace, connect, grows, say });
    this.joined = el('select', { className: 'tkchoice', 'aria-label': 'Connection', title: 'How the operators are joined: fm lets one bend the next, add lets both be heard' });
    this.joined.onchange = async () => { if (!(await connect(this.joined.value))) this.#again(); };
    this.bytes = el('input', { type: 'text', className: 'tkmono', spellcheck: false, autocomplete: 'off', 'aria-label': 'Bytes of the sound', title: '12 bytes, or 24 for four operators' });
    this.bytes.onkeydown = (e) => { if (e.key === 'Enter') this.take(this.bytes.value); else if (e.key === 'Escape') { this.#wrong(''); this.#again(); } };
    this.bytes.onblur = () => { this.#wrong(''); this.bytes.value = this.#patch ? oplToHex(this.#patch) : ''; };
    this.says = el('span', { className: 'tkwrong', role: 'alert', hidden: true });
    this.paste = tool('Paste', 'Paste the bytes', 'Takes the sound that is on the clipboard as 12 or 24 bytes', () => this.#paste());
    this.dials = el('div', { className: 'tkopl' });
    this.element = el('div', { className: 'tkoplpanel' }, [
      bar(el('span', { className: 'tklabel', textContent: 'Connection' }), this.joined), this.dials,
      line('The bytes of the sound, as other programs write them.'),
      bar(this.bytes, tool('Copy', 'Copy the bytes', 'Puts the bytes on the clipboard', () => this.#copy()), this.paste), this.says,
    ]);
  }

  /** Shows a sound; null hides the panel. */
  show(patch, editable = true) {
    this.element.hidden = !patch;
    this.#patch = patch;
    if (!patch) return;
    const four = oplPatchesFourOperators(patch), shape = `${four} ${this.grows}`;
    if (this.#shape !== shape) { this.#shape = shape; this.#build(four); }
    this.joined.value = oplConnectionOf(patch);
    this.joined.disabled = this.paste.disabled = this.bytes.readOnly = !editable;
    if (document.activeElement !== this.bytes) this.bytes.value = oplToHex(patch);
    for (const [name, box] of this.#dials) { box.show(oplPatchesGet(patch, name)); box.enable(editable); }
    for (const [part, group] of this.#waves) {
      const now = oplPatchesGet(patch, `${part}-wave`);
      [...group.children].forEach((button, i) => { button.setAttribute('aria-checked', String(i === now)); button.tabIndex = i === now ? 0 : -1; button.disabled = !editable; });
    }
  }

  // the boxes show the sound of the song again
  #again() { if (this.#patch) this.show(this.#patch, !this.bytes.readOnly); }

  #build(four) {
    this.joined.replaceChildren(...OPL_CONNECTIONS.filter(([, wide]) => this.grows || wide === four).map(([word]) => el('option', { value: word, textContent: word })));
    this.#dials.clear();
    this.#waves.clear();
    this.dials.replaceChildren();
    const row = (text) => { const cells = bar(); this.dials.append(title(text), cells); return cells; };
    PARTS.slice(0, four ? 4 : 2).forEach((part, i) => {
      this.dials.append(title(NAMES[i]), this.#wavesOf(part, NAMES[i]));
      const cells = bar();
      this.dials.append(cells);
      for (const { name, max, help } of OplPatches.Fields) {
        const word = name.slice(part.length + 1);
        if (name.startsWith(`${part}-`) && word !== 'wave') this.#dial(cells, `${part} ${word}`, word, name, max, help);
      }
    });
    const both = row('Both'), feedback = OplPatches.Fields.find((f) => f.name === 'feedback');
    this.#dial(both, 'both feedback', 'feedback', 'feedback', feedback.max, feedback.help);
  }

  #dial(cells, label, word, field, most, help) {
    const box = dial(label, 0, most, async (value) => { if (!(await this.change(field, value, label))) this.#again(); }, { help });
    cells.append(el('span', { className: 'tkoplcell', title: help }, [el('span', { className: 'tklabel', textContent: word }), box]));
    this.#dials.set(field, box);
  }

  // the eight waves as a row of pictures: one is chosen, the arrows go to the next
  #wavesOf(part, name) {
    const group = el('div', { className: 'tkoplwaves', role: 'radiogroup', 'aria-label': `${name} wave` });
    const choose = async (n) => { if (!(await this.change(`${part}-wave`, n, `${part} wave`))) this.#again(); };
    OPL_WAVES.forEach((word, n) => {
      const button = el('button', { type: 'button', role: 'radio', 'aria-label': word, title: word, onclick: () => choose(n) }, [wavePicture(n, word)]);
      button.onkeydown = (e) => {
        const by = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[e.key];
        if (!by) return;
        const next = (n + by + OPL_WAVES.length) % OPL_WAVES.length;
        e.preventDefault();
        e.stopPropagation();
        group.children[next].focus();
        choose(next);
      };
      group.append(button);
    });
    this.#waves.set(part, group);
    return group;
  }

  #wrong(text) {
    this.says.textContent = text;
    this.says.hidden = !text;
    if (text) this.bytes.setAttribute('aria-invalid', 'true'); else this.bytes.removeAttribute('aria-invalid');
  }

  /** Takes bytes as text: a wrong text changes nothing and says why. */
  async take(text) {
    const patch = text.trim() ? oplFromHex(text.trim()) : null;
    if (!patch) { this.#wrong('This is not an FM sound: 12 or 24 bytes such as 21 31 4F 00 F2 D2 52 73 00 00 0C 00.'); return false; }
    if (!this.grows && this.#patch && oplPatchesFourOperators(patch) !== oplPatchesFourOperators(this.#patch)) {
      this.#wrong('This sound has another number of operators than the sample.');
      return false;
    }
    this.#wrong('');
    if (this.#patch && oplToHex(patch) === oplToHex(this.#patch)) { this.#again(); return true; }
    const done = await this.replace(patch, 'the bytes of the sound');
    if (!done) this.#again();
    return done;
  }

  async #copy() {
    if (!this.#patch) return;
    try {
      await navigator.clipboard.writeText(oplToHex(this.#patch));
      this.say('Copied.');
    } catch {
      this.bytes.select();
      this.say('The browser does not let this page write on the clipboard. The bytes are selected: press Ctrl+C.');
    }
  }

  async #paste() {
    let text;
    try { text = await navigator.clipboard.readText(); } catch {
      this.say('The browser does not let this page read the clipboard. Paste in the box of the bytes and press Enter.');
      this.bytes.focus();
      this.bytes.select();
      return;
    }
    await this.take(text);
  }
}
