import { StreamLanguage, HighlightStyle, forceParsing, indentUnit, syntaxHighlighting, syntaxTreeAvailable } from '@codemirror/language';
import { tags, Tag } from '@lezer/highlight';
import { EditorState, Compartment, StateEffect, StateField } from '@codemirror/state';
import { defaultKeymap, history, historyKeymap, indentMore, indentWithTab, undo } from '@codemirror/commands';
import { highlightSelectionMatches, search, searchKeymap } from '@codemirror/search';
import { Decoration, EditorView, GutterMarker, WidgetType, gutter, keymap } from '@codemirror/view';
import { startState, tokenizeLine } from './ample-lexer.mjs';
import { KINDS } from './highlight-table.mjs';
import { blobFolds, blobFoldText } from '../lib/blob-fold.mjs';

// How a line is coloured is ample-lexer.mjs; the kinds of token, their colours and the words are spec/highlighting.json (docs/language/20-highlighting.md),
// one table for this editor, AMPLE Studio, VS Code, Visual Studio and the language server.
const ownTags = { 'ample-word': Tag.define() };
/** The tag of a kind of token: variableName.definition.function is a function name where it is declared. */
const tagOf = (name) => name.split('.').reduce((tag, part) => (tag ? tags[part](tag) : ownTags[part] || tags[part]), null);

const ampleMode = StreamLanguage.define({
  name: 'ample',
  tokenTable: ownTags,
  startState: () => ({ line: startState(), pieces: [], next: 0 }),
  copyState: (state) => ({ line: { ...state.line }, pieces: state.pieces, next: state.next }),
  // the lexer reads a whole line at its start; the pieces of it are handed out one by one
  token(stream, state) {
    if (stream.sol()) { state.pieces = tokenizeLine(stream.string, state.line); state.next = 0; }
    const piece = state.pieces[state.next];
    if (!piece || piece[0] > stream.pos) { stream.pos = piece ? piece[0] : stream.string.length; return null; }
    state.next++;
    stream.pos = piece[0] + piece[1];
    return KINDS[piece[2]].tag;
  },
});

const ampleColors = syntaxHighlighting(HighlightStyle.define(Object.values(KINDS).map(({ tag, ...look }) => (tag === 'ample-word'
  ? { tag: tagOf(tag), class: 'cm-ample-word' }   // it shimmers: web/styles/extra.css
  : { tag: tagOf(tag), ...look }))));

// The marks of the page (underlines of diagnostics and so on) are decorations of the editor: { from, to, cls } in offsets of the text. A layer of its own that is moved along with a script lagged behind the text while scrolling a phone.
const setMarks = StateEffect.define();
const marksField = StateField.define({
  create: () => Decoration.none,
  update(marks, tr) {
    marks = marks.map(tr.changes);
    for (const effect of tr.effects) if (effect.is(setMarks)) marks = Decoration.set(effect.value.filter((r) => r.to > r.from).map((r) => Decoration.mark({ class: r.cls, attributes: r.attrs }).range(r.from, r.to)), true);
    return marks;
  },
  provide: (field) => EditorView.decorations.from(field),
});

// The line numbers with the mark of a problem in front: ● error, ▲ warning, ℹ note, ✎ a line with notes that the roll can open. A column of its own that was moved along with a script lagged behind the text while scrolling a phone.
const setGutter = StateEffect.define();
const gutterField = StateField.define({
  create: () => ({ marks: {}, notes: [] }),
  update(value, tr) { for (const effect of tr.effects) if (effect.is(setGutter)) return effect.value; return value; },
});
class Label extends GutterMarker {
  constructor(text, kind) { super(); this.text = text; this.kind = kind; }
  eq(other) { return other.text === this.text && other.kind === this.kind; }
  toDOM() { const span = document.createElement('span'); span.className = 'ag-' + this.kind; span.textContent = this.text; return span; }
}
const GLYPH = { error: '● ', warning: '▲ ', info: 'ℹ ', note: '✎ ' };
const lineGutter = (mirror) => gutter({
  class: 'cm-ample-gutter',
  lineMarker(view, line) {
    const n = view.state.doc.lineAt(line.from).number, g = view.state.field(gutterField);
    const kind = g.notes.includes(n) ? 'note' : g.marks[n] || 'plain';
    return new Label((GLYPH[kind] || '  ') + n, kind);
  },
  lineMarkerChange: (update) => update.docChanged || update.transactions.some((tr) => tr.effects.some((effect) => effect.is(setGutter))),
  initialSpacer: () => new Label('  99999', 'plain'),
  domEventHandlers: { mousedown: (view, line) => { mirror.onGutterClick?.(view.state.doc.lineAt(line.from).number - 1); return false; } },
});

// The compact form of the same column (Remix on a phone): the number alone, right-aligned in a column as wide as the longest number (two digits at least),
// and the mark of a problem as a small dot in front of it (class ag-<kind>), so the number never moves.
class CompactLabel extends GutterMarker {
  constructor(number, kind) { super(); this.number = number; this.kind = kind; }
  eq(other) { return other.number === this.number && other.kind === this.kind; }
  toDOM() {
    const box = document.createElement('span');
    const dot = document.createElement('span');
    dot.className = `cm-ample-dot ag-${this.kind}`;
    const number = document.createElement('span');
    number.className = 'cm-ample-num';
    number.textContent = this.number;
    box.append(dot, number);
    return box;
  }
}
const digitsOf = (lines) => '9'.repeat(Math.max(2, String(lines).length));
const compactLineGutter = (mirror) => gutter({
  class: 'cm-ample-gutter cm-ample-gutter-compact',
  lineMarker(view, line) {
    const n = view.state.doc.lineAt(line.from).number, g = view.state.field(gutterField);
    return new CompactLabel(String(n), g.notes.includes(n) ? 'note' : g.marks[n] || 'plain');
  },
  lineMarkerChange: (update) => update.docChanged || update.transactions.some((tr) => tr.effects.some((effect) => effect.is(setGutter))),
  initialSpacer: (view) => new CompactLabel(digitsOf(view.state.doc.lines), 'plain'),
  updateSpacer: (spacer, update) => (spacer.number.length === digitsOf(update.state.doc.lines).length ? spacer : new CompactLabel(digitsOf(update.state.doc.lines), 'plain')),
  domEventHandlers: { mousedown: (view, line) => { mirror.onGutterClick?.(view.state.doc.lineAt(line.from).number - 1); return false; } },
});

// The note view of the page (web/app/note-view.js): hint chips after notes, folded notes lines and the action controls of a line. View only: the
// text is never changed by these; a click is handed to the page (mirror.onFoldClick, mirror.onLineControl).
const setNoteView = StateEffect.define();
class HintWidget extends WidgetType {
  constructor(text) { super(); this.text = text; }
  eq(other) { return other.text === this.text; }
  // the text is drawn by the style (::after), so it is not part of the text that is selected, copied or read as the line
  toDOM() { const span = document.createElement('span'); span.className = 'cm-ample-hint'; span.dataset.hint = this.text; return span; }
  ignoreEvent() { return false; }
}
class FoldWidget extends WidgetType {
  constructor(text, line, mirror) { super(); this.text = text; this.line = line; this.mirror = mirror; }
  eq(other) { return other.text === this.text && other.line === this.line; }
  toDOM() {
    const span = document.createElement('span');
    span.className = 'cm-ample-fold';
    span.textContent = this.text;
    span.title = 'Unfold line';
    span.setAttribute('role', 'button');
    span.onmousedown = (event) => { event.preventDefault(); this.mirror.onFoldClick?.(this.line); };
    return span;
  }
  ignoreEvent() { return true; }
}
const noteViewField = (mirror) => StateField.define({
  create: () => ({ decorations: Decoration.none, controls: {} }),
  update(value, tr) {
    let { decorations, controls } = value;
    decorations = decorations.map(tr.changes);
    for (const effect of tr.effects) {
      if (!effect.is(setNoteView)) continue;
      const length = tr.state.doc.length, ranges = [];
      for (const h of effect.value.hints || []) if (h.pos <= length) ranges.push(Decoration.widget({ widget: new HintWidget(h.text), side: 1 }).range(h.pos));
      for (const f of effect.value.folds || []) {
        if (f.to <= length && f.to > f.from) ranges.push(Decoration.replace({ widget: new FoldWidget(f.text, f.line, mirror) }).range(f.from, f.to));
      }
      decorations = Decoration.set(ranges, true);
      controls = effect.value.controls || {};
    }
    return { decorations, controls };
  },
  provide: (field) => EditorView.decorations.from(field, (value) => value.decorations),
});
// The content of a metadata blob (the state of a plugin) is hidden as one block: view only, a click shows it, a click on its header line hides it again.
const toggleBlob = StateEffect.define();
class BlobWidget extends WidgetType {
  constructor(text) { super(); this.text = text; }
  eq(other) { return other.text === this.text; }
  toDOM() {
    const span = document.createElement('span');
    span.className = 'cm-ample-fold';
    span.textContent = this.text;
    span.title = 'Show the content';
    span.setAttribute('role', 'button');
    return span;
  }
  ignoreEvent() { return false; }
}
const blobField = StateField.define({
  create: (state) => ({ open: new Set(), decorations: blobDecorations(state.doc.toString(), new Set()) }),
  update(value, tr) {
    let open = value.open;
    for (const effect of tr.effects) {
      if (!effect.is(toggleBlob)) continue;
      open = new Set(open);
      if (open.has(effect.value)) open.delete(effect.value); else open.add(effect.value);
    }
    if (!tr.docChanged && open === value.open) return value;
    return { open, decorations: blobDecorations(tr.state.doc.toString(), open) };
  },
  provide: (field) => EditorView.decorations.from(field, (value) => value.decorations),
});
function blobDecorations(text, open) {
  const ranges = [];
  for (const fold of blobFolds(text)) {
    if (open.has(fold.id)) continue;
    ranges.push(Decoration.replace({ widget: new BlobWidget(blobFoldText(fold.bytes)), block: true }).range(fold.from, fold.to));
  }
  return Decoration.set(ranges, true);
}
const blobClicks = EditorView.domEventHandlers({
  mousedown(event, view) {
    if (!event.target?.classList?.contains('cm-ample-fold') || event.target.textContent.indexOf('metadata blob') !== 0) return false;
    const at = view.posAtDOM(event.target);
    const fold = blobFolds(view.state.doc.toString()).find((f) => f.from <= at && at <= f.to);
    if (!fold) return false;
    event.preventDefault();
    view.dispatch({ effects: toggleBlob.of(fold.id) });
    return true;
  },
});
class Controls extends GutterMarker {
  constructor(items) { super(); this.items = items; }
  eq(other) { return JSON.stringify(other.items) === JSON.stringify(this.items); }
  toDOM() {
    const box = document.createElement('span');
    for (const item of this.items) {
      const b = document.createElement('span');
      b.className = 'cm-ample-control';
      b.dataset.kind = item.kind;
      b.textContent = item.glyph;
      b.title = item.tooltip;
      b.setAttribute('role', 'button');
      b.setAttribute('aria-label', item.tooltip);
      box.append(b);
    }
    return box;
  }
}
const controlGutter = (mirror, field) => gutter({
  class: 'cm-ample-actions',
  lineMarker(view, line) {
    const items = view.state.field(field).controls[view.state.doc.lineAt(line.from).number];
    return items?.length ? new Controls(items) : null;
  },
  lineMarkerChange: (update) => update.transactions.some((tr) => tr.effects.some((effect) => effect.is(setNoteView))),
  initialSpacer: () => new Controls([{ kind: 'x', glyph: '▸+', tooltip: '' }]),
  domEventHandlers: {
    mousedown: (view, line, event) => {
      const kind = event.target?.dataset?.kind;
      if (!kind) return false;
      event.preventDefault();
      mirror.onLineControl?.(view.state.doc.lineAt(line.from).number - 1, kind);
      return true;
    },
  },
});

export function createAmpleEditor(host, mirror, initialText) {
  const noteView = noteViewField(mirror);
  const quickActions = () => { if (!mirror.onQuickActions) return false; mirror.onQuickActions(); return true; };
  const editable = new Compartment(), wrapping = new Compartment(), numbers = new Compartment();
  let parseFrame = 0;
  const view = new EditorView({
    state: EditorState.create({ doc: initialText, extensions: [
      ampleMode, ampleColors, marksField, gutterField, numbers.of(lineGutter(mirror)), noteView, blobField, blobClicks, controlGutter(mirror, noteView), history(), indentUnit.of('  '), keymap.of([{ key: 'Alt-Enter', run: quickActions }, { key: 'Mod-.', run: quickActions }, indentWithTab, ...searchKeymap, ...defaultKeymap, ...historyKeymap]), search({ top: true }), highlightSelectionMatches(),
      EditorView.updateListener.of(({ docChanged, viewportChanged, selectionSet, geometryChanged, view: updatedView }) => {
        if (selectionSet) updatedView.dom.onselectionchange?.();
        if (docChanged || geometryChanged) mirror.onViewChange?.(docChanged);
        if ((!docChanged && !viewportChanged) || syntaxTreeAvailable(updatedView.state, updatedView.viewport.to)) return;
        if (parseFrame) cancelAnimationFrame(parseFrame);
        parseFrame = requestAnimationFrame(() => { parseFrame = 0; if (updatedView.dom.isConnected) forceParsing(updatedView, updatedView.viewport.to, 16); });
      }),
      editable.of(EditorView.editable.of(true)),
      wrapping.of([]),
      EditorView.theme({
        '&': { height: '100%', backgroundColor: 'transparent', color: 'var(--text)' },
        '.cm-scroller': { overflow: 'auto', fontFamily: 'ui-monospace, Consolas, monospace', fontSize: 'var(--se-font-size, 12px)', lineHeight: 'var(--se-line-height, 18px)', tabSize: '2' },
        '.cm-content': { padding: '6px 8px', caretColor: 'var(--text)' },
        '.cm-line': { padding: '0' },
        '.cm-gutters': { backgroundColor: 'transparent', color: 'var(--dim)', border: 'none' },   // the base theme of CodeMirror paints the gutter light grey
        '&.cm-focused': { outline: 'none' },
        // the note view: a hint chip after a note, the summary of a folded line, the controls of a line (padding keeps descenders inside)
        '.cm-ample-hint': {
          fontFamily: 'system-ui, sans-serif',
          fontSize: '0.85em',
          color: 'var(--dim)',
          backgroundColor: 'color-mix(in srgb,var(--acc) 12%,transparent)',
          borderRadius: '3px',
          padding: '0.05em 0.35em 0.12em',
          margin: '0 0.45em 0 0.3em',
        },
        '.cm-ample-hint::after': { content: 'attr(data-hint)' },
        '.cm-ample-fold': {
          fontFamily: 'system-ui, sans-serif',
          color: 'var(--dim)',
          border: '1px solid color-mix(in srgb,var(--acc) 40%,transparent)',
          borderRadius: '3px',
          padding: '0 0.4em 0.1em',
          cursor: 'pointer',
        },
        '.cm-ample-actions .cm-gutterElement': { padding: '0 2px', userSelect: 'none' },
        '.cm-ample-control': { cursor: 'pointer', display: 'inline-block', minWidth: '1.1em', textAlign: 'center', color: 'var(--dim)' },
        '.cm-ample-control:hover': { color: 'var(--text)', backgroundColor: 'color-mix(in srgb,var(--acc) 25%,transparent)', borderRadius: '3px' },
        // Ctrl+F: the search panel of CodeMirror in the colours of the app
        '.cm-panels': { backgroundColor: 'var(--panel, var(--bg))', color: 'var(--text)', borderColor: 'var(--border, var(--dim))' },
        '.cm-panel.cm-search': { padding: '4px 6px', fontSize: '12px', fontFamily: 'system-ui, sans-serif' },
        '.cm-panel.cm-search input, .cm-panel.cm-search button': { fontSize: '12px', fontFamily: 'inherit', color: 'var(--text)', backgroundColor: 'transparent', border: '1px solid var(--border, var(--dim))', borderRadius: '3px', padding: '1px 5px', margin: '1px 3px 1px 0' },
        '.cm-panel.cm-search button': { cursor: 'pointer', backgroundImage: 'none' },
        '.cm-panel.cm-search button:hover': { backgroundColor: 'color-mix(in srgb,var(--acc) 25%,transparent)' },
        '.cm-panel.cm-search label': { fontSize: '11px', color: 'var(--dim)', marginRight: '6px' },
        '.cm-panel.cm-search [name=close]': { color: 'var(--dim)', border: 'none' },
        '.cm-searchMatch': { backgroundColor: 'color-mix(in srgb,var(--acc) 30%,transparent)', outline: '1px solid color-mix(in srgb,var(--acc) 60%,transparent)' },
        '.cm-searchMatch.cm-searchMatch-selected': { backgroundColor: 'color-mix(in srgb,var(--acc) 65%,transparent)' },
        '.cm-selectionMatch': { backgroundColor: 'color-mix(in srgb,var(--acc) 18%,transparent)' },
        '.cm-selectionBackground, &.cm-focused .cm-selectionBackground': { backgroundColor: 'color-mix(in srgb,var(--acc) 35%,transparent)' },
      }),
    ] }), parent: host,
  });

  const cmDom = view.dom, scroller = view.scrollDOM;
  let clickHandler = null;
  const props = {
    value: { get: () => view.state.doc.toString(), set: (value) => view.dispatch({ changes: { from: 0, to: view.state.doc.length, insert: String(value) } }) },
    selectionStart: { get: () => view.state.selection.main.from }, selectionEnd: { get: () => view.state.selection.main.to },
    scrollTop: { get: () => scroller.scrollTop, set: (value) => { scroller.scrollTop = value; } },
    scrollLeft: { get: () => scroller.scrollLeft, set: (value) => { scroller.scrollLeft = value; } },
    clientHeight: { get: () => scroller.clientHeight },
    readOnly: { get: () => !view.state.facet(EditorView.editable), set: (value) => view.dispatch({ effects: editable.reconfigure(EditorView.editable.of(!value)) }) },
    style: { get: () => view.contentDOM.style },
    oninput: { get: () => cmDom.oninput, set: (value) => { cmDom.oninput = value; } },
    onselectionchange: { get: () => cmDom.onselectionchange, set: (value) => { cmDom.onselectionchange = value; } },
    onkeydown: { get: () => cmDom.onkeydown, set: (value) => { cmDom.onkeydown = value; } },
    onclick: { get: () => clickHandler, set: (value) => { if (clickHandler) cmDom.removeEventListener('click', clickHandler, true); clickHandler = value; if (clickHandler) cmDom.addEventListener('click', clickHandler, true); } },
    onmousemove: { get: () => cmDom.onmousemove, set: (value) => { cmDom.onmousemove = value; } },
    onmouseleave: { get: () => cmDom.onmouseleave, set: (value) => { cmDom.onmouseleave = value; } },
    onblur: { get: () => view.contentDOM.onblur, set: (value) => { view.contentDOM.onblur = value; } },
    onscroll: { get: () => scroller.onscroll, set: (value) => { scroller.onscroll = value; } },
    ondragover: { get: () => cmDom.ondragover, set: (value) => { cmDom.ondragover = value; } },
    ondragenter: { get: () => cmDom.ondragenter, set: (value) => { cmDom.ondragenter = value; } },
    ondragleave: { get: () => cmDom.ondragleave, set: (value) => { cmDom.ondragleave = value; } },
    ondrop: { get: () => cmDom.ondrop, set: (value) => { cmDom.ondrop = value; } },
  };
  Object.defineProperties(mirror, props);
  mirror.focus = () => view.focus();
  // long lines wrap at the edge of the editor (the Remix "Wrap lines" choice); off is the default
  // the Tab key and Undo, for the key row of a phone (web/remix/remix-compact.js)
  mirror.indent = () => indentMore(view);
  mirror.undo = () => undo(view);
  mirror.setWrap = (on) => view.dispatch({ effects: wrapping.reconfigure(on ? EditorView.lineWrapping : []) });
  // the compact line number column of Remix on a phone, or the usual one (the default)
  mirror.setCompactGutter = (on) => view.dispatch({ effects: numbers.reconfigure(on ? compactLineGutter(mirror) : lineGutter(mirror)) });
  mirror.setMarks = (ranges) => { const length = view.state.doc.length; view.dispatch({ effects: setMarks.of(ranges.map((r) => ({ ...r, from: Math.max(0, Math.min(r.from, length)), to: Math.max(0, Math.min(r.to, length)) }))) }); };
  mirror.addEventListener = (type, listener, options) => (type === 'blur' ? view.contentDOM : cmDom).addEventListener(type, listener, options);
  // the place of the text: the box of the editor without its gutter (the page works out columns from the left edge of the text)
  mirror.getBoundingClientRect = () => { const r = scroller.getBoundingClientRect(), w = view.dom.querySelector('.cm-gutters')?.offsetWidth || 0; return new DOMRect(r.left + w, r.top, Math.max(0, r.width - w), r.height); };
  mirror.setGutter = (value) => view.dispatch({ effects: setGutter.of(value) });
  // { hints: [{ pos, text }], folds: [{ from, to, text, line }], controls: { [line number]: [{ kind, glyph, tooltip }] } }
  mirror.setNoteView = (value) => view.dispatch({ effects: setNoteView.of(value) });
  mirror.coordsAt = (pos) => view.coordsAtPos(pos);
  mirror.posAt = (x, y) => view.posAtCoords({ x, y });
  // how many characters fit across the text (a notes line longer than this is folded when the page asks for it)
  mirror.columns = () => {
    const gutters = view.dom.querySelector('.cm-gutters')?.offsetWidth || 0;
    const columns = Math.floor((view.scrollDOM.clientWidth - gutters - 16) / Math.max(1, view.defaultCharacterWidth));
    return columns > 0 ? columns : Infinity;   // not laid out yet: nothing is wider than the editor
  };
  // a size change that CodeMirror does not see as an update (the editor put in the page, a panel resized) also redraws the note view
  if (typeof ResizeObserver === 'function') new ResizeObserver(() => mirror.onViewChange?.(false)).observe(view.scrollDOM);
  mirror.lineBox = (line) => {
    const l = view.state.doc.line(Math.min(line + 1, view.state.doc.lines));
    return view.coordsAtPos(Math.min(Math.max(view.state.selection.main.head, l.from), l.to)) || view.coordsAtPos(l.from);
  };
  // as a textarea: a position past the end is the end (a caller that worked out an offset in a text the editor no longer holds, or before the song is
  // in it, got "Selection points outside of document" from CodeMirror, #2796)
  mirror.setSelectionRange = (from, to = from) => {
    const length = view.state.doc.length, at = (value) => Math.max(0, Math.min(length, Math.trunc(Number(value) || 0)));
    view.dispatch({ selection: { anchor: at(from), head: at(to) } });
  };
  mirror.select = () => mirror.setSelectionRange(0, view.state.doc.length);
  mirror.setRangeText = (text, from, to, mode = 'preserve') => {
    const selection = mode === 'end' ? { anchor: from + text.length } : undefined;
    view.dispatch({ changes: { from, to, insert: text }, selection, userEvent: 'input' });
  };
  mirror.removeEventListener = (type, listener, options) => (type === 'blur' ? view.contentDOM : cmDom).removeEventListener(type, listener, options);
  mirror.dispatchEvent = cmDom.dispatchEvent.bind(cmDom);
  return { view, destroy: () => { if (parseFrame) cancelAnimationFrame(parseFrame); view.destroy(); } };
}

export function createAmplePreview(host, text) {
  const mirror = {};
  const editor = createAmpleEditor(host, mirror, text);
  mirror.readOnly = true;
  editor.view.dispatch({ selection: { anchor: 0, head: editor.view.state.doc.length } });
  editor.view.contentDOM.tabIndex = -1;
  editor.view.contentDOM.setAttribute('aria-label', 'Selected source lines');
  editor.view.contentDOM.setAttribute('aria-readonly', 'true');
  return editor;
}
