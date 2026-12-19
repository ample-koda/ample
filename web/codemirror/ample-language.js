import { StreamLanguage, HighlightStyle, forceParsing, indentUnit, syntaxHighlighting, syntaxTreeAvailable } from '@codemirror/language';
import { tags, Tag } from '@lezer/highlight';
import { EditorState, Compartment, StateEffect, StateField } from '@codemirror/state';
import { defaultKeymap, history, historyKeymap, indentMore, indentWithTab, undo } from '@codemirror/commands';
import { highlightSelectionMatches, search, searchKeymap } from '@codemirror/search';
import { Decoration, EditorView, GutterMarker, WidgetType, gutter, keymap } from '@codemirror/view';
import tokens from '../../spec/tokens.json';
import { NOTE_SIGNATURES, NOTE_TYPES } from '../lib/note-catalog.mjs';
import { blobFolds, blobFoldText } from '../lib/blob-fold.mjs';

const keywordSet = new Set(tokens.keywords);
const blockHeader = /^[\t ]*([A-Za-z0-9_-]+)\s+(?:"(?:[^"\\]|\\.)*"|[A-Za-z0-9_-]+)[^{#\n]*\{/;
const namePattern = /^[A-Za-z0-9_-]+/;

// The language layer (docs/language/14): helpers, types, constants and the expressions of note pipelines and property formulas.
// The words of the code language come from spec/tokens.json "codeKeywords" (one list with Windows Studio; a guard test compares it with spec/grammar.ebnf).
const DEFINITION_WORDS = new Set(tokens.codeKeywords.definition);
/** The declaration words of a component file (.amplec): a line that starts like a declaration of a component, its ports, its properties, its process, a migration or its seal. */
const COMPONENT_LINE = /^\s*(?:component\s+[\w.]+|embedded\s+module|module\s+[\w.]+\s+version|id\s+"|version\s+[\d"]|current\s*(?:#.*)?$|requires\s+\w|input\s+\w+\s*:|output\s+\w+\s*:|optional(?:\s+(?:true|false))?\s*(?:#.*)?$|fallback\s+\w+\s*$|(?:private\s+)?(?:dynamic\s+)?property\s+\w+\s*:|process\s*\{|ui\s*\{|deprecated\s*\{|migrate\s+(?:\d|to\b)|seal\s*\{)/;
/** The line of a property declaration: its modifiers (private, dynamic) are component words too. */
const PROPERTY_MODIFIERS = new Set(['private', 'dynamic', 'property']);
const PROPERTY_LINE = /^\s*(?:private\s+)?(?:dynamic\s+)?property\s+\w+\s*:/;
const COMPONENT_WORDS = new Set(tokens.codeKeywords.component);
const CONTROL_WORDS = new Set(tokens.codeKeywords.control);
/** throw, fail, require, assert and the observations (log, debug, trace, warn): statements, the call form and the word form are one statement. */
const STATEMENT_WORDS = new Set(tokens.codeKeywords.statement);
const OPERATOR_WORDS = new Set(tokens.codeKeywords.operator);
const LITERAL_WORDS = new Set(tokens.codeKeywords.literal);
/** Lines of code outside a block: a declaration of the code language, or the head of the process of a component (its body is code). */
const CODE_LINE = /^\s*(?:\|>|(?:dynamic\s+)?helper\b|type\s+[A-Z]|(?:let|var)\s|(?:import|reexport)\s+"|error\s+[A-Z]|process\s*\{)/;
const TYPE_NAMES = new Set([...Object.keys(NOTE_TYPES), 'Bool', 'String', 'Float', 'Gain', 'Percent', 'Seed', 'StableSeed', 'RandomStream', 'Note', 'Notes']);
const SCALE_NAMES = new Set(NOTE_TYPES.ScaleMode?.values || []);
const BUILTIN_FUNCTIONS = new Set([...Object.keys(NOTE_SIGNATURES), 'Int', 'Float', 'Round', 'Floor', 'Ceil', 'Truncate', 'count', 'span', 'min', 'max', 'abs', 'at', 'len', 'Note', 'currentTime', 'currentDate', 'osRandom', 'environment', 'random', 'choose', 'chance', 'stable', 'randomSeed', 'random-seed']);
const UNIT = /^(?:st|oct|cents|beats?|bars?|ms|dB|Hz|kHz|s)(?![A-Za-z0-9_])|^%/;
const IDENTIFIER = /^[A-Za-z_][A-Za-z0-9_]*(?:-[A-Za-z][A-Za-z0-9_]*)*/;

/** A block comment (slash-star ... star-slash) starts here: not right after a letter or digit (that is a division), like the parser of the server reads it. */
const startsBlock = (stream) => stream.match('/*', false) && !(stream.pos > 0 && /[A-Za-z0-9]/.test(stream.string[stream.pos - 1]));
/** The rest of a block comment on this line (it may go on over the next lines). */
function blockComment(stream, state) {
  if (!state.inComment) { stream.match('/*'); state.inComment = true; }
  if (stream.skipTo('*/')) { stream.match('*/'); state.inComment = false; } else stream.skipToEnd();
  return 'comment';
}

/** One token of an expression line (a helper, a type, a constant, a notes expression or a property formula). */
function expressionToken(stream, state) {
  if (startsBlock(stream)) return blockComment(stream, state);
  if (state.pendingUnit) { state.pendingUnit = false; if (stream.match(UNIT)) return 'unit'; }
  if (stream.peek() === '"') {
    stream.next();
    while (!stream.eol()) { const c = stream.next(); if (c === '"') break; if (c === '\\' && !stream.eol()) stream.next(); }
    state.prev = 'operand';
    return 'string';
  }
  if (stream.match(/^[A-G][#b]?-?\d(?![A-Za-z0-9_])/) || stream.match(/^[A-G][#b](?![A-Za-z0-9_])/)) { state.prev = 'operand'; return 'atom'; }   // C4, F#2, A#
  if (stream.peek() === '#') { stream.skipToEnd(); return 'comment'; }
  if (state.prev === 'op' ? stream.match(/^[+-]?\d+(?:\.\d+)?/) : stream.match(/^\d+(?:\.\d+)?/)) { state.pendingUnit = true; state.prev = 'operand'; return 'number'; }
  if (stream.match('|>')) { state.prev = 'op'; state.afterPipe = true; return 'operator'; }
  if (stream.match(/^(?:->|\.\.=|\.\.|==|!=|<=|>=|[+*/%<>=|-])/)) { state.prev = 'op'; return 'operator'; }
  if (stream.match(/^[([{]/)) { state.depth++; state.prev = 'op'; return 'punctuation'; }
  if (stream.match(/^[)\]}]/)) { state.depth = Math.max(0, state.depth - 1); state.prev = 'operand'; return 'punctuation'; }
  if (stream.match('.')) { state.afterDot = true; return 'punctuation'; }
  if (stream.match(/^[,:;@]/)) { state.prev = 'op'; return 'punctuation'; }
  if (stream.match(IDENTIFIER)) {
    const word = stream.current();
    const call = !!stream.match(/^\s*\(/, false);
    const piped = state.afterPipe;
    state.afterPipe = false;
    state.prev = 'operand';
    if (state.afterDot) { state.afterDot = false; return call ? 'variableName.function' : 'propertyName'; }
    if (state.declName) { const kind = state.declName; state.declName = false; return kind === 'type' ? 'typeName' : call ? 'variableName.definition.function' : 'variableName.definition'; }
    const lineStart = /^\s*$/.test(stream.string.slice(0, stream.start));
    if (OPERATOR_WORDS.has(word) && !call) { state.prev = 'op'; return 'operatorKeyword'; }
    // process {  and the other declaration lines of a component, in a process body or a helper: the words of the component list are keywords on their own line only
    if (lineStart && COMPONENT_WORDS.has(word) && state.componentLine) { state.prev = 'op'; return 'keyword'; }
    if (PROPERTY_MODIFIERS.has(word) && PROPERTY_LINE.test(stream.string)) { state.prev = 'op'; return 'keyword'; }
    // if (x) { ... } is written with parentheses by the formatter: a control or statement word is a keyword with them too, only max(a, b) is a function
    if (!piped && (CONTROL_WORDS.has(word) || STATEMENT_WORDS.has(word)) && !(call && word === 'max') && !(state.depth > 0 && stream.match(/^\s*=(?!=)/, false))) { state.prev = 'op'; return STATEMENT_WORDS.has(word) ? 'keyword' : 'controlKeyword'; }
    if (piped || (call && BUILTIN_FUNCTIONS.has(word))) return 'variableName.function.standard';
    // import, reexport and error are words of a line start only (a name `error` elsewhere is a name)
    if (DEFINITION_WORDS.has(word) && (lineStart || !['import', 'reexport', 'error'].includes(word))) { state.declName = ['dynamic', 'import', 'reexport'].includes(word) ? false : word === 'type' || word === 'error' ? 'type' : true; state.prev = 'op'; return 'definitionKeyword'; }
    if (LITERAL_WORDS.has(word)) return 'bool';
    if (SCALE_NAMES.has(word)) return 'atom';
    if (call) return 'variableName.function';
    if (/^[A-G]$/.test(word)) return 'atom';   // a pitch class
    if (TYPE_NAMES.has(word) || /^[A-Z]/.test(word)) return 'typeName';
    if (state.depth > 0 && stream.match(/^\s*=(?!=)/, false)) return 'propertyName';   // a named argument: voices=3
    return 'variableName';
  }
  stream.next();
  return null;
}

/** One token of an attribute (#[MinValue(0%), Tags("a", "b")]): the name is not the value, and a value is coloured by what it is. */
function attributeToken(stream, state) {
  const attr = state.inAttr;
  if (stream.peek() === '"') {
    stream.next();
    while (!stream.eol()) { const c = stream.next(); if (c === '"') break; if (c === '\\' && !stream.eol()) stream.next(); }
    return 'string';
  }
  if (stream.match(']')) { if (attr.depth === 0) state.inAttr = null; return 'meta'; }
  if (stream.match('(')) { attr.depth++; return 'punctuation'; }
  if (stream.match(')')) { attr.depth = Math.max(0, attr.depth - 1); if (attr.depth === 0) attr.name = false; return 'punctuation'; }
  if (stream.match(',')) { if (attr.depth === 0) attr.name = true; return 'punctuation'; }
  if (stream.match(/^[+-]?\d+(?:\.\d+)?[A-Za-z%]*/)) return 'number';
  if (stream.match(/^[A-Za-z_][\w-]*/)) { if (attr.depth === 0) { attr.name = false; return 'annotation'; } return 'atom'; }
  stream.next();
  return null;
}

// the word ample in the composition line (the AMPLE version): its own tag, so it can get a colour of its own
const ampleWordTag = Tag.define();
const ampleMode = StreamLanguage.define({
  name: 'ample',
  tokenTable: { 'ample-word': ampleWordTag },
  startState: () => ({ componentLine: false, inComment: false, depth: 0, exprLine: false, prev: 'op', afterDot: false, afterPipe: false, pendingUnit: false, declName: false, inBlock: false, blockDepth: 0, header: false, expectName: false, lineStart: true, lineHasToken: false, patternLine: false, expectValue: false, connectionStage: '' }),
  blankLine: (state) => { state.lineStart = true; state.lineHasToken = false; state.patternLine = false; state.expectValue = false; state.connectionStage = ''; },
  token(stream, state) {
    if (state.inComment) return blockComment(stream, state);
    if (stream.sol()) {
      state.exprLine = state.depth > 0 || CODE_LINE.test(stream.string);
      state.componentLine = COMPONENT_LINE.test(stream.string);
      state.prev = 'op'; state.afterDot = false; state.afterPipe = false; state.pendingUnit = false; state.declName = false;
    }
    if (stream.sol()) { state.inAttr = null; state.lineStart = true; state.lineHasToken = false; state.header = false; state.expectName = false; state.patternLine = false; state.expectValue = false; state.connectionStage = ''; }
    if (stream.eatSpace()) return null;
    if (state.inAttr) return attributeToken(stream, state);
    if (state.lineStart && stream.match('#[')) { state.inAttr = { depth: 0, name: true }; state.lineStart = false; state.lineHasToken = true; return 'meta'; }   // an attribute of a component: #[DisplayName("...")]
    if (startsBlock(stream)) return blockComment(stream, state);
    if (state.exprLine) return expressionToken(stream, state);
    if (stream.peek() === '#') { stream.skipToEnd(); return 'comment'; }
    if (stream.match(/(?:stable|pinned|live)@\d+(?:\.\d+)*/)) { state.lineStart = false; state.lineHasToken = true; return 'atom'; }
    if (state.patternLine && stream.match(/[xXoO.-]+/)) return 'string';
    if (state.patternLine && stream.match('|')) return 'operator';
    if (state.expectValue && stream.match(/[A-Za-z_./][A-Za-z0-9_./-]*/)) { state.expectValue = false; state.lineStart = false; state.lineHasToken = true; return 'string'; }
    if (stream.peek() === '"') {
      stream.next();
      while (!stream.eol()) { const c = stream.next(); if (c === '"') break; if (c === '\\' && !stream.eol()) stream.next(); }
      state.lineStart = false; state.lineHasToken = true;
      if (state.expectName) state.expectName = false;
      state.expectValue = false;
      return 'string';
    }
    if (stream.match(/-?\d+(?:\.\d+)?/)) { state.expectValue = false; state.lineStart = false; state.lineHasToken = true; return 'number'; }
    if (stream.match('->')) { state.connectionStage = 'input'; state.lineStart = false; state.lineHasToken = true; return 'operator'; }
    if (stream.match(/[{}.,@]/)) {
      const punctuation = stream.current();
      // a section inside a block (plan instrument-depth D1) has braces of its own: the block ends with the brace that closes it, not with the first }
      if (punctuation === '{') { state.blockDepth = (state.blockDepth || 0) + 1; state.inBlock = true; }
      if (punctuation === '}') { state.blockDepth = Math.max(0, (state.blockDepth || 0) - 1); state.inBlock = state.blockDepth > 0; if (!state.inBlock) state.inSettings = false; }
      if (punctuation === '.' && state.connectionStage === 'source-dot') state.connectionStage = 'port';
      state.lineStart = false; state.lineHasToken = true;
      return 'punctuation';
    }
    if (stream.match(namePattern)) {
      const word = stream.current();
      let style = null;
      // the word ample inside the composition line gets its own colour (an easter egg)
      // a settings block: a key (pulse.mode) is a property, the word or number after it its value
      if (state.inSettings && state.blockDepth) {
        const dotted = stream.peek() === '.' || state.settingDot;
        state.settingDot = stream.peek() === '.';
        if (dotted || !state.settingKey) { state.settingKey = !state.settingDot; style = 'propertyName'; }
        else { state.settingKey = false; style = 'string'; }
        state.lineStart = false; state.lineHasToken = true;
        return style;
      }
      if (word === 'settings' && state.lineStart && !state.blockDepth) state.inSettings = true;
      if (word === 'ample' && !state.lineStart && /^\s*(?:composition|project)\s+"(?:[^"\\]|\\.)*"\s*\{\s*$/.test(stream.string.slice(0, stream.start))) style = 'ample-word';
      else if (stream.match(/^\s*=/, false)) { style = 'propertyName'; state.expectValue = true; }
      else if (state.lineStart && (COMPONENT_WORDS.has(word) || word === 'dynamic') && COMPONENT_LINE.test(stream.string)) { style = 'keyword'; }
      else if (!state.lineStart && ((COMPONENT_WORDS.has(word) && /^\s*(?:component|embedded|module)\s/.test(stream.string)) || (PROPERTY_MODIFIERS.has(word) && PROPERTY_LINE.test(stream.string)))) style = 'keyword';   // version, current, deprecated after the name
      else if (state.lineStart) {
        if (!state.blockDepth && blockHeader.exec(stream.string)?.[1] === word) { style = 'typeName'; state.header = true; state.expectName = true; }
        else if (keywordSet.has(word)) { style = 'keyword'; if (word === 'from') state.connectionStage = 'source'; }
        else if (state.inBlock) style = 'propertyName';
      } else if (state.connectionStage === 'source') { style = 'variableName'; state.connectionStage = 'source-dot'; }
      else if (state.connectionStage === 'port') { style = 'propertyName'; state.connectionStage = 'arrow'; }
      else if (state.connectionStage === 'input') { style = 'labelName'; state.connectionStage = ''; }
      else if (state.expectName) { style = 'variableName'; state.expectName = false; }
      else if (state.header && keywordSet.has(word)) style = 'keyword';
      else if (state.inBlock && !state.lineHasToken) style = 'propertyName';
      else if (keywordSet.has(word)) style = 'keyword';
      if (state.inBlock && style === 'propertyName' && !state.patternLine && /^\s*(?:bake\s|\(|[A-Za-z_][\w-]*\s*\(|[A-Za-z_][\w-]*\.[A-Za-z_]|\|>)/.test(stream.string.slice(stream.pos))) { state.exprLine = true; state.prev = 'op'; }
      if (state.inBlock && ['kick', 'snare', 'hat'].includes(word)) state.patternLine = true;
      if (state.inBlock && stream.match(/^=/, false)) state.expectValue = true;
      state.lineStart = false; state.lineHasToken = true;
      return style;
    }
    stream.next(); state.lineStart = false; state.lineHasToken = true;
    return null;
  },
});

const ampleColors = syntaxHighlighting(HighlightStyle.define([
  { tag: ampleWordTag, class: 'cm-ample-word' },
  { tag: tags.keyword, color: 'var(--data)' },
  { tag: tags.typeName, color: 'var(--audio)', fontWeight: '700' },
  { tag: tags.variableName, color: 'var(--studio)' },
  { tag: tags.propertyName, color: 'var(--audio)', fontWeight: '600' },
  { tag: tags.labelName, color: 'var(--midi)', fontWeight: '700' },
  { tag: tags.string, color: 'var(--midi)' },
  { tag: tags.number, color: 'var(--studio)' },
  { tag: tags.comment, color: 'var(--dim)', fontStyle: 'italic' },
  { tag: tags.meta, color: 'var(--dim)' },
  { tag: tags.annotation, color: 'var(--data)', fontWeight: '700' },
  { tag: tags.operator, color: 'var(--acc)' },
  { tag: tags.punctuation, color: 'var(--dim)' },
  { tag: tags.atom, color: 'var(--warn)' },
  { tag: tags.bool, color: 'var(--warn)' },
  { tag: tags.definitionKeyword, color: 'var(--data)', fontWeight: '700' },
  { tag: tags.controlKeyword, color: 'color-mix(in srgb,var(--data) 35%,#f0607f)', fontWeight: '700' },
  { tag: tags.operatorKeyword, color: 'var(--acc)' },
  { tag: tags.function(tags.variableName), color: 'color-mix(in srgb,var(--midi) 60%,var(--acc))' },
  { tag: tags.standard(tags.function(tags.variableName)), color: 'color-mix(in srgb,var(--studio) 70%,var(--audio))' },
  { tag: tags.definition(tags.function(tags.variableName)), color: 'color-mix(in srgb,var(--midi) 60%,var(--acc))', fontWeight: '700' },
  { tag: tags.definition(tags.variableName), color: 'var(--studio)', fontStyle: 'italic' },
  { tag: tags.unit, color: 'color-mix(in srgb,var(--studio) 55%,var(--dim))' },
]));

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
