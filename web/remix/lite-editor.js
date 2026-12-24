// The editor of Remix: the CodeMirror editor of AMPLE (the same bundle as Studio: highlighting, gutter marks, underlines) with three things the Studio source view does with its store and
// that are written here without it: diagnostics as underlines and gutter marks, a completion list, and a hover tooltip. The answers come from outside (the language server for songs,
// the component checks for component files): this module only asks through the callbacks it is given.

let bundle = null;
const loadBundle = () => bundle ??= import('/vendor/codemirror-ample.js');

const WORD = /[A-Za-z0-9_.\-#]/;
const SNIPPET = /\$\{\d+:([^}]*)\}|\$\{\d+\}|\$\d+/g;

/** Takes the markers of a snippet out ("${1:name}" is "name"), so a completion with a template becomes plain text. */
export const plain = (snippet) => snippet.replace(/\\([$}\\])/g, '$1').replace(SNIPPET, (_, text) => text ?? '');

/** The editor at the position of a text offset. */
const position = (view, offset) => { const line = view.state.doc.lineAt(offset); return { line: line.number - 1, character: offset - line.from }; };
const offsetAt = (view, { line, character }) => { const l = view.state.doc.line(Math.min(Math.max(1, line + 1), view.state.doc.lines)); return Math.min(l.from + character, l.to); };

/**
 * Makes an editor in `host`.
 * Callbacks: onChange(text), complete({line, character}, text) -> [{label, detail, insert?, replace?}], files() -> [{ path }] (the files of the project,
 * offered after `file`), hover({line, character}) -> markdown|null, definition({line, character}) -> {path?, line, character}|null, openAt(target).
 */
import { installKeyboardGuard, installTouchMenu } from '../app/editor-touch-menu.js';
import { attachNoteView, placeQuickList, showQuickList } from '../app/note-view.js';
import { diagnosticsAt, tipClass, tipText } from './lite-diagnostic-tip.mjs';
import { blockCard } from './lite-block-tip.mjs';
import { fileChoices, fileValueContext } from './lite-missing-files.mjs';
import { detailsView, hoverDetailsDelay, placePopup, stopValuePlay } from '../app/value-details.js';

export async function createLiteEditor(host, { isCurrent = () => true, text = '', readOnly = false, onChange = () => {}, complete = null, hover = null, definition = null, files = () => [], onOpenTarget = () => {}, audition = null, codeActions = null } = {}) {
  const { createAmpleEditor } = await loadBundle();
  if (!isCurrent()) return null;   // the page asked for another file meanwhile: this host belongs to that one now
  host.textContent = '';
  const mirror = {};
  const editor = createAmpleEditor(host, mirror, text);
  const view = editor.view;
  if (readOnly) mirror.readOnly = true;
  let lastDoc = view.state.doc;
  let popup = null;
  let tip = null;
  let completionTimer = 0;
  let hoverTimer = 0;
  let overTip = false, pinned = false;   // the pointer is on a tip that has a button / a tip that was opened on a problem stays until the next click or Escape
  let diagnostics = [];   // what setDiagnostics marked: the tip over a mark says what it is
  let diagMarks = [], playMarks = [];   // the marks of the problems and of the sound that plays (Live Preview); both are drawn together

  // a change of the text from any cause (typing, paste, undo, drop) is seen by comparing the document, so nothing depends on which event the browser sends
  const noticeChange = () => {
    if (view.state.doc === lastDoc) return false;
    lastDoc = view.state.doc;
    onChange(view.state.doc.toString());
    return true;
  };
  const watch = setInterval(() => { if (noticeChange()) scheduleCompletion(false); }, 160);

  const closePopup = () => { popup?.remove(); popup = null; };
  let tipKey = '', detailsTimer = 0, closeTimer = 0, tipToken = null, pointer = null;
  const hideTip = () => { clearTimeout(detailsTimer); clearTimeout(closeTimer); stopValuePlay(); tip?.remove(); tip = null; overTip = false; tipKey = ''; };
  const onToken = () => !!tipToken && !!pointer && pointer.x >= tipToken.left - 2 && pointer.x <= tipToken.right + 2 && pointer.y >= tipToken.top
    && pointer.y <= tipToken.bottom;
  // off the token (not into the tip): it closes after a short grace; back on the token or into the tip keeps it
  const hideTipSoon = () => {
    if (!tip || pinned) return;
    clearTimeout(closeTimer);
    closeTimer = setTimeout(() => { if (!overTip && !pinned && !onToken()) hideTip(); }, 250);
  };
  // the word at an offset and its line as boxes in the window (the tip never covers them: tip-place.mjs)
  function anchorAt(offset) {
    const word = view.state.wordAt(offset) ?? { from: offset, to: Math.min(view.state.doc.length, offset + 1) };
    const a = view.coordsAtPos(word.from, 1), b = view.coordsAtPos(word.to, -1) ?? a;
    if (!a) return null;
    const token = { left: a.left, right: Math.max(a.left + 1, b.right), top: a.top, bottom: a.bottom };
    return { key: `${word.from}:${word.to}`, anchor: { line: { top: a.top, bottom: a.bottom }, token } };
  }

  function place(element, coords) {
    const box = host.getBoundingClientRect();
    element.style.left = `${Math.max(4, Math.min(coords.left - box.left, box.width - 280))}px`;
    element.style.top = `${coords.bottom - box.top + 4}px`;
  }

  /** The word before the caret (what a chosen completion replaces) and where it starts. */
  function wordBefore() {
    const head = view.state.selection.main.head;
    const line = view.state.doc.lineAt(head);
    let from = head;
    while (from > line.from && WORD.test(line.text[from - line.from - 1])) from--;
    return { from, to: head, prefix: view.state.doc.sliceString(from, head) };
  }

  /** The value of a `file` line at the caret (see fileValueContext), with the offset where it starts, or null. */
  function fileContext() {
    const head = view.state.selection.main.head, line = view.state.doc.lineAt(head);
    const ctx = fileValueContext(line.text.slice(0, head - line.from), line.text.slice(head - line.from));
    return ctx ? { ...ctx, from: line.from + ctx.from } : null;
  }

  async function showCompletion(manual) {
    if (!complete) return;
    const file = fileContext();
    let { from, prefix } = file ?? wordBefore(), to = 0;
    if (!manual && !file && prefix.length < 1) { closePopup(); return; }
    const head = view.state.selection.main.head;
    // after `file` the project's files are offered (a path is not a word: the language server does not know the files of the project)
    const items = file ? fileChoices(files().map((f) => f.path), prefix) : ((await complete(position(view, head), view.state.doc.toString())) ?? []);
    if (!file && items[0]?.replace && view.state.selection.main.head === head) {
      const start = view.state.doc.lineAt(head).from;
      ({ from, to } = { from: start + items[0].replace.from, to: start + items[0].replace.to });
      prefix = view.state.sliceDoc(from, head);
    }
    const lower = prefix.toLowerCase();
    const shown = items.filter((i) => i.label.toLowerCase().includes(lower)).sort((a, b) => Number(b.label.toLowerCase().startsWith(lower)) - Number(a.label.toLowerCase().startsWith(lower))).slice(0, 40);
    if (view.state.selection.main.head !== head || shown.length === 0 || (shown.length === 1 && shown[0].label === prefix)) { closePopup(); return; }
    closePopup();
    popup = document.createElement('div');
    popup.className = 'lite-complete';
    popup.setAttribute('role', 'listbox');
    let active = 0;
    const hadFocus = view.hasFocus;   // opened by the button without the keyboard: choosing must not bring it up either
    const rows = shown.map((item, index) => {
      const row = document.createElement('div');
      row.className = 'lite-complete-row';
      row.setAttribute('role', 'option');
      const label = document.createElement('span');
      label.textContent = item.label;
      const detail = document.createElement('small');
      detail.textContent = item.detail ?? '';
      row.append(label, detail);
      row.onmousedown = (event) => { event.preventDefault(); choose(index); };
      popup.append(row);
      return row;
    });
    const paint = () => rows.forEach((row, index) => { row.classList.toggle('on', index === active); row.setAttribute('aria-selected', String(index === active)); if (index === active) row.scrollIntoView({ block: 'nearest' }); });
    const choose = (index) => {
      const item = shown[index];
      // a file goes in quotes: the opening one when it is not typed yet, the closing one when it is not there
      const insert = file ? (file.open ? item.label + (file.closed ? '' : '"') : `"${item.label}"`) : plain(item.insert ?? item.label);
      view.dispatch({ changes: { from, to: Math.max(to, view.state.selection.main.head), insert }, selection: { anchor: from + insert.length }, userEvent: 'input.complete' });
      closePopup();
      if (hadFocus) view.focus();
    };
    popup.choose = (key) => {
      // the list closes a moment after the text went on (the watch above): until then it takes no key for a word that is left behind
      const now = view.state.selection.main.head;
      if (now < head || [...view.state.doc.sliceString(head, now)].some((c) => !WORD.test(c))) { closePopup(); return false; }
      if (key === 'ArrowDown') { active = (active + 1) % rows.length; paint(); return true; }
      if (key === 'ArrowUp') { active = (active + rows.length - 1) % rows.length; paint(); return true; }
      if (key === 'Enter' || key === 'Tab') { choose(active); return true; }
      if (key === 'Escape') { closePopup(); return true; }
      return false;
    };
    host.append(popup);
    paint();
    place(popup, view.coordsAtPos(view.state.selection.main.head) ?? host.getBoundingClientRect());
  }

  function scheduleCompletion(manual) {
    clearTimeout(completionTimer);
    if (!complete || readOnly) return;
    if (manual) noticeChange();   // the change just before it is seen now, or the watch sees it after the list opened and closes the list
    const head = view.state.selection.main.head;
    const before = head > 0 ? view.state.doc.sliceString(head - 1, head) : '';
    if (!manual && !WORD.test(before) && !fileContext()) { closePopup(); return; }
    completionTimer = setTimeout(() => showCompletion(manual).catch(closePopup), manual ? 0 : 140);
  }

  view.contentDOM.addEventListener('keydown', (event) => {
    if (event.key === ' ' && (event.ctrlKey || event.metaKey)) { event.preventDefault(); scheduleCompletion(true); return; }
    if (popup && popup.choose(event.key)) { event.preventDefault(); event.stopPropagation(); }
  }, true);
  view.contentDOM.addEventListener('blur', () => setTimeout(closePopup, 120));
  // the same as Ctrl+Space, for a screen without a keyboard: a button (no text) in the corner of the editor
  const suggest = document.createElement('button');
  suggest.type = 'button';
  suggest.className = 'lite-suggest';
  suggest.title = 'Suggestions (Ctrl+Space)';
  suggest.setAttribute('aria-label', 'Show suggestions');
  suggest.innerHTML = '<svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 6h16M4 12h10M4 18h13"/><path d="M19 11v6m-3-3h6" opacity="0"/></svg>';
  suggest.addEventListener('pointerdown', (event) => event.preventDefault());   // the editor keeps its focus and caret
  suggest.addEventListener('click', () => scheduleCompletion(true));   // no focus: on a phone that would bring the keyboard up
  suggest.hidden = readOnly;
  host.append(suggest);
  // a long press on a touch screen opens a menu with copy, cut, paste and select all (the editor draws its own selection, so the browser has no menu for it)
  installTouchMenu(view);
  // and selecting text on a touch screen brings no keyboard and closes the suggestions
  const guard = installKeyboardGuard(view, closePopup);
  // notes: hints, folds, the controls in the gutter and the quick actions (Alt+Enter, Ctrl+.); the text changes are code actions of the language server
  const applyAction = (action) => {
    const edits = Object.values(action.edit?.changes ?? {}).flat();
    const changes = edits.map((e) => ({ from: offsetAt(view, e.range.start), to: offsetAt(view, e.range.end), insert: e.newText }));
    view.dispatch({ changes, userEvent: 'input.action', scrollIntoView: true });
    view.focus();
  };
  const noteView = attachNoteView(mirror, {
    text: () => view.state.doc.toString(),
    codeActions: (line, character) => (codeActions ? codeActions({ line, character }, view.state.doc.toString()) : Promise.resolve([])),
    apply: applyAction,
    readOnly: () => readOnly,
  });

  /** The quick fix of a diagnostic, applied to the text as one change: the marked stretch is replaced by `fix.text`. */
  function applyFix(d) {
    const from = offsetAt(view, { line: d.line - 1, character: d.col - 1 }), to = offsetAt(view, { line: d.line - 1, character: (d.endCol || d.col) - 1 });
    view.dispatch({ changes: { from, to, insert: d.fix.text }, userEvent: 'input.fix', scrollIntoView: true });
    hideTip(); closeFixMenu();
    view.focus();
  }

  /**
   * The tip of a token (anchor: its line and its box in the window): what is wrong, the help of the language server, a button for each quick fix, and the
   * details of a value (title, rows, Play and Loop) after the delay of the setting. It stays while the pointer is on the token or inside it.
   */
  function showTip(place, hits, markdown, detail = null, block = null) {
    hideTip();
    if (!markdown && !hits.length) return;
    tip = document.createElement('div');
    tip.className = tipClass(hits);
    // a block type is a card (lite-block-tip.mjs): the head first, the parameters once the pointer stays; a problem keeps the plain text
    const card = hits.length ? null : blockCard(block);
    const body = card ? cardHead(card) : document.createElement('div');
    if (!card) body.textContent = tipText(hits, markdown);
    tip.append(body);
    const fixes = hits.filter((d) => d.fix);
    for (const d of fixes) {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'lite-tip-fix';
      button.textContent = d.fix.label;
      button.onmousedown = (event) => event.preventDefault();   // the caret stays where it is
      button.onclick = () => applyFix(d);
      tip.append(button);
    }

    if (card) tip.classList.add('lite-tip-card');
    let grow = card ? () => {
      clearTimeout(detailsTimer);
      if (!grow || !tip) return;
      grow = null;
      tip.append(...cardMore(card));
      tip.classList.add('lite-tip-grown');
      placePopup(tip, place.anchor);
    } : detail?.title ? () => {
      clearTimeout(detailsTimer);
      if (!grow || !tip) return;
      const grown = detailsView(detail, audition);
      grow = null;
      body.replaceWith(grown);
      tip.classList.add('lite-tip-grown');
      placePopup(tip, place.anchor);
    } : null;
    tip.classList.add('lite-tip-live');
    tip.onmouseenter = () => { overTip = true; clearTimeout(closeTimer); grow?.(); };
    tip.onmouseleave = () => { overTip = false; hideTipSoon(); };
    tip.style.position = 'fixed';
    host.append(tip);
    tipKey = place.key;
    tipToken = place.anchor.token;
    placePopup(tip, place.anchor);
    if (grow) { const delay = hoverDetailsDelay(); if (delay <= 0) grow(); else detailsTimer = setTimeout(() => grow?.(), delay * 1000); }
  }

  /** The menu of the right mouse button over a marked place that has a quick fix: one entry for each fix. A place without a fix keeps the menu of the browser. */
  let fixMenu = null;
  const closeFixMenu = () => { fixMenu?.remove(); fixMenu = null; };
  view.dom.addEventListener('contextmenu', async (event) => {
    const offset = view.posAtCoords({ x: event.clientX, y: event.clientY });
    if (offset === null) return;
    event.preventDefault();
    closeFixMenu(); hideTip();
    const at = position(view, offset);
    const fixes = readOnly ? [] : diagnosticsAt(diagnostics, at).filter((d) => d.fix).map((d) => ({ label: d.fix.label, run: () => applyFix(d) }));
    const quick = await noteView.quickItems(at.line, at.character);
    const seen = new Set(fixes.map((x) => x.label));
    const items = [...fixes, ...quick.filter((x) => !seen.has(x.label))];
    const { from, to } = view.state.selection.main;
    const selected = view.state.sliceDoc(from, to);
    const clipboard = [
      { label: 'Cut', run: async () => { await navigator.clipboard.writeText(selected); view.dispatch({ changes: { from, to, insert: '' } }); }, off: readOnly || !selected },
      { label: 'Copy', run: () => navigator.clipboard.writeText(selected), off: !selected },
      { label: 'Paste', run: async () => { view.dispatch({ changes: { from, to, insert: await navigator.clipboard.readText() } }); }, off: readOnly },
    ].filter((x) => !x.off);
    const row = view.coordsAtPos(view.lineBlockAt(offset).from);   // the list opens under the line, never over it
    const box = { top: row ? row.top : event.clientY, bottom: row ? row.bottom : event.clientY, left: event.clientX, right: event.clientX };
    fixMenu = showQuickList([...items, ...clipboard], box, () => view.focus());
    fixMenu.classList.add('lite-fixmenu');
    const head = document.createElement('div');
    head.className = 'qa-empty';
    head.textContent = items.length ? 'Quick actions' : 'No quick actions';
    fixMenu.prepend(head);
    if (clipboard.length && items.length) fixMenu.children[items.length].after(document.createElement('hr'));
    placeQuickList(fixMenu, box);   // taller now: placed again, so it never lies over the line
  });
  view.dom.addEventListener('keydown', (event) => { if (event.key === 'Escape') { closeFixMenu(); pinned = false; hideTip(); } });
  // a click or a key in the text lets go of a tip that was opened on a problem
  view.dom.addEventListener('pointerdown', () => { if (pinned) { pinned = false; hideTip(); } });

  view.dom.addEventListener('mousemove', (event) => {
    clearTimeout(hoverTimer);
    if (pinned) return;
    const { clientX: x, clientY: y } = event;
    pointer = { x, y };
    if (tip && onToken()) { clearTimeout(closeTimer); return; }   // still on the token: the tip stays as it is
    hideTipSoon();
    hoverTimer = setTimeout(async () => {
      const offset = view.posAtCoords({ x, y });
      if (offset === null) return;
      const place = anchorAt(offset);
      if (!place || (tip && place.key === tipKey)) return;
      const at = position(view, offset);
      const hits = diagnosticsAt(diagnostics, at);   // a marked place says what is wrong, before the help of the language server
      const answer = hover ? await hover(at).catch(() => null) : null;
      if (overTip || pinned) return;
      const markdown = typeof answer === 'string' ? answer : answer?.text ?? null;
      if (markdown || hits.length) showTip(place, hits, markdown, typeof answer === 'string' ? null : answer?.ample ?? null, answer?.block ?? null);
    }, 380);
  });
  view.dom.addEventListener('mouseleave', () => { clearTimeout(hoverTimer); pointer = null; hideTipSoon(); });
  view.dom.addEventListener('click', async (event) => {
    if (!(event.ctrlKey || event.metaKey) || !definition) return;
    const offset = view.posAtCoords({ x: event.clientX, y: event.clientY });
    if (offset === null) return;
    const target = await definition(position(view, offset)).catch(() => null);
    if (target) { event.preventDefault(); onOpenTarget(target); }
  }, true);

  return {
    getText: () => view.state.doc.toString(),
    focus: () => view.focus(),
    /** Long lines wrap at the edge of the editor, or run on (the "Wrap lines" choice). */
    setWrap: (on) => mirror.setWrap?.(!!on),
    /** The compact line number column of a phone (numbers right-aligned, a dot for a problem), or the usual one. */
    setCompactGutter: (on) => mirror.setCompactGutter?.(!!on),
    /** What the Tab key does: the line (or the selected lines) one step further in. */
    indent: () => mirror.indent?.(),
    undo: () => mirror.undo?.(),
    /** Types a pair like { } or "" over the selection, the caret between the two. */
    insertPair(open, close) {
      const { from, to } = view.state.selection.main;
      view.dispatch({ changes: { from, to, insert: open + close }, selection: { anchor: from + open.length }, userEvent: 'input.type', scrollIntoView: true });
    },
    /** Scrolls the text so the caret line ends above the given height on the screen (the key row over the keyboard). */
    revealCaret(bottom) {
      const box = view.coordsAtPos(view.state.selection.main.head);
      if (box && box.bottom > bottom - 8) view.scrollDOM.scrollTop += box.bottom - bottom + 8 + 4;
    },
    /** Opens the list of suggestions at the caret (the button, and Ctrl+Space). */
    complete: () => scheduleCompletion(true),
    /** Underlines and gutter marks for a list of {line (1-based), col (1-based), endCol, severity}. */
    setDiagnostics(list) {
      diagnostics = list;
      const doc = view.state.doc;
      const marks = [];
      const gutter = {};
      for (const d of list) {
        const n = Math.min(Math.max(1, d.line || 1), doc.lines);
        const line = doc.line(n);
        const from = Math.min(line.from + Math.max(0, (d.col || 1) - 1), line.to);
        const to = Math.max(from + 1, Math.min(line.from + Math.max(1, (d.endCol || d.col || 1) - 1), line.to));
        marks.push({ from, to, cls: `lite-diag-${d.severity}` });
        if (gutter[n] !== 'error') gutter[n] = d.severity;
      }
      diagMarks = marks;
      mirror.setMarks(diagMarks.concat(playMarks));
      mirror.setGutter({ marks: gutter, notes: [] });
    },
    /** The marks of Live Preview (offsets { from, to, cls }): what plays now. They stay with the problem marks. */
    setPlayMarks(marks) {
      playMarks = marks;
      mirror.setMarks(diagMarks.concat(playMarks));
    },
    /** Puts a problem in focus: the caret goes to it and its tip opens (with the quick fix, when there is one) and stays until the next click or Escape. */
    showProblem(d) {
      this.goto(d.line, d.col);
      const at = { line: d.line - 1, character: Math.max(0, (d.col || 1) - 1) };
      const here = diagnosticsAt(diagnostics, at);
      const hits = here.length ? here : [d];
      const place = anchorAt(offsetAt(view, at));
      if (!place) return;
      pinned = true; overTip = false;
      showTip(place, hits, null);
    },
    /** Puts the caret at a place and shows it (1-based line, 1-based column). */
    goto(line, col = 1) {
      const offset = offsetAt(view, { line: line - 1, character: Math.max(0, col - 1) });
      view.dispatch({ selection: { anchor: offset }, scrollIntoView: true });
      view.focus();
    },
    /** Replaces a stretch of the text (offsets) and keeps the change in the undo history of the editor. */
    replaceRange(from, to, insert) { view.dispatch({ changes: { from, to, insert }, userEvent: 'input.replace' }); },
    gotoPosition(target) { this.goto((target.line ?? 0) + 1, (target.character ?? 0) + 1); },
    /** The note view: hints on or off, the settings. */
    noteView,
    destroy() { guard(); clearInterval(watch); clearTimeout(completionTimer); clearTimeout(hoverTimer); closePopup(); hideTip(); editor.destroy(); },
  };
}

const cardEl = (tag, className, text) => { const e = document.createElement(tag); if (className) e.className = className; if (text != null) e.textContent = text; return e; };

/** The head of the card of a block type: title, type and version, the category as a badge, the first sentence, and the inputs and outputs as chips. */
function cardHead(card) {
  const head = cardEl('div', 'lbt-head');
  const top = cardEl('div', 'lbt-top');
  top.append(cardEl('span', 'lbt-title', card.title), cardEl('span', 'lbt-id', `${card.type} ${card.version}`.trim()));
  if (card.badge) top.append(cardEl('span', 'lbt-badge', card.badge));
  head.append(top);
  if (card.summary) head.append(cardEl('p', 'lbt-summary', card.summary));
  const rows = cardEl('div', 'lbt-rows');
  for (const [label, ports] of [['In', card.ins], ['Out', card.outs]]) {
    if (!ports.length) continue;
    const chips = cardEl('span', 'lbt-chips');
    for (const p of ports) chips.append(cardEl('span', `lbt-chip lbt-${/^[a-z]+$/.test(p.type) ? p.type : 'other'}`, p.label));
    rows.append(cardEl('span', 'lbt-label', label), chips);
  }
  if (rows.childElementCount) head.append(rows);
  return head;
}

/** What the card adds when it grows: the parameters with their defaults (the ones the block writes marked), and the rest of the description. */
function cardMore(card) {
  const out = [];
  if (card.params.length) {
    const grid = cardEl('div', 'lbt-params');
    const addRows = (list) => {
      for (const p of list) {
        const row = cardEl('div', p.set ? 'lbt-param lbt-set' : 'lbt-param');
        const whole = p.full.length > p.value.length ? `${p.full.slice(0, 300)}${p.full.length > 300 ? '…' : ''}\n` : '';
        row.title = whole + (p.set ? `Written in this block (default ${p.fallback})` : 'Default');
        row.append(cardEl('span', 'lbt-pname', p.name), cardEl('span', 'lbt-pvalue', p.value));
        grid.append(row);
      }
    };
    addRows(card.params.slice(0, card.params.length - card.more));
    out.push(grid);
    if (card.more) {
      const more = cardEl('button', 'lbt-more', `+ ${card.more} more`);
      more.type = 'button';
      more.onmousedown = (event) => event.preventDefault();   // the caret stays where it is
      more.onclick = () => { addRows(card.params.slice(card.params.length - card.more)); more.remove(); };
      out.push(more);
    }
  }
  if (card.rest) out.push(cardEl('p', 'lbt-rest', card.rest));
  return out;
}
