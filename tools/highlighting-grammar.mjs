// The TextMate grammar of VS Code (and of Visual Studio with the AMPLE palette off), made from the token table by tools/gen-highlighting.mjs.
// A TextMate grammar cannot run the lexer of the other highlighters (web/codemirror/ample-lexer.mjs), so the rules are written again here as patterns: the same
// kinds, the same words. tools/highlighting.test.mjs compares the two on the highlighting songs and lists every difference that is left, with its reason.

import { trackerRules, trackerSource } from './tracker-grammar.mjs';

const escaped = (word) => word.replace(/[-/\\^$*+?.()|[\]{}]/g, '\\$&');
/** One of the words, as a whole word (a dash belongs to a word). */
const oneOf = (words) => `(?<![\\w-])(?:${[...words].sort((a, b) => b.length - a.length || (a < b ? -1 : 1)).map(escaped).join('|')})(?![\\w-])`;

const IDENT = '[A-Za-z_]\\w*(?:-[A-Za-z]\\w*)*';
const NAME = '\\w(?:\\w|-(?!>))*';   // not the dash of an arrow: from s.audio->audio
const DOTTED = '[\\w-]+(?:[./][\\w-]+)*';
const STRING = '"(?:[^"\\\\]|\\\\.)*(?:"|$)';
const NOTE = '[A-G](?:[#b]?-?\\d|[#b])(?!\\w)';
const NUMBER = '\\d+(?:\\.\\d+)?';
/** A call: the bracket may stand after a space or a comment. */
const CALL = '(?=(?:\\s|(?<=[\\s/])/\\*.*?\\*/)*\\()';
const ASSIGN = '\\s*=(?!=)';
/** What stands behind a ; that ends a statement; right before a word (1:1:1:60:96;pan=3) it belongs to the value. */
const AFTER_STOP = '(?=[\\s;}]|$)';
const INNER = ';(?![\\s;}]|$)';
/** Where a statement can start: a line, or after a brace or a semicolon. */
const START = `(?:^|(?<=[{}])|(?<=;)${AFTER_STOP})\\s*`;
/** The end of a statement; a bracket that is still open goes on over the line. */
const LINE_END = `$|(?=\\}|;${AFTER_STOP})`;
/** In a block on one line a setting also starts and ends at two spaces before a letter (web/lib/one-line-block.mjs). */
const SETTING = `(?:(?<=[{}])|(?<=;)${AFTER_STOP}|(?<=\\s\\s)(?=[A-Za-z]))\\s*`;
const SETTING_END = `(?=\\}|;${AFTER_STOP}|\\s\\s+[A-Za-z])`;
const SAME_SETTING = '(?!\\s\\s+[A-Za-z])';

/** Every pattern that starts at the start of a line also starts after the end of a block comment on that line, as in the lexers. */
function startsAfterComments(node) {
  if (Array.isArray(node)) return node.map(startsAfterComments);
  if (typeof node !== 'object' || node === null) return node;
  const starts = (regex) => regex.replace(/^\^\\s\*/, '(?:^|(?<=\\*/))\\s*').replace(/^\(\?:\^\|/, '(?:^|(?<=\\*/)|');
  return Object.fromEntries(Object.entries(node).map(([key, value]) =>
    [key, (key === 'begin' || key === 'match') && typeof value === 'string' ? starts(value) : startsAfterComments(value)]));
}

export function grammar(table) {
  const words = Object.fromEntries(Object.entries(table.groups).map(([name, group]) => [name, group.words]));
  const scopes = Object.fromEntries(table.kinds.map((kind) => [kind.id, `${kind.textmate}.amplet`]));
  const token = (kind, match) => ({ name: scopes[kind], match });
  /** A pattern whose groups are kinds, in order; null leaves a group plain, an array gives the patterns of a group. */
  const captured = (kinds) => Object.fromEntries(kinds.flatMap((kind, i) =>
    (kind ? [[i + 1, Array.isArray(kind) ? { patterns: kind.map((include) => ({ include: `#${include}` })) } : { name: scopes[kind] }]] : [])));
  const split = (match, ...kinds) => ({ match, captures: captured(kinds) });
  const include = (...names) => names.map((name) => ({ include: `#${name}` }));
  // a line at the left edge that starts something new ends every block, bracket and statement that was never closed
  const top = `(?=^(?:(?:dynamic\\s+)?helper\\s|(?:type|error)\\s+[A-Z]|(?:import|reexport)\\s+"|component\\s|embedded\\s+module|(?:composition|project)\\b[^{]*\\{`
    + `|(?:features|settings|view|lint)\\s*\\{|layout[ \\t]|use\\s[^{]*\\{|(?:${words.blockTypes.map(escaped).join('|')}|[A-Za-z0-9][\\w-]*(?:\\.[\\w-]+)+)\\s+(?:"|[A-Za-z_])[^{]*\\{))`;
  const span = (begin, kinds, end, patterns, endKind) => ({
    begin, ...(kinds.length ? { beginCaptures: captured(kinds) } : {}), end: `${end}|${top}`, ...(endKind ? { endCaptures: { 0: { name: scopes[endKind] } } } : {}), patterns,
  });
  const braces = (...names) => span('\\{', [], '\\}', include(...names), 'punctuation');
  const block = (...names) => ({ ...braces(...names), beginCaptures: { 0: { name: scopes.punctuation } } });

  const without = (from, ...drop) => from.filter((word) => !drop.flat().includes(word));
  const unit = `(?:%|(?:${words.units.filter((u) => u !== '%').sort((a, b) => b.length - a.length).map(escaped).join('|')})(?![\\w\\-(=:]))`;
  const functions = oneOf(words.functions), options = oneOf(words.optionNames);
  const fileEnd = `(?:${words.fileExtensions.map(escaped).join('|')})(?![\\w-])`;
  // words that start a line of their own and are no block type
  const notBlock = `${oneOf(words.topWords)}(?![./])|(?:component|module|embedded|private|dynamic|property|input|output|migrate|helper|requires)\\s`;
  // the value of a parameter is code when it has a bracket in front, a call, a pipe, or a field of another block (lfo.level, not kick.wav)
  const expression = `(?=\\s*(?:[(\\[]|bake\\s|(?:/\\*.*?\\*/|(?!/\\*)[^"#;{}]|${INNER}|${STRING}|(?<=[A-Za-z0-9])#)*?`
    + `(?:\\|>|(?<![\\w\\-./:])${IDENT}(?:${CALL}|\\.(?!${fileEnd})${IDENT}(?![\\w-]*[/.])))))`;
  // a closing bracket of any shape ends the innermost open one, as in the lexers
  const bracket = (open) => ({
    ...span(open, [], '[)\\]}]', include('codeLine', 'code'), 'punctuation'), beginCaptures: { 0: { name: scopes.punctuation } },
  });
  const statement = (begin, kinds, patterns, end = LINE_END, endKind) => span(START + begin, kinds, end, patterns, endKind);

  // from a.notes -> notes, and the lines of a block, by where a line starts and ends: over several lines, or in a block on one line
  const from = (start, end, same = '') => span(`${start}(from)(?=\\s(?:${same}[^;]|${INNER})*->)`, ['keyword'], end, [
    ...include('comment'),
    split(`(?<=from)\\s+(?:(${NAME})|(${STRING}))`, 'name', 'text'),
    split(`(\\.)(?:(${NAME})|(${STRING}))`, 'punctuation', 'property', 'text'),
    split(`(->)\\s*(?:(${NAME})|(${STRING}))?`, 'operator', 'port', 'text'),
    token('keyword', oneOf(words.headerWords)),
  ]);
  const note = (start, end) => span(`${start}(note)(?=\\s)`, ['parameter'], end, [
    ...include('comment', 'string'),
    split(`(?<=note)\\s+(${NOTE})`, 'constant'),
    token('parameter', `(?<=\\s)${IDENT}(?=[\\s=])`),
    ...include('value'),
  ]);
  const settings = (start, end, value) => [
    span(`${start}(${NAME})${value}(?:\\s+([-+]${NUMBER})(?:\\s*(${unit}))?)?`, ['parameter', 'number', 'unit'], end, include('code')),
    span(`${start}(${words.gridSections.join('|')})(?![\\w-])`, ['parameter'], end, include('grid')),
    span(`${start}(${NAME})(?!\\s*=)`, ['parameter'], end, include('section', 'value')),
    ...include('section', 'value', 'punctuation'),
  ];

  const repository = {
    comment: { patterns: [...include('attributes'), token('comment', '(?<![A-Za-z0-9])#.*$'), { name: 'comment.block.amplet', begin: '(?<![A-Za-z0-9])/\\*', end: '\\*/' }] },
    string: token('text', STRING),
    attributes: {
      ...span('^\\s*(#\\[)', ['attributeMark'], '(\\])|$', [
        ...include('string'),
        {
          ...span('\\(', [], '\\)|$', [...include('string', 'number'), token('constant', IDENT), token('punctuation', '[\\[\\],:.]')], 'punctuation'),
          beginCaptures: { 0: { name: scopes.punctuation } },
        },
        token('attribute', IDENT), token('punctuation', '[,:.]'),
      ]),
      endCaptures: { 1: { name: scopes.attributeMark } },
    },
    // a sign belongs to the number when no value stands before it
    number: split(`((?:(?<![\\w)\\]}"%]|[\\w)\\]}"%]\\s)[-+])?(?<!\\w)${NUMBER})(?:\\s*(?=[^%])(${unit})|(%)|\\s+(%)(?!\\s*[\\w(]))?`, 'number', 'unit', 'unit', 'unit'),
    punctuation: token('punctuation', '[()\\[\\]{},:;.@]'),
    operator: token('operator', '\\|>|->|\\.\\.=?|==|!=|<=|>=|&&|\\|\\||[-+*/%<>=|!?]'),

    // ---- code: helpers, types, constants, the expressions of notes and properties ----
    codeLine: {
      patterns: [
        split(`^\\s*(${without(words.controlWords, 'max').map(escaped).join('|')})(?![\\w-])(?!${ASSIGN})`, 'control'),
        split(`^\\s*(?!(?:${[...words.definitionWords, ...words.statementWords, ...words.literalWords].map(escaped).join('|')})\\b)(${IDENT})(?=\\s+=(?!=))`, 'name'),
      ],
    },
    code: {
      patterns: [
        ...include('comment', 'string'),
        split(`(\\|>)\\s*(${IDENT}(?:[./][\\w-]+)+)`, 'operator', 'helper'),
        split(`(\\|>)\\s*(${oneOf(words.operatorWords)})(?!\\s*\\()`, 'operator', 'operatorWord'),
        split(`(\\|>)\\s*(${oneOf([...words.functions, ...words.blockTypes])})`, 'operator', 'function'),
        split(`(\\|>)\\s*(${IDENT})`, 'operator', 'helper'),
        token('constant', `(?<![\\w]|[^.]\\.)${NOTE}`),
        split(`(@)([\\w.^]+)`, 'punctuation', 'version'),
        ...include('number'),
        split(`(\\.)(?!\\.)(?:(${functions})${CALL}|(${IDENT})${CALL}|(${IDENT}))?`, 'punctuation', 'function', 'helper', 'property'),
        { include: '#declaration' },
        split(`(?<!\\w)([A-Z]\\w*)(<[^>=]*>)?\\s+(${IDENT})(?=${ASSIGN})`, 'type', ['code'], 'name'),
        split(`(?<!\\w)(${IDENT})(?=${ASSIGN})`, 'parameter'),
        token('operatorWord', `${oneOf(words.operatorWords)}(?!\\s*\\()`),
        token('control', `${oneOf(without(words.controlWords, 'max'))}|(?<!\\w)max(?![\\w-])(?!\\s*\\()`),
        token('keyword', oneOf(words.statementWords)),
        token('function', `${functions}${CALL}`),
        token('literal', oneOf(words.literalWords)),
        token('type', `(?<!\\w)[A-Z]\\w*(?:-[A-Za-z]\\w*)*${CALL}`),
        token('helper', `(?<!\\w)${IDENT}${CALL}`),
        token('constant', `${oneOf(words.scales)}|(?<!\\w)[A-G](?![\\w-])`),
        token('type', `${oneOf(words.types)}|(?<!\\w)[A-Z]\\w*(?:-[A-Za-z]\\w*)*`),
        token('name', IDENT),
        ...include('brackets', 'operator', 'punctuation'),
      ],
    },
    declaration: {
      patterns: [
        split(`(?<!\\w)(let|var)\\s+(?:(${IDENT})(<[^=]*>)?\\s+(?!${oneOf(words.operatorWords)}))?(${IDENT})`, 'definition', 'type', ['code'], 'declaration'),
        split('(?<!\\w)(type|error)\\s+([A-Z]\\w*)', 'definition', 'type'),
      ],
    },
    brackets: { patterns: [bracket('[(\\[{]')] },
    codeStatement: {
      patterns: [
        span('^\\s*(?=(?:let|var)\\s+[A-Za-z_]|\\|>)', [], LINE_END, include('code')),
        span('^\\s*(type|error)\\s+([A-Z]\\w*)', ['definition', 'type'], LINE_END, include('code')),
        span('^\\s*(import|reexport)(?=\\s*")', ['definition'], LINE_END, include('code')),
        span(`^\\s*(?:(dynamic)\\s+)?(helper)\\s+(?:(${IDENT})(<[^(]*>)?\\s+)?(${IDENT})`, ['definition', 'definition', 'type', ['code'], 'helperDeclaration'], LINE_END, include('code')),
      ],
    },

    // ---- blocks ----
    from: from(START, LINE_END),
    value: {
      patterns: [
        ...include('comment', 'string'),
        split(`(${NAME})\\s*(=)(?:\\s*([A-Za-z_./][\\w./-]*))?`, 'parameter', 'operator', 'text'),
        token('constant', `(?<![\\w./-])${NOTE}(?!-)`),
        token('version', '(?<![\\w-])(?:stable|pinned|live)@[\\d.]*'),
        split('(@)([\\w.^]+)', 'punctuation', 'version'),
        split('(?<=\\d)(/)(\\d+[dt])(?!\\w)', 'operator', 'number'),
        split(`(?<!\\w)((?:(?<![\\w)"%])[-+])?${NUMBER})(?:\\s*(${unit})|(?![\\w]|-[A-Za-z]))`, 'number', 'unit'),
        token('literal', oneOf(words.literalWords)),
        token('keyword', oneOf(words.valueWords)),
        token('constant', oneOf(words.scales)),
        { match: '\\w[\\w-]*' },
        token('punctuation', `[()\\[\\],:.]|${INNER}`),
        ...include('operator'),
      ],
    },
    // osc 1 { wave saw  level -6 dB }: a section on one line, its options one after the other
    inlineSection: {
      ...span('\\{(?=(?:[^{}]|\\{[^{}]*\\})*\\})', [], '\\}', [
        ...include('comment', 'from'),
        span(`(?:(?:(?<=\\{)|(?<=;)${AFTER_STOP})\\s*(${NAME})|(?<=\\s)(${options})(?=\\s))${expression.replaceAll('[^"#;{}]', `(?!\\s${options}\\s)[^"#;{}]`)}`, ['parameter', 'parameter'],
          `(?=\\}|;${AFTER_STOP}|\\s${options}\\s)`, include('code')),
        // the word right after an option is its value, also when it is the name of another option (type rate)
        split(`(?:(?:(?<=\\{)|(?<=;)${AFTER_STOP})\\s*(${NAME})(?!\\s*=)|(?<=\\s)(${options})(?=\\s))(\\s+[A-Za-z_][\\w-]*(?=\\s))?`, 'parameter', 'parameter', ['value']),
        ...include('inlineSection', 'value', 'punctuation'),
      ], 'punctuation'),
      beginCaptures: { 0: { name: scopes.punctuation } },
    },
    // synth lead { release 200 ms; attack 5 ms  from a.notes -> notes }: a block on one line
    inlineBlock: {
      ...span('\\{(?=(?:[^{}]|\\{(?:[^{}]|\\{[^{}]*\\})*\\})*\\})', [], '\\}', [
        ...include('comment'), from(SETTING, SETTING_END, SAME_SETTING), note(SETTING, SETTING_END),
        ...settings(SETTING, SETTING_END, expression.replaceAll('[^"#;{}]', `${SAME_SETTING}[^"#;{}]`)),
      ], 'punctuation'),
      beginCaptures: { 0: { name: scopes.punctuation } },
    },
    section: { patterns: [{ include: '#inlineSection' }, block('body')] },
    grid: {
      patterns: [
        ...include('comment', 'string'),
        split(`(?<![\\w-])(${words.gridOptions.map(escaped).join('|')})(?=\\s|$)(?:\\s+([-+]?${NUMBER})(?:\\s*(${unit}))?(?![\\w.|]))?`, 'parameter', 'number', 'unit'),
        split(`(?<![\\w-])(${IDENT})(:)`, 'parameter', 'punctuation'),
        token('operator', '(?<=\\s)\\|(?=\\s)'),
        token('text', '(?<![\\w])[\\dxXoObfFrR<>?_%+.|-]*[xXoObfFrR.|][\\dxXoObfFrR<>?_%+.|-]*(?=$|[\\s;},"#@])|@[\\w,+.-]*'),
        ...include('value'),
      ],
    },
    note: note(START, LINE_END),
    body: {
      patterns: [
        ...include('comment', 'from', 'codeStatement', 'note'),
        statement(`(${words.gridSections.join('|')})\\s*(\\{)`, ['parameter', 'punctuation'], [
          ...include('comment'),
          statement(`(${NAME})${expression}`, ['parameter'], include('code')),
          statement(`(${NAME})(?!:)`, ['parameter'], include('grid')),
          ...include('grid', 'punctuation'),
        ], '\\}', 'punctuation'),
        ...settings(START, LINE_END, expression),
      ],
    },
    header: {
      patterns: [
        ...include('comment', 'string'),
        token('version', '(?<![\\w-])(?:stable|pinned|live)@[\\d.]*'),
        split('(@)([\\w.^]+)', 'punctuation', 'version'),
        ...include('number'),
        token('keyword', oneOf(words.headerWords)),
        token('name', `(?<![\\w-])[A-Za-z_][\\w-]*`),
        token('punctuation', '[()\\[\\],:.]'),
      ],
    },
    blob: span(`^\\s*(blob)\\s+(${STRING})([^{]*)(\\{)`, ['blockType', 'text', ['header'], 'punctuation'], '\\}', [token('text', '[^}\\s][^}]*')], 'punctuation'),
    block: span(`^\\s*(?!${notBlock})(${DOTTED})(?:(@)([^\\s{]*))?\\s+(?:(${STRING})|(${NAME}))(?=[^{#]*\\{)`,
      ['blockType', 'punctuation', 'version', 'text', 'name'], `(?<=\\})|$`, [...include('inlineBlock'), block('body'), ...include('header')]),
    // a tracker block: the text of a module between source { and its brace has rules of its own (tools/tracker-grammar.mjs)
    trackerBlock: span(`^\\s*(tracker)\\s+(?:(${STRING})|(${NAME}))(?=[^{#]*\\{)`,
      ['blockType', 'text', 'name'], `(?<=\\})|$`, [...include('inlineBlock'), block('trackerSource', 'body'), ...include('header')]),
    trackerSource,
    // a header that is still typed: no name yet, or no brace
    openHeader: span(`^\\s*(${words.blockTypes.map(escaped).sort((a, b) => b.length - a.length).join('|')})(?![\\w./-])(?:\\s+(${NAME}))?`, ['blockType', 'name'], '(?<=\\})|$',
      [...include('inlineBlock'), block('body'), ...include('header')]),

    // ---- the lines outside every block ----
    song: {
      patterns: [
        span('^\\s*(composition|project)(?![\\w-])', ['keyword'], '(?<=\\})|$', include('songWords')),
        split(`^\\s*(ample)\\s+(${NUMBER})`, 'keyword', 'number'),
        span('^\\s*(features)\\s*(\\{)', ['keyword', 'punctuation'], '\\}', [
          ...include('comment', 'string', 'number'),
          token('keyword', oneOf([...words.valueWords, ...without(words.keywords, words.moduleWords)])), token('parameter', NAME), ...include('punctuation'),
        ], 'punctuation'),
        span('^\\s*(lint)(?=[\\s{])', ['keyword'], '(?<=\\})|$', [
          ...include('comment', 'string', 'number'), token('keyword', oneOf(words.keywords)), token('parameter', NAME), ...include('punctuation', 'operator'),
        ]),
        span('^\\s*(settings)\\s*(\\{)', ['keyword', 'punctuation'], '\\}', [
          ...include('comment'),
          split(`(${NAME})((?:\\.${NAME})*)\\s+(?:(${STRING})|(-?${NUMBER})(?=[\\s;}]|$)|([^\\s{};]+))`, 'parameter', ['settingKey'], 'text', 'number', 'text'),
          ...include('settingKey'),
        ], 'punctuation'),
        span('^\\s*(view)\\s*(\\{)', ['keyword', 'punctuation'], '\\}', include('viewLine'), 'punctuation'),
        span(`^\\s*(layout)\\s+(?:(${STRING})|(${NAME}))`, ['keyword', 'text', 'name'], '$', include('value')),
        span(`^\\s*(use)\\s+(${DOTTED})(?:(@)([\\w.^]*))?`, ['keyword', 'blockType', 'punctuation', 'version'], '(?<=\\})|$', [...include('inlineBlock'), block('body'), ...include('header')]),
      ],
    },
    songWords: {
      patterns: [
        ...include('comment', 'string'), block('songWords'),
        token('ampleWord', '(?<![\\w-])ample(?![\\w-])'), token('keyword', oneOf(without(words.keywords, 'ample'))), ...include('value', 'punctuation'),
      ],
    },
    settingKey: { patterns: [token('punctuation', '\\.'), token('parameter', NAME)] },
    viewLine: {
      patterns: [
        ...include('comment', 'string'), block('viewLine'), ...include('number'),
        token('keyword', oneOf([...words.viewWords, 'at', 'for'])), token('name', `(?<![\\w-])[A-Za-z_][\\w-]*`), ...include('punctuation', 'operator'),
      ],
    },
    component: {
      patterns: [
        span(`^\\s*(?:(component)|(embedded)\\s+(module)|(module)(?=.*\\sversion))\\s+(${DOTTED})`, ['keyword', 'keyword', 'keyword', 'keyword', 'blockType'], '(?<=\\})|$', [
          ...include('comment', 'string'),
          split('(?<![\\w-])(version)\\s+([\\w.^]+)', 'keyword', 'version'),
          split('(@)([\\w.^]+)', 'punctuation', 'version'),
          token('keyword', oneOf(words.componentWords)),
          block('componentLine', 'file'),
        ]),
        ...include('componentLine'),
      ],
    },
    componentLine: {
      patterns: [
        split('^\\s*(version)\\s+(?:([\\w.^]+)|("[^"]*"))', 'keyword', 'version', 'text'),
        split(`^\\s*(id)\\s*(${STRING})`, 'keyword', 'text'),
        split('^\\s*(current)(?=\\s*(?:#|$))', 'keyword'),
        span('^\\s*(requires)(?=\\s+[A-Za-z_])', ['keyword'], '$', include('code')),
        span(`^\\s*(input|output)\\s+(${IDENT})\\s*(:)`, ['keyword', 'declaration', 'punctuation'], '(?<=\\})|$', [block('portLine'), ...include('code')]),
        ...include('portLine'),
        span(`^\\s*(?:(private)\\s+)?(?:(dynamic)\\s+)?(property)\\s+(${IDENT})\\s*(:)\\s*(?:([A-Z]\\w*)(?=\\s*=))?`,
          ['keyword', 'keyword', 'keyword', 'declaration', 'punctuation', 'type'], '$', include('code')),
        span('^\\s*(process)\\s*(?=\\{)', ['keyword'], '(?<=\\})', include('code')),
        span('^\\s*(ui|deprecated|seal)\\s*(?=\\{)', ['keyword'], '(?<=\\})', [block('body')]),
        span('^\\s*(migrate)(?=\\s+(?:\\d|to\\b))', ['keyword'], '(?<=\\})|$', [
          block('body'), ...include('comment', 'string'), token('version', '\\d[\\w.^]*'), token('operator', '->'), token('name', IDENT),
        ]),
      ],
    },
    portLine: {
      patterns: [
        split(`(?:^|(?<=[{;]))\\s*(optional)(?:\\s+(true|false))?`, 'keyword', 'literal'),
        split(`(?:^|(?<=[{;\\w]))\\s*(fallback)\\s+(${IDENT})`, 'keyword', 'name'),
        ...include('comment'),
      ],
    },
    file: { patterns: include('comment', 'codeStatement', 'song', 'component', 'blob', 'trackerBlock', 'block', 'openHeader', 'stray') },
    // what is left of a line that is half typed, or that stands after a brace too many
    stray: { patterns: [split(`^\\s*${oneOf(words.topWords).replace('(?:', '(')}(?=\\s*$)`, 'keyword'), { match: '^\\s*[\\w./-]+' }, ...include('value'), token('punctuation', '[{};]')] },
  };

  return {
    $schema: 'https://raw.githubusercontent.com/martinring/tmlanguage/master/tmlanguage.json',
    name: 'AMPLE',
    scopeName: 'source.amplet',
    comment: 'Generated by tools/gen-highlighting.mjs from spec/highlighting.json. Do not edit by hand.',
    fileTypes: ['amplet', 'amplec'],
    patterns: include('file'),
    repository: { ...startsAfterComments(repository), ...trackerRules },
  };
}
