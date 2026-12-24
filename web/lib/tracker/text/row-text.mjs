// The twin of src/Ample.Tracker/Text/RowText.cs: the same names, the same order of work, the same bits.
import { numInt, numText } from '../foundations/num.mjs';
import { cellTextIsEmpty, cellTextWrite } from './cell-text.mjs';
import { Word, WordKind, lexerIsHexPair, lexerIsSpace, lexerSkipSpace } from './lexer.mjs';

// One cell of a row as it is written: its channel and its columns, by word.
export class CellWords {
  // The channel from 1; 0 when it cannot be read.
  channel = 0;
  // The word with the channel.
  from = 0;
  // Behind the last word.
  to = 0;

  // Makes it.
  constructor(channel, from, to) {
    this.channel = channel;
    this.from = from;
    this.to = to;
  }
}

// A row of a pattern as it is written.
export class RowWords {
  // Its words, the bars and the comment too.
  words = null;
  // The number of the row; -1 when it cannot be read.
  row = 0;
  // The word of the comment, or -1.
  comment = 0;
  // Its cells.
  cells = [];
  // Whether it is only a star.
  star = false;

  // Makes it.
  constructor(words, row, comment) {
    this.words = words;
    this.row = row;
    this.comment = comment;
  }
}

// Cuts rows into cells and writes them.

// The words of a row. A hash sign is a comment, but as the fourth column of a cell, with two hex digits behind it, it is an effect.
export function rowTextRead(text, from, to) {
  let words = [];
  let p = lexerSkipSpace(text, from, to), inCell = -1, comment = -1;
  while (p < to) {
    let start = p;
    let c = text[p];
    if (c === '|') {
      p++;
      words.push(new Word(WordKind.Bar, start, p, '|', false));
      inCell = 0;
    } else if (c === '#' && !(inCell === 4 && lexerIsHexPair(text, p + 1, to))) {
      p = to > start && text[to - 1] === '\r' ? to - 1 : to;
      comment = words.length;
      words.push(new Word(WordKind.Comment, start, p, text.slice(start, start + (p - start)), words.length === 0));
      break;
    } else {
      while (p < to && !lexerIsSpace(text[p]) && text[p] !== '|') p++;
      words.push(new Word(WordKind.Word, start, p, text.slice(start, start + (p - start)), words.length === 0));
      inCell++;
    }

    p = lexerSkipSpace(text, p, to);
  }

  let count = comment < 0 ? words.length : comment, row = count > 0 ? numInt(words[0].value, -1) : -1;
  let made = new RowWords(words, row, comment);
  if (count === 2 && words[1].value === '*') {
    made.star = true;
    return made;
  }

  let first = 1;
  for (let i = 1; i <= count; i++) {
    if (i < count && words[i].kind !== WordKind.Bar) continue;
    if (i > first) {
      let channel = numInt(words[first].value, 0);
      made.cells.push(new CellWords(channel < 1 ? 0 : channel, first, i));
    }

    first = i + 1;
  }

  return made;
}

// The width of the numbers of the rows of a pattern.
export function rowTextRowWidth(rows) { return numText(Math.max(rows - 1, 0)).length; }

// A row as it is written, without its line end; empty when nothing is in it.
export function rowTextWrite(p, row, rowWidth, channelWidth, format) {
  let text = [];
  for (let c = 0; c < p.channels; c++) {
    let cell = cellTextWrite(p.cells[row * p.channels + c], format);
    if (cell.length === 0) continue;
    text.push(text.length === 0 ? `  ${numText(row).padStart(rowWidth)}  ` : ' | ');
    text.push(numText(c + 1).padStart(channelWidth));
    text.push(' ');
    text.push(cell);
  }

  return text.join('');
}

// The width of the widest channel number that a pattern uses.
export function rowTextChannelWidth(p) {
  let most = 0;
  for (let i = 0; i < p.cells.length; i++) {
    let c = i % p.channels + 1;
    if (c > most && !cellTextIsEmpty(p.cells[i])) most = c;
  }

  return numText(most).length;
}
