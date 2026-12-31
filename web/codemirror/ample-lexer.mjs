// The lexer of the highlighters: splits one line of an .amplet or .amplec text into coloured pieces. It is a colouring aid, not the parser: it never fails and
// it reads one line at a time, with a small state that goes from line to line. The kinds and the word groups come from spec/highlighting.json (highlight-table.mjs).
// Its twin is src/Ample.Language/Highlighting/AmpleHighlighter.cs (AMPLE Studio, Visual Studio, the language server): change both, function by function;
// spec-tests/highlighting holds the pieces both must give.
import { GROUPS } from './highlight-table.mjs';
import { escapes } from '../lib/quotes.mjs';
import { takeTrackerLine, trackerState } from './tracker-lines.mjs';

const MODE_NONE = 0, MODE_SETTINGS = 1, MODE_VIEW = 2, MODE_GRID = 3, MODE_BLOB = 4;

const isDigit = (c) => c >= '0' && c <= '9';
const isLetter = (c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
const isAlnum = (c) => isDigit(c) || isLetter(c);
const isWord = (c) => isAlnum(c) || c === '_';
const isSpace = (c) => c === ' ' || c === '\t' || c === '\r';
const isNameStart = (c) => isLetter(c) || c === '_';

/**
 * What goes from one line to the next: inside a block comment, the open brackets of code, the open braces of blocks, how many of those are components (a line right
 * inside a component is read like a line outside every block), the special block the text is in with the brace depth it lives at, and the text of a module.
 */
export const startState = () => ({ comment: false, depth: 0, block: 0, base: 0, mode: MODE_NONE, modeAt: 0, tracker: trackerState() });

const skipSpace = (text, at) => { while (at < text.length && isSpace(text[at])) at++; return at; };
const wordEnd = (text, at) => { while (at < text.length && isWord(text[at])) at++; return at; };

/** The end of the text in quotes that starts here (the end of the line when it is not closed). */
function stringEnd(text, at) {
  at++;
  while (at < text.length && text[at] !== '"') at += escapes(text, at, true) ? 2 : 1;
  return Math.min(text.length, at + 1);
}

/** The end of an identifier with inner hyphens (master-seed); a dash before something else is a minus. */
function identifierEnd(text, at) {
  at = wordEnd(text, at);
  while (text[at] === '-' && at + 1 < text.length && isLetter(text[at + 1])) at = wordEnd(text, at + 1);
  return at;
}

/** The end of a dotted or slashed name (koda.fx.echo, packs/groove). */
function dottedEnd(text, at) {
  at = nameEnd(text, at);
  while ((text[at] === '.' || text[at] === '/') && at + 1 < text.length && isWord(text[at + 1])) at = nameEnd(text, at + 1);
  return at;
}

/** The end of a plain name: letters, digits, dashes and underscores. */
const nameEnd = (text, at) => { while (at < text.length && (isWord(text[at]) || (text[at] === '-' && text[at + 1] !== '>'))) at++; return at; };

/** The end of a note name (C4, D#3, Bb-1, A#), or -1: a letter alone is a name. */
function noteEnd(text, at) {
  if (!(text[at] >= 'A' && text[at] <= 'G')) return -1;
  let end = at + 1;
  const sharp = text[end] === '#' || text[end] === 'b';
  if (sharp) end++;
  const letter = end;
  if (text[end] === '-') end++;
  if (end < text.length && isDigit(text[end])) end++;
  else if (sharp) end = letter;
  else return -1;
  return end < text.length && isWord(text[end]) ? -1 : end;
}

/** The end of a number without its sign (12, 3.5; the dots of a range stay outside). */
function numberEnd(text, at) {
  while (at < text.length && isDigit(text[at])) at++;
  if (text[at] === '.' && at + 1 < text.length && isDigit(text[at + 1])) { at++; while (at < text.length && isDigit(text[at])) at++; }
  return at;
}

/** The end of a unit that starts here, or -1. */
function unitEnd(text, at) {
  if (text[at] === '%') return at + 1;
  let end = at;
  if (text[end] === '/') end++;
  while (end < text.length && isLetter(text[end])) end++;
  if (end === at || !GROUPS.units.has(text.slice(at, end))) return -1;
  const next = text[end] ?? ' ';
  return isWord(next) || next === '-' || next === '(' || next === '=' || next === ':' ? -1 : end;
}

/** Whether a ; ends the statement here; right before a word (1:1:1:60:96;pan=3) it belongs to the value, as in Statements.Split. */
const isStop = (text, at) => text[at] === ';' && ' \t\r;}'.includes(text[at + 1] ?? ' ');

/** Whether a comment starts here: a # that is not part of a note name such as C#4. */
const startsComment = (text, at) => text[at] === '#' && !(at > 0 && isAlnum(text[at - 1]));
const startsBlockComment = (text, at) => text[at] === '/' && text[at + 1] === '*' && !(at > 0 && isAlnum(text[at - 1]));

/** The text with its strings and comments blanked, so a look ahead sees only code; inComment: a block comment is still open at its start. */
function blanked(text, inComment) {
  if (!inComment && !/["#]|\/\*/.test(text)) return text;
  const close = inComment ? text.indexOf('*/') : -2, from = close === -2 ? 0 : close < 0 ? text.length : close + 2;
  let result = ' '.repeat(from);
  for (let at = from; at < text.length;) {
    const plain = at;
    while (at < text.length && !'"#/'.includes(text[at])) at++;
    result += text.slice(plain, at);
    if (at === text.length) break;
    if (text[at] === '"') { const end = stringEnd(text, at); result += '"'.repeat(end - at); at = end; continue; }
    if (startsComment(text, at) && !(text[at + 1] === '[' && result.trim() === '')) break;
    if (startsBlockComment(text, at)) { const close = text.indexOf('*/', at + 2), end = close < 0 ? text.length : close + 2; result += ' '.repeat(end - at); at = end; continue; }
    result += text[at++];
  }
  return result;
}

/** The first word of the code from here on, and where the text after it starts. */
function leading(code, at) {
  const start = skipSpace(code, Math.min(at, code.length)), end = wordEnd(code, start);
  return { word: code.slice(start, end), end, next: skipSpace(code, end) };
}

/** Whether the line declares something of the code language: a helper, a type, a constant, an import, an error. */
function startsDeclaration(code, at) {
  const { word, end, next } = leading(code, at), c = code[next] ?? '';
  switch (word) {
    case 'let': case 'var': return next > end && isNameStart(c);
    case 'helper': return next > end && isNameStart(c);
    case 'dynamic': return leading(code, end).word === 'helper';
    case 'type': case 'error': return next > end && c >= 'A' && c <= 'Z';
    case 'import': case 'reexport': return c === '"';
    default: return false;
  }
}

/** Whether the line is a declaration of a component file: its header, its ports, its properties, its process, a migration or its seal. */
function startsComponentLine(code, at) {
  const { word, end, next } = leading(code, at), c = code[next] ?? '', rest = leading(code, end);
  const named = next > end && isNameStart(c);
  switch (word) {
    case 'component': case 'requires': return named;
    case 'embedded': return rest.word === 'module';
    case 'module': return named && code.includes(' version');
    case 'id': return c === '"';
    case 'version': return isDigit(c) || c === '"';
    case 'current': return c === '';
    case 'input': case 'output': return named && code[rest.next] === ':';
    case 'optional': return c === '' || c === '}' || rest.word === 'true' || rest.word === 'false';
    case 'fallback': return named && (code[rest.next] ?? '}') === '}';
    case 'private': return rest.word === 'property' || rest.word === 'dynamic';
    case 'dynamic': return rest.word === 'property';
    case 'property': return named && code[rest.next] === ':';
    case 'process': case 'ui': case 'deprecated': case 'seal': return c === '{';
    case 'migrate': return isDigit(c) || rest.word === 'to';
    default: return false;
  }
}

/** Whether the line is the header of a block: a type, a name and a brace. */
function startsHeader(code, at) {
  const start = skipSpace(code, at);
  let end = dottedEnd(code, start);
  if (end === start || !isAlnum(code[start])) return false;
  if (code[end] === '@') { end++; while (end < code.length && !isSpace(code[end]) && code[end] !== '{') end++; }
  const name = skipSpace(code, end);
  if (name === end || name >= code.length) return false;
  const after = code[name] === '"' ? stringEnd(code, name) : nameEnd(code, name);   // the quote that closes the name, not the last of the line
  return after > name && code.indexOf('{', after) >= 0;
}

/** Whether a line at the left edge starts something new at the top of the file, so a bracket that was never closed stops colouring the rest. */
function startsTop(code) {
  if (!isLetter(code[0] ?? '')) return false;
  const { word } = leading(code, 0);
  if (word !== 'let' && word !== 'var' && startsDeclaration(code, 0)) return true;
  if (word === 'component' || word === 'embedded') return startsComponentLine(code, 0);
  if (GROUPS.topWords.has(word) && word !== 'ample') return code.includes('{') || word === 'layout';
  const type = code.slice(0, dottedEnd(code, 0));
  return startsHeader(code, 0) && (GROUPS.blockTypes.has(type) || type.includes('.')) && !isDigit(code[skipSpace(code, type.length)] ?? '');
}

/** Whether a setting of a block on one line starts here: two spaces, and a letter (readOneLine of web/lib/one-line-block.mjs). */
const isSetting = (text, at) => isLetter(text[at] ?? '') && isSpace(text[at - 1] ?? '') && isSpace(text[at - 2] ?? '');

/** Whether the value of a parameter is an expression: a pipe, a call, a bracket, or a field of another block (lfo.level). In a section on one line it ends at the next option, in a block on
 * one line at the next setting. */
function isExpression(code, at, inline, body) {
  at = skipSpace(code, at);
  if (code[at] === '(' || code[at] === '[' || (code.startsWith('bake', at) && isSpace(code[at + 4] ?? ''))) return true;
  for (let line = at; line < code.length; line++) {
    const c = code[line];
    if (c === '{' || c === '}' || isStop(code, line) || (body && line > at && isSetting(code, line))) return false;
    if (c === '|' && code[line + 1] === '>') return true;
    if (!isNameStart(c) || (line > 0 && (isWord(code[line - 1]) || '-./:'.includes(code[line - 1])))) continue;
    const end = identifierEnd(code, line);
    if (inline && line > at && isSpace(code[line - 1]) && isSpace(code[end] ?? '') && GROUPS.optionNames.has(code.slice(line, end))) return false;
    if (code[skipSpace(code, end)] === '(') return true;
    if (code[end] === '.' && isNameStart(code[end + 1] ?? '')) {
      const field = identifierEnd(code, end + 1);
      if (!GROUPS.fileExtensions.has(code.slice(end + 1, field)) && code[field] !== '/' && code[field] !== '.') return true;
    }
    line = end - 1;
  }
  return false;
}

/** The end of a run of drum grid steps (X..x|x7..r3x?50), or -1 when this is another word. */
function gridEnd(text, at) {
  let end = at, steps = false;
  while (end < text.length && (isDigit(text[end]) || 'xXoObfFrR<>?_%+-.|'.includes(text[end]))) { steps ||= 'xXoObfFrR.|'.includes(text[end]); end++; }
  const next = text[end] ?? ' ';
  return end > at && steps && (isSpace(next) || ';},"#@'.includes(next)) ? end : -1;
}

/** The pieces of one line. */
class LineLexer {
  constructor(text, state) {
    this.text = text;
    this.inComment = state.comment;
    this.blankedText = null;
    this.state = state;
    this.tokens = [];
    this.at = 0;
    this.isCode = false;        // the line, or this part of it, is code
    this.componentLine = false; // a declaration of a component: its words are keywords and its braces are blocks
    this.first = true;          // nothing but space and comments yet on this line
    this.statement = true;      // the next word starts a statement
    this.inline = 0;            // braces opened on this line in a block
    this.body = 0;              // what inline is right in a block that opened on this line; 0: there is none
    this.header = 0;            // 1: a block header before the name, 2: after it
    this.top = '';              // the top word of the line (composition, features ...)
    this.parameter = '';        // the parameter the values belong to
    this.values = 0;            // how many values came after the last parameter
    this.grid = false;          // the next word can be a drum grid
    this.gridOption = false;    // the options after the grid of a voice have begun
    this.noteLine = false;      // note A2 at 1:0 len 1: every word is a field
    this.from = 0;              // 1: before the block of a from line, 2: before its output, 3: before the arrow, 4: before the input
    this.operand = false;       // the piece before this one is a value (so a sign is an operator)
    this.afterDot = false;
    this.afterPipe = false;
    this.afterType = false;
    this.afterAt = false;
    this.declares = '';
    this.setting = 0;           // 0: the key of a setting, 1: its value
  }

  /** The line without its strings and comments, made when something looks ahead: the data of a blob never does. */
  get code() { return (this.blankedText ??= blanked(this.text, this.inComment)); }

  /** Right in a block on one line, not in a section of it: there two spaces end a setting. */
  get inBody() { return this.body > 0 && this.inline === this.body; }

  put(end, kind) {
    if (kind) this.tokens.push([this.at, end - this.at, kind]);
    this.at = end;
  }

  run() {
    const { text, state } = this;
    if (state.comment) this.comment();
    if (this.at === 0 && (state.depth > 0 || (state.block > 0 && state.base === 0)) && startsTop(this.code)) { state.depth = 0; state.block = state.base; state.mode = MODE_NONE; }
    this.isCode = state.depth > 0;
    while (this.at < text.length) {
      const c = text[this.at];
      if (isSpace(c)) { this.at++; continue; }
      if (this.inBody && !this.statement && state.depth === 0 && isSetting(text, this.at)) this.newStatement();
      if (startsBlockComment(text, this.at)) { this.comment(); continue; }
      if (this.first && c === '#' && text[this.at + 1] === '[') { this.attributes(); continue; }
      if (this.isCode) this.codePiece(c); else this.plainPiece(c);
      this.first = false;
    }
    return this.tokens;
  }

  comment() {
    const { text, state } = this;
    const close = text.indexOf('*/', state.comment ? this.at : this.at + 2);
    state.comment = close < 0;
    if (text.length > this.at) this.put(close < 0 ? text.length : close + 2, 'comment');
  }

  /** #[DisplayName("Quick trim"), Tags("voice")] */
  attributes() {
    const { text } = this;
    this.first = false;
    this.put(this.at + 2, 'attributeMark');
    let depth = 0;
    while (this.at < text.length) {
      const c = text[this.at];
      if (isSpace(c)) { this.at++; continue; }
      if (startsComment(text, this.at)) { this.put(text.length, 'comment'); return; }
      if (c === '"') { this.put(stringEnd(text, this.at), 'text'); continue; }
      if (c === ']' && depth === 0) { this.put(this.at + 1, 'attributeMark'); return; }
      if (isDigit(c) || (c === '-' && isDigit(text[this.at + 1] ?? ''))) { this.number(this.at + (c === '-' ? 1 : 0)); continue; }
      if (isNameStart(c)) { this.put(identifierEnd(text, this.at), depth === 0 ? 'attribute' : 'constant'); continue; }
      if (c === '(' || c === '[') depth++;
      if (c === ')' || c === ']') depth = Math.max(0, depth - 1);
      this.put(this.at + 1, '()[],:.'.includes(c) ? 'punctuation' : null);
    }
  }

  /** A number and its unit; digits is where the number starts after its sign. */
  number(digits) {
    const { text } = this;
    this.put(numberEnd(text, digits), 'number');
    const unit = skipSpace(text, this.at), end = unit < text.length ? unitEnd(text, unit) : -1;
    // in code 5 % 2 is a remainder; mix 75 % is a percentage
    const remainder = this.isCode && end > 0 && unit > this.at && text[unit] === '%' && (isWord(text[skipSpace(text, end)] ?? '') || text[skipSpace(text, end)] === '(');
    if (end > 0 && !remainder) { this.at = unit; this.put(end, 'unit'); }
    this.operand = true;
  }

  /** What follows an @: a version (1.2, ^1.2.0) or the hash of a bake. */
  version() {
    const { text } = this;
    let end = this.at;
    while (end < text.length && (isWord(text[end]) || text[end] === '.' || text[end] === '^')) end++;
    this.afterAt = false;
    this.operand = true;
    this.put(Math.max(end, this.at + 1), end > this.at ? 'version' : null);
  }

  // ---- code: helpers, types, constants, the expressions of notes and properties ----

  codePiece(c) {
    const { text, state } = this;
    if (startsComment(text, this.at)) { this.put(text.length, 'comment'); return; }
    if (this.afterAt) { this.version(); return; }
    // quotes-ok: stringEnd above walks the text by the rule
    if (c === '"') { this.put(stringEnd(text, this.at), 'text'); this.operand = true; this.afterType = false; return; }
    const before = this.at > 0 ? text[this.at - 1] : ' ';
    const note = isWord(before) || this.afterDot ? -1 : noteEnd(text, this.at);
    if (note > 0) { this.put(note, 'constant'); this.operand = true; return; }
    if (isDigit(c)) {
      if (state.depth === 0 && ['component', 'module', 'version', 'migrate'].includes(this.top)) { this.version(); return; }
      this.number(this.at); return;
    }
    if ((c === '-' || c === '+') && !this.operand && isDigit(text[this.at + 1] ?? '')) { this.number(this.at + 1); return; }
    if (isNameStart(c)) { this.codeWord(); return; }
    if (c === '.' && text[this.at + 1] !== '.') { this.afterDot = true; this.put(this.at + 1, 'punctuation'); return; }
    if (state.depth === 0 && isStop(text, this.at)) { this.endStatement(); return; }
    if ('([{'.includes(c)) { this.openCode(c); return; }
    if (')]}'.includes(c)) { this.closeCode(c); return; }
    this.operand = false;
    this.afterType = this.afterDot = false;
    if (',:;@'.includes(c)) { this.afterAt = c === '@'; this.put(this.at + 1, 'punctuation'); return; }
    this.operator();
  }

  openCode(c) {
    const { state } = this;
    if (c === '{' && this.componentLine && state.depth === 0 && this.top !== 'process') {
      this.isCode = false;
      this.openBlock();
      return;
    }
    state.depth++;
    this.operand = false;
    this.afterType = false;
    this.put(this.at + 1, 'punctuation');
  }

  closeCode(c) {
    const { state } = this;
    if (state.depth === 0 && c === '}') { this.isCode = false; this.closeBlock(); return; }
    state.depth = Math.max(0, state.depth - 1);
    this.operand = true;
    this.put(this.at + 1, 'punctuation');
  }

  /** The longest operator that starts here, or a character without a colour. */
  operator() {
    const { text } = this;
    const three = text.slice(this.at, this.at + 3), two = three.slice(0, 2);
    const length = three === '..=' ? 3 : ['|>', '->', '..', '==', '!=', '<=', '>=', '&&', '||'].includes(two) ? 2 : '+-*/%<>=|!?'.includes(text[this.at]) ? 1 : 0;
    if (two === '|>') this.afterPipe = true;
    this.operand = false;
    this.put(this.at + Math.max(1, length), length ? 'operator' : null);
  }

  /** A ; in a line of a block: what follows is a new statement. */
  endStatement() {
    this.newStatement();
    this.put(this.at + 1, 'punctuation');
  }

  newStatement() {
    this.isCode = false;
    this.componentLine = false;
    this.statement = true;
    this.grid = this.gridOption = this.noteLine = false;
    this.parameter = '';
    this.values = this.from = 0;
    this.operand = this.afterPipe = this.afterDot = this.afterType = false;
  }

  codeWord() {
    const { text, code, state } = this;
    const start = this.at;
    let end = identifierEnd(text, start);
    const lineStart = this.first, piped = this.afterPipe, dotted = this.afterDot, afterType = this.afterType, declares = this.declares;
    const wasOperand = this.operand;
    this.afterPipe = this.afterDot = this.afterType = false;
    this.operand = true;
    if (declares === 'component') { this.declares = ''; this.put(dottedEnd(text, start), 'blockType'); return; }
    if (piped && text[end] === '.') { end = dottedEnd(text, start); this.put(end, 'helper'); return; }
    const word = text.slice(start, end), after = skipSpace(code, end), next = code[after] ?? '';
    if (this.inline > 0 && !this.inBody && state.depth === 0 && wasOperand && !dotted && GROUPS.optionNames.has(word)) {
      // filter 1 { cutoff auto(1:400, 5:6000)  q 2 }: the next option of the section
      this.isCode = false;
      this.startParameter(start);
      return;
    }
    const call = next === '(', assigned = next === '=' && code[after + 1] !== '=';
    if (dotted) { this.put(end, call ? (GROUPS.functions.has(word) ? 'function' : 'helper') : 'property'); return; }
    if (declares) {
      // let Int bars = 4: the type stands before the name
      if (declares === 'name' && (isNameStart(next) || next === '<') && !GROUPS.operatorWords.has(word)) { this.put(end, 'type'); this.afterType = true; return; }
      this.declares = '';
      this.put(end, declares === 'type' ? 'type' : call ? 'helperDeclaration' : 'declaration');
      return;
    }
    if (!piped && this.componentLine && state.depth === 0 && GROUPS.componentWords.has(word) && (lineStart || !wasOperand || word === 'version' || word === 'current' || word === 'id')) {
      this.operand = false;
      if (word === 'component' || word === 'module') this.declares = 'component';
      if (word === 'property' || word === 'input' || word === 'output') this.declares = 'name';
      if (lineStart) this.top = word;
      this.put(end, 'keyword');
      return;
    }
    if (this.componentLine && state.depth === 0 && word === 'dynamic') { this.operand = false; this.put(end, 'keyword'); return; }
    if (GROUPS.operatorWords.has(word) && !call) { this.operand = false; this.put(end, 'operatorWord'); return; }
    // voices=3 is a named argument, count = count + 1 on a line of its own changes a variable
    const named = state.depth > 0 && assigned && !afterType && !(lineStart && next !== (code[end] ?? ''));
    if (!piped && !named && !(call && word === 'max')) {
      if (GROUPS.controlWords.has(word)) { this.operand = false; this.put(end, 'control'); return; }
      if (GROUPS.statementWords.has(word)) { this.operand = false; this.put(end, 'keyword'); return; }
    }
    if (piped || (call && GROUPS.functions.has(word))) {
      this.put(end, GROUPS.functions.has(word) || GROUPS.blockTypes.has(word) ? 'function' : 'helper');
      return;
    }
    if (GROUPS.definitionWords.has(word) && startsDeclaration(code, start)) {
      this.operand = false;
      this.declares = { type: 'type', error: 'type', dynamic: '', import: '', reexport: '' }[word] ?? 'name';
      this.put(end, 'definition');
      return;
    }
    if (GROUPS.literalWords.has(word)) { this.put(end, 'literal'); return; }
    if (call) { this.put(end, word[0] >= 'A' && word[0] <= 'Z' ? 'type' : 'helper'); return; }
    if (named) { this.put(end, 'parameter'); return; }
    if (GROUPS.scales.has(word) || (word.length === 1 && word >= 'A' && word <= 'G')) { this.put(end, 'constant'); return; }
    if (GROUPS.types.has(word) || (word[0] >= 'A' && word[0] <= 'Z')) { this.afterType = true; this.put(end, 'type'); return; }
    this.put(end, 'name');
  }

  // ---- blocks: headers, parameters, from lines, and the lines outside every block ----

  plainPiece(c) {
    const { text, state } = this;
    if (startsComment(text, this.at)) { this.put(text.length, 'comment'); return; }
    if (c === '{') { this.openBlock(); return; }
    if (c === '}') { this.closeBlock(); return; }
    if (state.mode === MODE_BLOB) { let end = this.at; while (end < text.length && text[end] !== '}') end++; this.put(end, 'text'); return; }
    if (this.afterAt) { this.version(); return; }
    if (this.statement && this.startStatement()) return;
    if (this.from) { this.fromPiece(c); return; }
    if (c === '"') { this.quoted(); return; }
    if (isStop(text, this.at)) { this.endStatement(); return; }
    if (c === ';') { this.setting = 0; this.operand = false; this.put(this.at + 1, 'punctuation'); return; }
    if (this.grid) {
      const end = gridEnd(text, this.at);
      if (end > 0) { this.put(end, end - this.at === 1 && c === '|' ? 'operator' : 'text'); this.values++; return; }
      if (c === '@') { this.gridLevel(); return; }
    }
    if (state.mode === MODE_SETTINGS && this.setting === 1) { this.settingValue(); return; }
    if (this.header !== 1 && this.plainNumber(c)) return;
    if (isWord(c)) { this.plainWord(); return; }
    this.operand = c === ')';
    if (c === '@') { this.afterAt = true; this.put(this.at + 1, 'punctuation'); return; }
    if ('()[],:.'.includes(c)) { this.put(this.at + 1, 'punctuation'); return; }
    this.operator();
  }

  quoted() {
    this.put(stringEnd(this.text, this.at), 'text');
    if (this.header === 1) this.header = 2;
    this.setting = 0;
    this.values++;
    this.operand = true;
    this.statement = false;
  }

  /** What a voice of a grid adds to its steps: hat:x.x.@l-3,p6 (level and pan). */
  gridLevel() {
    let end = this.at + 1;
    while (end < this.text.length && (isWord(this.text[end]) || ',+-.'.includes(this.text[end]))) end++;
    this.put(end, 'text');
  }

  /** The value of a setting: everything up to a space or a brace. */
  settingValue() {
    const { text } = this;
    let end = this.at;
    while (end < text.length && !isSpace(text[end]) && !'{};'.includes(text[end])) end++;
    const digits = text[this.at] === '-' ? this.at + 1 : this.at;
    this.setting = 0;
    this.put(end, isDigit(text[digits] ?? '') && numberEnd(text, digits) === end ? 'number' : 'text');
  }

  /** A number in a parameter or a header; false when the digits are the start of a word (303-bass, 7th). */
  plainNumber(c) {
    const { text } = this;
    let digits = this.at;
    const before = this.at > 0 ? text[this.at - 1] : ' ';
    if ((c === '-' || c === '+') && (!this.operand || isSpace(before))) digits++;
    if (!isDigit(text[digits] ?? '')) return false;
    if (isWord(before)) return false;
    const end = numberEnd(text, digits), next = text[end] ?? ' ', after = text[end + 1] ?? ' ';
    if (before === '/' && (next === 'd' || next === 't') && !isWord(after)) { this.put(end + 1, 'number'); this.values++; return true; }   // 1/8d, 1/4t
    if ((isWord(next) && unitEnd(text, end) < 0) || (next === '-' && isLetter(after))) return false;
    this.number(digits);
    this.values++;
    this.statement = false;
    return true;
  }

  openBlock() {
    const { state } = this;
    const component = this.top === 'component' || this.top === 'embedded' || this.top === 'module';
    state.block++;
    this.inline++;
    if (this.inline === 1 && (this.header > 0 ? this.top === '' : this.top === 'use')) this.body = 1;
    if (component && state.block === state.base + 1) state.base = state.block;
    if (state.mode === MODE_NONE) {
      const mode = this.top === 'settings' ? MODE_SETTINGS : this.top === 'view' ? MODE_VIEW : this.top === 'blob' ? MODE_BLOB : GROUPS.gridSections.has(this.parameter) ? MODE_GRID : MODE_NONE;
      if (mode !== MODE_NONE) { state.mode = mode; state.modeAt = state.block; }
    }
    this.header = 0;
    this.componentLine = false;
    this.top = this.top === 'composition' || this.top === 'project' || this.top === 'features' || this.top === 'lint' ? this.top : '';
    this.statement = true;
    this.parameter = '';
    this.values = 0;
    this.operand = false;
    this.put(this.at + 1, 'punctuation');
  }

  closeBlock() {
    const { state } = this;
    state.block = Math.max(0, state.block - 1);
    this.inline = Math.max(0, this.inline - 1);
    if (state.block < state.base) state.base = state.block;
    if (state.mode !== MODE_NONE && state.block < state.modeAt) state.mode = MODE_NONE;
    this.top = '';
    this.grid = this.gridOption = this.noteLine = false;
    this.statement = true;
    this.operand = false;
    this.put(this.at + 1, 'punctuation');
  }

  /** What a statement is, from its first word; true when a piece was read. */
  startStatement() {
    const { text, code, state } = this;
    if (this.top || state.mode === MODE_SETTINGS) return false;
    const { word, end, next } = leading(code, this.at);
    if (text[this.at] === '|' && text[this.at + 1] === '>') { this.isCode = true; return true; }
    const top = state.block === state.base;
    if (startsComponentLine(code, this.at) && (top ? word !== 'optional' && word !== 'fallback' : state.base > 0 && (word === 'optional' || word === 'fallback'))) {
      this.isCode = this.componentLine = true;
      this.top = word;
      return true;
    }
    if (startsDeclaration(code, this.at) && (top || word === 'let' || word === 'var')) { this.isCode = true; return true; }
    this.statement = false;
    if (!word) return false;
    if (top) return this.topStatement(word, end, next);
    if (state.mode === MODE_VIEW) {
      this.put(end, GROUPS.viewWords.has(word) ? 'keyword' : 'name');
      return true;
    }
    if (word === 'from' && this.isConnection(end)) { this.from = 1; this.put(end, 'keyword'); return true; }
    this.startParameter(this.at);
    return true;
  }

  topStatement(word, end, next) {
    const { code } = this;
    const opens = code[next] === '{', known = GROUPS.topWords.has(word) && code[end] !== '.';   // ample 4, but ample.voice.trim is a component
    if (!known && startsHeader(code, this.at)) {
      this.top = word === 'blob' ? 'blob' : '';
      this.header = 1;
      this.put(dottedEnd(code, this.at), 'blockType');
      return true;
    }
    if (known && (opens || next > end || next >= code.length)) {
      this.top = word;
      this.header = word === 'layout' ? 1 : 0;
      this.put(end, 'keyword');
      return true;
    }
    const type = dottedEnd(code, this.at);
    this.header = GROUPS.blockTypes.has(code.slice(this.at, type)) ? 1 : 0;
    this.put(type, this.header ? 'blockType' : null);
    return true;
  }

  /** Whether the rest of the statement has an arrow: from beats.audio -> audio, not the from of a modulation. */
  isConnection(at) {
    const { code } = this;
    for (const end = code.length; at < end && !isStop(code, at) && !(this.inBody && isSetting(code, at)); at++) if (code[at] === '-' && code[at + 1] === '>') return true;
    return false;
  }

  fromPiece(c) {
    const { text } = this;
    if (isStop(text, this.at)) { this.from = 0; this.endStatement(); return; }
    if (c === '-' && text[this.at + 1] === '>') { this.from = 4; this.put(this.at + 2, 'operator'); return; }
    if (c === '.') { this.from = 2; this.put(this.at + 1, 'punctuation'); return; }
    const quoted = c === '"', end = quoted ? stringEnd(text, this.at) : nameEnd(text, this.at);
    if (end === this.at) { this.put(this.at + 1, c === ';' ? 'punctuation' : null); return; }
    const kind = quoted ? 'text' : [null, 'name', 'property', null, 'port', GROUPS.headerWords.has(text.slice(this.at, end)) ? 'keyword' : null][this.from];
    this.from = this.from >= 4 ? 5 : 3;
    this.put(end, kind);
  }

  /** The first word of a line in a block: a parameter, a section or a voice of a grid; its value can be code. */
  startParameter(start) {
    const { text, code, state } = this;
    const end = nameEnd(text, start), word = text.slice(start, end);
    this.parameter = word;
    this.values = 0;
    this.operand = false;
    const next = code[skipSpace(code, end)] ?? '';
    this.grid = !this.gridOption && (state.mode === MODE_GRID || GROUPS.gridSections.has(word));
    this.put(end, 'parameter');
    if (next !== '{' && isExpression(code, end, this.inline > 0 && !this.inBody, this.inBody)) this.isCode = true;
  }

  plainWord() {
    const { text, state } = this;
    const start = this.at, end = this.top === 'use' ? dottedEnd(text, start) : nameEnd(text, start), word = text.slice(start, end), next = text[end] ?? ' ';
    const wasStatement = this.statement;
    this.statement = false;
    this.operand = true;
    if (this.header === 1) {
      this.header = 2;
      this.put(end, 'name');
      return;
    }
    if (next === '@' && ['stable', 'pinned', 'live'].includes(word)) {
      let version = end + 1;
      while (version < text.length && (isDigit(text[version]) || text[version] === '.')) version++;
      this.put(version, 'version');
      return;
    }
    if (this.header === 2) { this.put(end, GROUPS.headerWords.has(word) ? 'keyword' : 'name'); return; }
    if (state.mode === MODE_SETTINGS) {
      if (next !== '.') this.setting = 1;
      this.put(end, 'parameter');
      return;
    }
    if (this.top) { this.put(end, this.topWord(word, start)); return; }
    if (state.mode === MODE_VIEW) { this.put(end, this.viewWord(word)); return; }
    if (this.startsOption(word, wasStatement, start, end)) { this.startParameter(start); return; }
    if (this.grid && next === ':') { this.put(end, 'parameter'); return; }
    this.values++;
    if (text[skipSpace(text, end)] === '=') { this.put(end, 'parameter'); this.assigned(); return; }
    const note = start > 0 && '-./'.includes(text[start - 1]) ? -1 : noteEnd(text, start);
    if (note >= end) { this.put(note, 'constant'); return; }
    this.put(end, this.valueKind(word));
  }

  /** The value right after name=: a bare word is text. */
  assigned() {
    const { text } = this;
    this.at = skipSpace(text, this.at);
    this.put(this.at + 1, 'operator');
    const at = skipSpace(text, this.at);
    if (at >= text.length || !(isNameStart(text[at]) || text[at] === '.' || text[at] === '/')) { this.operand = false; return; }
    this.at = at;
    let end = at;
    while (end < text.length && (isWord(text[end]) || './-'.includes(text[end]))) end++;
    this.put(end, 'text');
  }

  /** Whether a word after a value starts the next option of a line: osc 1 { wave saw  level -6 dB }, note A2 at 1:0 len 1, kick X..x level -2 dB. */
  startsOption(word, wasStatement, start, end) {
    if (wasStatement) return true;
    if (this.values === 0 || (this.values === 1 && this.parameter === 'rename')) return false; // rename level gain: two names
    if (this.grid || this.gridOption) {
      if (!GROUPS.gridOptions.has(word)) return false;
      this.gridOption = true;
      return true;
    }
    if (!isSpace(this.text[start - 1] ?? ' ') || !isSpace(this.text[end] ?? ' ')) return false;
    if (this.parameter === 'note') this.noteLine = true;
    if (this.noteLine) return true;
    return this.inline > 0 && !this.inBody && GROUPS.optionNames.has(word);
  }

  topWord(word, start) {
    switch (this.top) {
      case 'composition': case 'project': return word === 'ample' ? 'ampleWord' : GROUPS.keywords.has(word) ? 'keyword' : null;
      case 'features': return GROUPS.valueWords.has(word) || (GROUPS.keywords.has(word) && !GROUPS.moduleWords.has(word)) ? 'keyword' : 'parameter';
      case 'lint': return GROUPS.keywords.has(word) ? 'keyword' : 'parameter';
      case 'use': return this.text.slice(0, start).trim() === 'use' ? 'blockType' : GROUPS.headerWords.has(word) ? 'keyword' : 'name';
      default: return GROUPS.valueWords.has(word) ? 'keyword' : null;
    }
  }

  viewWord(word) { return GROUPS.viewWords.has(word) || word === 'at' || word === 'for' ? 'keyword' : 'name'; }

  valueKind(word) {
    if (GROUPS.literalWords.has(word)) return 'literal';
    if (GROUPS.valueWords.has(word)) return 'keyword';
    return GROUPS.scales.has(word) ? 'constant' : null;
  }
}

const BLOB_DATA = /^[ \t\r]*[^ \t\r{}"#/]+$/;   // a line of a blob without these is data only (NoBlobData in the C# twin)

/** The coloured pieces of one line, as [start, length, kind] in order; the state is changed to that of the next line. */
export function tokenizeLine(text, state) {
  if (state.mode === MODE_BLOB && state.depth === 0 && !state.comment) {
    // a line of nothing but blob data is one piece, whatever its length
    if (BLOB_DATA.test(text)) { const start = skipSpace(text, 0); return [[start, text.length - start, 'text']]; }
  }
  if (!state.comment) {
    state.tracker = { ...state.tracker };   // a copy of the state keeps this object: each line gets its own
    const pieces = takeTrackerLine(text, state.tracker);
    if (pieces) return pieces;
  }
  return new LineLexer(text, state).run();
}
