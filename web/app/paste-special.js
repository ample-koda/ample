// The window Paste special (Serendipity's PasteSpecialWindow): what goes along, where it goes, what changes or stays behind, and the text that is added. It decides
// nothing itself: every tick is sent to the server, which answers with the paste as it would be written (PasteSpecialModel). Enter pastes, Esc changes nothing.
import { el, toast } from './ui.js';

const ROWS = [['at-same', 'Same bars'], ['at-play', 'At the play position'], ['at-bar', 'At bar']];
const WHOLE_BAR = 'The bar is a whole number from 1.';

/**
 * Asks what goes along.
 * @param {{ song: string, onto: string|null, playBar: number|null, show: (choices: object) => Promise<object> }} options `show` gives the paste for some choices.
 * @returns {Promise<object|null>} the choices to paste with, or null when the window was closed.
 */
export async function askPasteSpecial({ song, onto, playBar, show }) {
  const choices = { blocks: {}, settings: {}, sounds: {}, only: false, at: null };
  let shown = await show(choices);   // a text that cannot be pasted at all says so before any window opens
  return new Promise((done) => {
    let asked = 0, pending = false, badBar = '', editor = null, result = null;
    let good = null;   // the choices of what is shown
    const boxes = el('div', { className: 'ps-boxes' }), sounds = el('div'), notes = el('ul', { className: 'ps-notes' }), joined = el('div', { className: 'ps-joined' });
    const wrong = el('p', { className: 'ps-wrong', role: 'alert' }), code = el('div', { className: 'ps-code', 'aria-label': 'What is added' });
    const count = el('p', { className: 'ps-count', 'aria-live': 'polite' }), heading = el('h4', { textContent: 'What goes along' });
    const paste = el('button', { type: 'button', className: 'primary ps-paste', textContent: 'Paste' });
    const cancel = el('button', { type: 'button', textContent: 'Cancel' });
    const close = el('button', { type: 'button', className: 'ps-close', textContent: '✕', 'aria-label': 'Close' });

    const bar = el('input', { type: 'text', inputMode: 'numeric', value: '1', className: 'ps-bar', 'aria-label': 'Bar', hidden: true });
    const where = el('select', { 'aria-label': 'Where' }, ROWS.filter(([id]) => id !== 'at-play' || playBar).map(([id, label]) => el('option', { value: id, textContent: label })));
    const place = el('div', {}, [el('h4', { textContent: 'Where' }), el('div', { className: 'ps-where' }, [where, bar])]);
    const option = (label, only) => {
      const radio = el('input', { type: 'radio', name: 'ps-as', checked: !only, value: only ? 'settings' : 'blocks' });
      radio.onchange = () => { choices.only = only; refresh(); };
      return el('label', { className: 'ps-row' }, [radio, el('span', { textContent: label })]);
    };
    const as = onto ? el('div', {}, [el('h4', { textContent: 'Paste as' }), option('New blocks', false), option(`Only the settings, onto ${onto}`, true)]) : '';
    const left = el('div', { className: 'ps-choices' }, [el('h4', { textContent: 'To' }), el('p', { textContent: song }), as, heading, boxes, sounds, place]);
    const changes = el('div', {}, [el('h4', { textContent: 'Changes, and what stays behind' }), wrong, notes]);
    const right = el('div', { className: 'ps-result' }, [changes, el('h4', { textContent: 'What is added' }), joined, code]);
    const dialog = el('dialog', { className: 'tx-dialog paste-special', 'aria-labelledby': 'ps-title' }, [
      el('div', { className: 'tx-head' }, [el('h2', { id: 'ps-title', textContent: 'Paste special' }), el('span', { className: 'sp' }), close]),
      el('div', { className: 'ps-body' }, [left, right]),
      el('div', { className: 'ps-foot' }, [count, cancel, paste]),
    ]);

    const tick = (id, title, detail, on, into) => {
      const box = el('input', { type: 'checkbox', checked: on, 'data-id': id });
      box.onchange = () => { into[id.replace(/^sound:/, '')] = box.checked; refresh(); };
      return el('label', { className: 'ps-row' }, [box, el('span', {}, [el('span', { textContent: title }), detail ? el('small', { textContent: detail }) : ''])]);
    };

    async function preview(names) {
      const text = shown.preview.join('\n');
      editor?.destroy();
      code.replaceChildren();
      try {
        const { createAmpleEditor } = await import('../vendor/codemirror-ample.js');
        const mirror = {};
        editor = createAmpleEditor(code, mirror, text);
        mirror.readOnly = true;
        mirror.setWrap(true);   // nothing of a long line is cut off, also on a phone
        editor.view.contentDOM.setAttribute('aria-readonly', 'true');
        editor.view.contentDOM.setAttribute('aria-label', 'What is added');
        // the new names stand out
        const marks = names.flatMap((name) => [...text.matchAll(new RegExp(`(?<![\\w-])${name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(?![\\w-])`, 'g'))]
          .map((match) => ({ from: match.index, to: match.index + name.length, cls: 'ps-new' })));
        mirror.setMarks(marks.sort((a, b) => a.from - b.from));
      } catch {
        code.replaceChildren(el('pre', { textContent: text }));
      }
    }

    function draw() {
      const focused = dialog.contains(document.activeElement) ? document.activeElement.dataset?.id : null;
      heading.textContent = shown.only ? 'Which settings' : 'What goes along';
      const into = shown.only ? choices.settings : choices.blocks;
      boxes.replaceChildren(...shown.rows.map((row) => tick(row.id, row.title, row.detail, row.on, into)));
      if (!shown.rows.length) boxes.append(el('p', { className: 'ps-quiet', textContent: shown.only ? 'No other settings' : 'Only the chosen blocks' }));
      sounds.replaceChildren(...(shown.sounds.length ? [el('h4', { textContent: 'New sound of this version' })] : []),
        ...shown.sounds.map((sound) => tick(`sound:${sound.block}`, sound.block, 'off keeps the old sound', sound.on, choices.sounds)));
      if (focused) dialog.querySelector(`[data-id="${CSS.escape(focused)}"]`)?.focus();
      right.hidden = place.hidden = shown.only;   // the boxes say each setting already
      dialog.classList.toggle('ps-narrow', shown.only);
      notes.replaceChildren(...shown.notes.map((note) => el('li', { textContent: note })));
      wrong.textContent = shown.error ?? '';
      wrong.hidden = !shown.error;
      changes.hidden = !shown.notes.length && !shown.error;
      joined.replaceChildren(...shown.joined.map((line) => el('p', { textContent: line })));
      state();
    }

    // the line at the foot and whether Paste can be pressed
    function state() {
      count.textContent = badBar || (shown.only && shown.error ? shown.error : shown.count);
      paste.disabled = pending || Boolean(badBar) || Boolean(shown.error);
    }

    const keep = () => { good = { choices: structuredClone(choices), where: where.value, bar: bar.value }; };

    // no answer: the choices of what is shown come back, so that Paste writes what the window says
    function goBack() {
      Object.assign(choices, structuredClone(good.choices));
      where.value = good.where;
      bar.value = good.bar;
      bar.hidden = where.value !== 'at-bar';
      bar.setAttribute('aria-invalid', 'false');
      badBar = '';
      dialog.querySelectorAll('input[name="ps-as"]').forEach((radio) => { radio.checked = (radio.value === 'settings') === choices.only; });
      pending = false;
      draw();
    }

    async function refresh() {
      const mine = ++asked;
      pending = true;
      state();
      try {
        const answer = await show(choices);
        if (mine !== asked) return;
        const redo = answer.preview.join('\n') !== shown.preview.join('\n');
        shown = answer;
        pending = false;
        keep();
        draw();
        if (redo) await preview(shown.made);
      } catch (error) {
        if (mine !== asked) return;
        toast(error?.message || String(error));
        if (pending) goBack();
      }
    }

    const moved = () => {
      const typed = /^\d{1,6}$/.test(bar.value.trim()) && Number(bar.value) >= 1 && Number(bar.value) <= 100000 ? Number(bar.value) : null;
      bar.hidden = where.value !== 'at-bar';
      badBar = where.value === 'at-bar' && !typed ? WHOLE_BAR : '';
      bar.setAttribute('aria-invalid', String(Boolean(badBar)));
      if (badBar) { state(); return; }
      choices.at = where.value === 'at-play' ? Math.max(1, Math.floor(playBar)) : where.value === 'at-bar' ? typed : null;
      refresh();
    };
    where.onchange = moved;
    bar.oninput = moved;
    // an invalid entry never stays: Esc or leaving the box puts the last good bar back
    const putBack = () => { bar.value = String(choices.at ?? 1); moved(); };
    bar.onblur = () => { if (badBar) putBack(); };
    bar.onkeydown = (event) => {
      if (event.key !== 'Escape' || !badBar) return;
      event.preventDefault();
      event.stopPropagation();
      putBack();
    };

    // with the mark of what is shown: the server pastes exactly that, or says that it changed and nothing is pasted
    paste.onclick = () => { result = { ...choices, confirm: shown.confirm }; dialog.close(); };
    cancel.onclick = close.onclick = () => dialog.close();
    dialog.addEventListener('keydown', (event) => {
      if (event.key !== 'Enter' || event.target.closest('button, .cm-editor, select')) return;
      event.preventDefault();
      if (!paste.disabled) paste.click();
    });
    dialog.addEventListener('close', () => { asked++; editor?.destroy(); dialog.remove(); done(result); }, { once: true });
    document.body.append(dialog);
    keep();
    draw();
    dialog.showModal();
    paste.focus();
    preview(shown.made);
  });
}
