import * as source from '../../source-ignore.mjs';

const diagnostic = ({ severity, code, line, col, message }) =>
  ({ severity: { error: 1, warning: 2, info: 3 }[severity], code, message, range: { start: { line: line - 1, character: col - 1 } } });
const applied = (text, edits) => {
  const lines = text.split('\n'), offset = ({ line, character }) => lines.slice(0, line).reduce((sum, l) => sum + l.length + 1, 0) + character;
  return edits.reduce((now, e) => now.slice(0, offset(e.range.start)) + e.newText + now.slice(offset(e.range.end)), text);
};

export default {
  ignoreHere: ({ text, line, codes }) => {
    const edits = source.ignoreHereEdits(text, line - 1, codes);
    return edits.length ? applied(text, edits) : null;
  },
  key: ({ text, problem }) => source.ignoreKey(diagnostic(problem), text),
  output: ({ file, problems }) => source.checkOutput(file, problems.map(diagnostic)),
};
