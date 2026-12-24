// The twin of src/Ample.Tracker/Editing/TextUpdater.cs: the same names, the same order of work, the same bits.
import { addTo, same } from '../base.mjs';
import { PatternUpdater } from './pattern-updater.mjs';
import { PatchList, sectionLinesWithComments } from './section-lines.mjs';
import { Statements, statementsChunkLines, statementsFirst, statementsIsAway, statementsLast, statementsLines, statementsOnce, statementsPluginAt, statementsSameChunk, statementsSameNumbered, statementsSameOnce, statementsSong, statementsSongChanges, statementsValueOf } from './statements.mjs';
import { TrackerPlaceK, TrackerSeverity } from '../model/enums.mjs';
import { lexerIsSpace, lexerLineEnd, lexerSkipSpace, lexerWords } from '../text/lexer.mjs';

// Makes the changes of a text that turn it into the text of a changed module: only statements and rows that say something else get a
// change, and their comments stay.
export class TextUpdater {
  state = null;
  forced = null;
  map = null;
  before = null;
  after = null;
  text = null;
  newline = null;
  patches = new PatchList();
  opened = new Set();

  // Makes it; the statements in forced are written again whatever they said.
  constructor(state, forced) {
    this.state = state;
    this.forced = forced;
    this.map = state.reading.map;
    this.before = state.before;
    this.after = state.now;
    this.text = this.map.text;
    let first = this.text.indexOf('\n');
    this.newline = first > 0 && this.text[first - 1] === '\r' ? '\r\n' : '\n';
  }

  // The changes; null when two of them are about the same characters, or the command is refused.
  make() {
    for (const kind of Statements.Single) {
      if (this.forced.has(kind) || !statementsSameOnce(this.before, this.after, kind)) this.once(kind);
    }

    this.song();
    for (const kind of Statements.Numbered) this.numbered(kind);
    for (let i = 0; i < Math.max(this.before.extras.length, this.after.extras.length); i++) {
      if (this.forced.has(`chunk ${i}`) || !statementsSameChunk(this.before, this.after, i)) this.chunk(i);
    }

    return this.state.refused ? null : this.patches.sorted();
  }

  // Refuses when a statement that has to change has an error: what it says is not known.
  isGood(s) {
    for (const i of s.result.issues) {
      if (i.severity !== TrackerSeverity.Error || i.code === 'AMP7015') continue;
      let line = s.line + i.place.line;
      this.state.refuse('AMP7092', `Line ${line} has an error that has to be repaired first: ${i.message}`, ({ ...i.place, line }));
      return false;
    }

    return true;
  }

  once(kind) {
    let lines = statementsOnce(this.after, kind);
    let written = false;
    for (const s of this.map.sections) {
      if (s.keyword !== kind || !this.isGood(s)) continue;
      if (written || lines.length === 0) this.remove(s);
      else this.rewrite(s, lines);
      written = true;
    }

    if (!written && lines.length > 0) this.insert(kind, 0, lines);
  }

  chunk(index) {
    let i = 0;
    for (const s of this.map.sections) {
      if (s.keyword !== 'chunk') continue;
      if (i === index) {
        let kept = index < this.before.extras.length && index < this.after.extras.length && same(this.before.extras[index].data,
          this.after.extras[index].data);
        let now = statementsChunkLines(this.after, index, kept ? s.result.dataPath : '');
        if (!this.isGood(s)) return;
        if (now.length === 0) this.remove(s);
        else this.rewrite(s, now);
        return;
      }

      i++;
    }

    let lines = statementsChunkLines(this.after, index, '');
    if (lines.length > 0) this.insert('chunk', index, lines);
  }

  // The values of the song stand anywhere, some on one line: each value is changed where it is.
  song() {
    let keys = statementsSongChanges(this.before, this.after);
    let now = statementsSong(this.after);
    for (const f of this.forced) {
      if (f.startsWith('song ') && !keys.includes(f.slice(5, 5 + (f.length - 5)))) keys.push(f.slice(5, 5 + (f.length - 5)));
    }

    if (keys.length === 0) return;
    let found = new Set();
    for (const s of this.map.sections) {
      if (s.result.kind === 'song') this.values(s, keys, now, found);
    }

    let line = '';
    for (const key of keys) {
      let value = statementsValueOf(now, key);
      if (value.length > 0 && !found.has(key)) line += (line.length > 0 ? '  ' : '') + key + ' ' + value;
    }

    if (line.length > 0) this.insert('song', 0, [line]);
  }

  // The values of one line of the song.
  values(s, keys, now, found) {
    let words = lexerWords(s.text, 0, s.text.length);
    let gone = [], away = [];
    let kept = 0;
    for (let i = 0; i + 1 < words.length; i += 2) {
      let key = words[i].value === 'sample-gain' ? 'mix' : words[i].value;
      let both = key === 'highlight';
      if (both ? !keys.includes('rows-per-beat') && !keys.includes('rows-per-measure') : !keys.includes(key)) {
        kept++;
        continue;
      }

      if (!this.isGood(s)) return;
      let value = both ? `${this.after.profile.rowsPerBeat}/${this.after.profile.rowsPerMeasure}` : statementsValueOf(now, key);
      addTo(found, both ? 'rows-per-beat' : key);
      if (both) addTo(found, 'rows-per-measure');
      if (value.length > 0) {
        kept++;
        this.patches.put(s.start + words[i + 1].start, words[i + 1].end - words[i + 1].start, value);
        continue;
      }

      gone.push(words[i]);
      away.push(words[i + 1]);
    }

    if (kept === 0 && gone.length > 0) {
      this.remove(s);
      return;
    }

    let behind = -1;
    for (let i = 0; i < gone.length; i++) {
      let from = gone[i].start, to = lexerSkipSpace(s.text, away[i].end, s.text.length);
      if (to === s.text.length && behind !== from) while (from > 0 && lexerIsSpace(s.text[from - 1])) from--;
      behind = to;
      this.patches.put(s.start + from, to - from, '');
    }
  }

  numbered(kind) {
    let first = statementsFirst(kind), last = statementsLast(this.after, kind);
    let had = new Set();
    for (let n = first; n <= statementsLast(this.before, kind) && !this.state.refused; n++) {
      let to = this.state.moved(kind === 'raw-periods' ? 'pattern' : kind, n);
      if (to >= first && to <= last) {
        addTo(had, to);
        this.update(kind, n, to);
        continue;
      }

      let s = this.map.find(kind, n);
      if (s !== null) this.remove(s);
    }

    for (let n = first; n <= last && !this.state.refused; n++) {
      if (!had.has(n)) this.update(kind, first - 1, n);
    }
  }

  // A statement had one number, or none, and has another one now.
  update(kind, from, to) {
    let s = from < statementsFirst(kind) ? null : this.map.find(kind, from);
    let force = this.forced.has(`${kind} ${to}`);
    if (!force && statementsSameNumbered(this.before, from, this.after, to, kind)) {
      if (s !== null && from !== to && this.isGood(s)) this.renumber(s, to);
      return;
    }

    if (kind === 'pattern' && s !== null && !force && this.after.patterns[to].exists) {
      if (!this.isGood(s)) return;
      let rows = new PatternUpdater(s, this.before.patterns[from], this.after.patterns[to], this.before.profile.format,
        this.after.profile.format, this.patches, this.newline);
      if (rows.canRows) {
        rows.head(from, to);
        rows.rows();
        return;
      }
    }

    let path = '';
    let hash = false;
    if (s !== null && kind === 'plugin' && from === to && s.result.dataPath.length > 0) {
      let old = statementsPluginAt(this.before, from), now = statementsPluginAt(this.after, to);
      if (old !== null && now !== null && same(old.data, now.data)) path = s.result.dataPath;
    }

    if (kind === 'sample') {
      let now = this.after.samples[to - 1];
      if (statementsIsAway(now) && !this.state.sounds.has(to)) {
        this.state.refuse('AMP7092', `The sound of sample ${to} was not read, so its line cannot be written again.`, TrackerPlaceK.None);
        return;
      }

      hash = s !== null && s.result.sample !== null && s.result.sample.hash.length > 0 && s.result.sample.path === now.textPath;
    }

    let lines = statementsLines(this.after, kind, to, to, path, hash);
    if (s === null) {
      if (lines.length > 0) this.insert(kind, to, lines);
    } else if (!this.isGood(s)) {
      return;
    } else if (lines.length === 0) {
      this.remove(s);
    } else {
      this.rewrite(s, lines);
    }
  }

  renumber(s, number) {
    let at = s.result.at;
    this.patches.put(s.start + at.start, at.end - at.start, `${number}`);
  }

  // The lines of a statement take the place of the old ones; lines that are the same at both ends get no change.
  rewrite(s, lines) {
    let made = sectionLinesWithComments(lines, s.text, s.keyword === 'pattern');
    let indent = this.text.slice(s.start - s.indent, s.start - s.indent + s.indent);
    let old = s.text.split('\n');
    let head = 0, tail = 0, most = Math.min(old.length, made.length);
    for (let i = 1; i < made.length; i++) made[i] = indent + made[i];
    while (head < most && made[head] === TextUpdater.bare(old[head])) head++;
    if (head === made.length && head === old.length) return;
    while (tail < most - head && made[made.length - tail - 1] === TextUpdater.bare(old[old.length - tail - 1])) tail++;
    let from = 0;
    for (let i = 0; i < head; i++) from += old[i].length + 1;
    let to = from;
    for (let i = head; i < old.length - tail; i++) to += old[i].length + 1;
    let between = '';
    for (let i = head; i < made.length - tail; i++) between += made[i] + this.newline;
    if (tail === 0) {
      // The last line has no line end in the statement.
      if (between.length > 0) between = between.slice(0, between.length - this.newline.length);
      to = s.text.length;
      if (from > to) {
        from = to;
        between = this.newline + between;
      } else if (between.length === 0 && from > 0) {
        from = s.text[from - 1] === '\n' ? from - 1 : from;
        if (from > 0 && s.text[from - 1] === '\r') from--;
      }
    }

    if (to > from || between.length > 0) this.patches.put(s.start + from, to - from, between);
  }

  static bare(line) { return line.length > 0 && line[line.length - 1] === '\r' ? line.slice(0, line.length - 1) : line; }

  isEmptyLine(at) { return at >= this.text.length || lexerSkipSpace(this.text, at, lexerLineEnd(this.text,
    at)) === lexerLineEnd(this.text, at); }

  // Takes a statement out with its lines, and one of two empty lines around it.
  remove(s) {
    let from = s.start - s.indent, to = Math.min(this.text.length, lexerLineEnd(this.text, s.end) + 1);
    let above = from === 0 || (from > 1 && this.isEmptyLine(this.text.lastIndexOf('\n', from - 2) + 1));
    if (above && to < this.text.length && this.isEmptyLine(to)) to = Math.min(this.text.length, lexerLineEnd(this.text, to) + 1);
    this.patches.put(from, to - from, '');
  }

  // The statement that a new one comes behind: the one of the same kind with the nearest lower number, the last one of its kind, or
  // the last one of the kinds before it.
  anchor(kind, number) {
    let near = null, same = null, other = null;
    let best = -1, place = Statements.Kinds.indexOf(kind);
    for (const s of this.map.sections) {
      let of = s.result.kind;
      if (of === kind) {
        same = s;
        let n = s.result.number < 0 ? -1 : this.state.moved(kind === 'raw-periods' ? 'pattern' : kind, s.result.number);
        if (n < number && n > best) {
          best = n;
          near = s;
        }
      } else if (Statements.Kinds.indexOf(of) < place) {
        other = s;
      }
    }

    return near ?? (same ?? other);
  }

  insert(kind, number, lines) {
    let anchor = this.anchor(kind, number);
    let end = anchor === null ? 0 : lexerLineEnd(this.text, anchor.end), at = anchor === null ? 0 : Math.min(this.text.length, end + 1);
    let open = anchor !== null && end === this.text.length;
    let line = kind === 'title' || kind === 'artist' || kind === 'made-with'
      || kind === 'origin' || kind === 'format' || kind === 'profile'
      || kind === 'song' || kind === 'flags' || (anchor !== null
      && anchor.result.kind === kind && (kind === 'channel' || kind === 'sample' || kind === 'sequence'));
    let made = '';
    if (!line && anchor !== null && (!(kind === 'channel' || kind === 'sample' || kind === 'sequence') || addTo(this.opened,
      `${kind} ${at}`))) made = this.newline;
    for (const l of lines) made += l + this.newline;
    if (open) made = this.newline + made.slice(0, made.length - this.newline.length);
    this.patches.put(at, 0, made);
  }
}
