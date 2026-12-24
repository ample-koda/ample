// The twin of src/Ample.Tracker/Text/TextSplit.cs: the same names, the same order of work, the same bits.
import { lexerCountLines, lexerLineEnd, lexerSections } from './lexer.mjs';

// Cuts a text into statements; those that did not change since an earlier reading are taken over.

// How many characters at the start of two texts are the same.
export function textSplitSameHead(a, b) {
  const most = Math.min(a.length, b.length);
  let at = 0;
  for (let step = 4096; step > 0; step = Math.trunc(step / 16)) {
    while (at + step <= most && a.slice(at, at + step) === b.slice(at, at + step)) at += step;
  }
  return at;
}

// How many characters at the end of two texts are the same, at most a number.
export function textSplitSameTail(a, b, most) {
  let at = 0;
  for (let step = 4096; step > 0; step = Math.trunc(step / 16)) {
    while (at + step <= most && a.slice(a.length - at - step, a.length - at) === b.slice(b.length - at - step, b.length - at)) at += step;
  }
  return at;
}

// The statements of a text.
export function textSplitCut(text, before) {
  let found = [];
  if (before === null) {
    lexerSections(text, 0, 1, [], found);
    return found;
  }

  let old = before.text;
  let sections = before.sections;
  let head = textSplitSameHead(old, text), tail = textSplitSameTail(old, text, Math.min(old.length, text.length) - head), from = 0,
    line = 1, next = 0;
  while (next < sections.length && sections[next].closed && lexerLineEnd(old, sections[next].end) < head) next++;
  if (next > 0) {
    let last = sections[next - 1];
    from = Math.min(lexerLineEnd(text, last.end) + 1, text.length);
    line = last.line + last.lines;
    for (let i = 0; i < next; i++) found.push(sections[i]);
  }

  // A statement that starts in the part that is the same at the end can be taken over, when the reading comes to the start of its line
  // with no brace open.
  let by = text.length - old.length, first = sections.length;
  while (first > next && textSplitLineStart(old, sections[first - 1].start) > old.length - tail) first--;
  let stops = new Int32Array(sections.length - first);
  for (let i = 0; i < stops.length; i++) stops[i] = textSplitLineStart(old, sections[first + i].start) + by;
  let stop = lexerSections(text, from, line, stops, found);
  if (stop < 0) return found;
  let kept = first + stops.indexOf(stop), nowLine = textSplitLineOf(text, found, stop);
  for (let i = kept; i < sections.length; i++) found.push(sections[i].moved(by, nowLine - sections[kept].line));
  return found;
}

export function textSplitLineStart(text, at) { return at === 0 ? 0 : text.lastIndexOf('\n', at - 1) + 1; }

// The line of a place behind the last statement that was found.
export function textSplitLineOf(text, found, at) {
  if (found.length === 0) return 1 + lexerCountLines(text, 0, at);
  let last = found[found.length - 1];
  return last.line + lexerCountLines(text, last.start, at);
}
