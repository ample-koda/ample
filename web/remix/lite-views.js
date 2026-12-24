// The three views of a song in Remix (issue 61): Channel rack, Piano roll and Code, beside each other above the editor. The rack reads the drums blocks and writes a step
// through the editor, so there is one text and one Undo. The view is kept in this browser; without a choice the workflow says which one is first (remix.start: Code for AMPLE).
import { behaviour, chooseWorkflow, onBehaviour, workflow } from '../app/workflow.js';
import { addBeat, isSolo, muteEdit, rackOf, soloEdit, stepEdit } from './lite-rack.mjs';
import { findClips } from './lite-roll-source.mjs';

export const VIEW_KEY = 'ample-remix.view';
const VIEWS = ['rack', 'roll', 'code'];
const $ = (selector) => document.querySelector(selector);
const el = (tag, className, text) => { const made = document.createElement(tag); if (className) made.className = className; if (text != null) made.textContent = text; return made; };
const kept = () => { try { const view = localStorage.getItem(VIEW_KEY); return VIEWS.includes(view) ? view : null; } catch { return null; } };
const title = (name) => name.charAt(0).toUpperCase() + name.slice(1);

/**
 * @param {{ editor: () => object | null, song: () => boolean, openRoll: (name?: string) => void, toast: (text: string, kind?: string) => void }} host
 */
export function createViews(host) {
  const tabs = [...document.querySelectorAll('#rx-song-views [role="tab"]')], panel = $('#rx-song-panel');
  let view = kept() ?? (behaviour('remix.start') === 'rack' ? 'rack' : 'code'), drawn = '', changed = null;

  const text = () => host.editor()?.getText() ?? '';

  function show(next, { keep = false, focus = false } = {}) {
    view = next;
    if (keep) { try { localStorage.setItem(VIEW_KEY, view); } catch { /* storage may be blocked: it holds for this visit */ } }
    sync();
    if (focus) tabs.find((t) => t.dataset.view === view)?.focus();
  }

  /** The tabs and the panel of the open file: only a song has them; another file always shows its text. */
  function sync() {
    const song = host.song();
    $('#rx-song-views').hidden = !song;
    const now = song ? view : 'code';
    document.body.dataset.songView = now;
    for (const tab of tabs) {
      const on = tab.dataset.view === now;
      tab.setAttribute('aria-selected', String(on));
      tab.tabIndex = on ? 0 : -1;
    }
    panel.hidden = now === 'code';
    panel.setAttribute('aria-labelledby', `rx-song-${now}`);
    if (now === 'code') { drawn = ''; panel.textContent = ''; } else draw(true);
  }

  /** The text of the song changed (typed, undone, written by the rack or by the roll). */
  function songChanged() { if (!panel.hidden) draw(false); }

  function draw(force) {
    const now = text();
    if (!force && now === drawn) return;
    drawn = now;
    const focused = panel.contains(document.activeElement) ? document.activeElement.dataset.key : null, scrolls = [...panel.querySelectorAll('.rx-rack-rows')].map((r) => r.scrollLeft);
    panel.textContent = '';
    if (view === 'roll') drawClips(now); else drawRack(now);
    [...panel.querySelectorAll('.rx-rack-rows')].forEach((rows, i) => { rows.scrollLeft = scrolls[i] ?? 0; });
    if (focused) [...panel.querySelectorAll('[data-key]')].find((e) => e.dataset.key === focused)?.focus();
    changed = null;
  }

  function write(edit) {
    if (!edit) return;
    changed = { from: edit.from, to: edit.from + edit.text.length };
    host.editor()?.replaceRange(edit.from, edit.to, edit.text);
    draw(true);   // at once; the editor tells the page about its text a moment later
  }

  function drawRack(song) {
    const racks = rackOf(song);
    if (!racks.length) {
      const none = el('div', 'rx-song-none');
      const add = el('button', 'primary', 'Add a beat');
      add.type = 'button';
      add.dataset.key = 'add-beat';
      add.onclick = () => { const made = addBeat(text()); if (made.edit) write(made.edit); else host.toast(made.why, 'error'); };
      none.append(el('p', '', 'This song has no drums yet. Add a beat with four channels, or open the notes of a clip in Piano roll.'), add);
      panel.append(none);
      return;
    }
    const top = el('div', 'rx-rack-top'), all = el('div', 'rx-racks');
    racks.forEach((rack, r) => all.append(rackView(rack, r, racks.length > 1)));
    for (const order of new Set(racks.map((rack) => rack.order).filter(Boolean))) all.append(el('p', 'rx-rack-why', `Plays: ${order}.`));
    top.append(all, el('p', 'rx-rack-help', 'Press Play. Click a step to change the beat. The code changes with it.'));
    panel.append(top, codeOf(song, racks));
  }

  function rackView(rack, r, named) {
    const box = el('section', 'rx-rack');
    const heading = rack.pattern ? `${rack.name}: ${rack.pattern}` : rack.name;
    box.setAttribute('aria-label', `Channel rack ${heading}`);
    if (named) box.append(el('h3', '', heading));
    if (rack.why) box.append(el('p', 'rx-rack-why', rack.why));
    const rows = el('div', 'rx-rack-rows');
    rack.voices.forEach((voice, v) => {
      const row = el('div', 'rx-rack-row'), name = title(voice.name);
      row.setAttribute('role', 'group');
      row.setAttribute('aria-label', name);
      row.classList.toggle('muted', voice.mute);
      row.append(el('span', 'rx-rack-name', name));
      const small = (label, on, words, edit) => {
        const button = el('button', 'rx-rack-small', label);
        Object.assign(button, { type: 'button', title: words, disabled: !!rack.why, onclick: () => write(edit()) });
        button.dataset.key = `${r}.${v}.${label}`;
        button.setAttribute('aria-label', words);
        button.setAttribute('aria-pressed', String(on));
        row.append(button);
      };
      small('M', voice.mute, `Mute ${name}`, () => muteEdit(rack, v));
      small('S', isSolo(rack, v), `Only ${name}`, () => soloEdit(rack, v));
      for (let s = 0; s < rack.width; s++) {
        const level = voice.steps[s], on = level !== '.', step = el('button', 'rx-step');
        step.type = 'button';
        step.disabled = !!rack.why;
        step.dataset.key = `${r}.${v}.${s}`;
        step.classList.toggle('group', Math.floor(s / rack.beat) % 2 === 1);
        step.classList.toggle('beat', s % rack.beat === 0 && s > 0);
        step.classList.toggle('soft', level === 'o' || /[1-5]/.test(level));
        step.setAttribute('aria-pressed', String(on));
        step.setAttribute('aria-label', rack.pattern ? `${name} step ${s + 1} of ${rack.pattern}` : `${name} step ${s + 1}`);
        step.onclick = () => write(stepEdit(rack, v, s));
        row.append(step);
      }
      rows.append(row);
    });
    rows.onkeydown = (event) => {
      const at = /^(\d+)\.(\d+)\.(\d+)$/.exec(event.target.dataset?.key ?? '');
      const move = { ArrowLeft: [0, -1], ArrowRight: [0, 1], ArrowUp: [-1, 0], ArrowDown: [1, 0] }[event.key];
      if (!at || !move || event.ctrlKey || event.metaKey || event.altKey) return;
      event.preventDefault();
      const key = `${r}.${Number(at[2]) + move[0]}.${Number(at[3]) + move[1]}`;
      [...rows.querySelectorAll('.rx-step')].find((e) => e.dataset.key === key)?.focus();
    };
    box.append(rows);
    return box;
  }

  // the lines of the drums blocks, with what the last click changed lit; a press goes to that place in the code
  function codeOf(song, racks) {
    const box = el('section', 'rx-rack-code');
    box.append(el('h3', '', 'Code of what you see'));
    for (const rack of racks.filter((r, i) => racks.findIndex((other) => other.line === r.line) === i)) {   // the lines of a beat once, however many patterns it has
      const lines = song.split('\n'), from = lines.slice(0, rack.line).reduce((n, l) => n + l.length + 1, 0);
      const part = lines.slice(rack.line, rack.endLine + 1).join('\n');
      const open = el('button', 'rx-rack-lines');
      open.type = 'button';
      open.title = 'Show these lines in Code';
      open.setAttribute('aria-label', `Show ${rack.name} in Code`);
      if (changed && changed.from >= from && changed.to <= from + part.length) {
        open.append(part.slice(0, changed.from - from), el('mark', '', part.slice(changed.from - from, changed.to - from)), part.slice(changed.to - from));
      } else open.textContent = part;
      open.onclick = () => { show('code', { keep: true }); host.editor()?.goto(rack.line + 1); };
      box.append(open);
    }
    return box;
  }

  function drawClips(song) {
    const clips = findClips(song), box = el('div', 'rx-song-none');
    if (!clips.length) { box.append(el('p', '', 'This song has no clip with notes yet. Write a midi-clip in Code, for example: notes 1:0:1:60:100 1:1:1:64:100')); panel.append(box); return; }
    box.append(el('p', '', 'Open the notes of a clip.'));
    for (const clip of clips) {
      const row = el('div', 'rx-clip-row'), open = el('button', '', clip.name);
      open.type = 'button';
      open.dataset.key = `clip.${clip.name}`;
      open.disabled = !clip.rollable && !clip.composed;
      open.onclick = () => host.openRoll(clip.name);
      row.append(open, el('span', 'lite-dim', open.disabled ? clip.why : `bar ${clip.at}${clip.bars ? `, ${clip.bars} ${clip.bars === 1 ? 'bar' : 'bars'}` : ''}`));
      box.append(row);
    }
    panel.append(box);
  }

  for (const tab of tabs) {
    tab.onclick = () => {
      show(tab.dataset.view, { keep: true });
      if (tab.dataset.view !== 'roll') return;
      const open = findClips(text()).filter((c) => c.rollable);
      if (open.length === 1) host.openRoll(open[0].name);   // one clip: there is nothing to choose
    };
    tab.onkeydown = (event) => {
      const step = { ArrowRight: 1, ArrowLeft: -1 }[event.key];
      if (!step) return;
      event.preventDefault();
      show(tabs[(tabs.indexOf(tab) + step + tabs.length) % tabs.length].dataset.view, { keep: true, focus: true });
    };
  }
  // AMPLE or Nectar, in the menu of the logo. Remix is a page of its own address, so it keeps its own choice: it cannot see the one of the Studio. The song is not touched
  const items = [...document.querySelectorAll('#rx-logo-menu [data-workflow]')];
  const mark = () => {
    for (const item of items) {
      const on = item.dataset.workflow === workflow();
      item.setAttribute('aria-checked', String(on));
      item.querySelector('.rx-mark').textContent = on ? '\u25CF' : '';
    }
  };
  for (const item of items) {
    item.addEventListener('click', () => {
      chooseWorkflow(item.dataset.workflow);
      try { localStorage.removeItem(VIEW_KEY); } catch { /* storage may be blocked */ }
      show(behaviour('remix.start') === 'rack' ? 'rack' : 'code');   // the first view of the workflow; a tab that is chosen after this is kept again
    });
  }
  onBehaviour(mark);
  mark();

  // Ctrl+Z in the rack is the Undo of the editor: the rack has no history of its own
  panel.addEventListener('keydown', (event) => {
    if ((event.ctrlKey || event.metaKey) && !event.shiftKey && !event.altKey && event.key.toLowerCase() === 'z') { event.preventDefault(); host.editor()?.undo(); changed = null; draw(true); }
  });
  return { sync, songChanged, showCode: () => { if (view !== 'code') { show('code'); } }, view: () => view };
}
