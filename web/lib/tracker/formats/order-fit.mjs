// The twin of src/Ample.Tracker/Formats/OrderFit.cs: the same names, the same order of work, the same bits.
import { FormatRules } from './format-rules.mjs';
import { TrackerEffect, emptyCell } from '../model/cell.mjs';
import { TrackerFormat, trackerPlace } from '../model/enums.mjs';
import { TrackerSequenceK, trackerPattern } from '../model/pattern.mjs';

// Makes the order list and the patterns of a song into ones that a format holds: marks and places that it does not have are taken out,
// patterns of another length are cut and filled up, and every jump keeps going to the same place.
export class OrderFit {
  rules = null;
  d = null;
  losses = null;
  name = null;
  skipsMissing = false;

  // A fit for one song in a draft.
  constructor(rules, d, skipsMissing, losses) {
    this.rules = rules;
    this.d = d;
    this.skipsMissing = skipsMissing;
    this.losses = losses;
    this.name = FormatRules.of(rules.format).name;
  }

  get hasMarks() { return this.rules.format === TrackerFormat.S3m || this.rules.format === TrackerFormat.It; }

  static isPattern(order) { return order < TrackerSequenceK.Skip; }

  run() {
    this.missing();
    if (!this.hasMarks) this.marks();
    while (this.d.orders.length > 0
      && this.d.orders[this.d.orders.length - 1] === TrackerSequenceK.End) this.d.orders.splice(this.d.orders.length - 1, 1);
    if (this.rules.format === TrackerFormat.Mod || this.rules.format === TrackerFormat.Xm) {
      if (this.d.orders.length === 0) this.d.orders.push(0);
      if (this.d.patterns.length === 0) this.d.patterns.push(this.blank(64));
    }

    this.rows();
    if (this.d.restart >= this.d.orders.length) this.d.restart = 0;
  }

  // An empty pattern.
  blank(rows) { return trackerPattern(rows, this.width, [...new Array(rows * this.width).fill(emptyCell)]); }

  get width() { return this.d.patterns.length > 0 ? this.d.patterns[0].channels : Math.max(1, this.d.channels.length); }

  // ---- Orders ----

  // An order of a pattern that is not there means another thing in the two families.
  missing() {
    let skips = this.rules.format === TrackerFormat.Mod || this.rules.format === TrackerFormat.S3m;
    let blank = -1, count = this.d.patterns.length;
    for (let i = 0; i < this.d.orders.length; i++) {
      if (!OrderFit.isPattern(this.d.orders[i]) || this.d.orders[i] < count) continue;
      if (this.skipsMissing && (!skips || this.rules.format === TrackerFormat.Mod)) {
        this.d.orders[i] = TrackerSequenceK.Skip;
      } else if (!this.skipsMissing && skips) {
        if (blank < 0) {
          blank = this.d.patterns.length;
          this.d.patterns.push(this.blank(64));
        }

        this.d.orders[i] = (blank & 65535);
      } else if (this.d.orders[i] > this.highest && count <= this.highest) {
        this.d.orders[i] = (this.highest & 65535);
      }
    }
  }

  // The highest number of a pattern that the order list of a format can hold: any pattern that is not there will do for another.
  get highest() { return this.hasMarks ? 253 : 255; }

  // MOD and XM have patterns only: skip marks go, and so does all that stands behind the end mark.
  marks() {
    let end = this.d.orders.indexOf(TrackerSequenceK.End);
    if (end < 0) end = this.d.orders.length;
    let behind = false;
    for (let i = end; i < this.d.orders.length; i++) behind |= OrderFit.isPattern(this.d.orders[i]);
    let moved = new Int32Array(this.d.orders.length);
    let kept = [];
    for (let i = 0; i < this.d.orders.length; i++) {
      moved[i] = kept.length;
      if (i < end && OrderFit.isPattern(this.d.orders[i])) kept.push(this.d.orders[i]);
    }

    if (kept.length === this.d.orders.length) return;
    if (behind) {
      let reached = this.d.restart > end;
      for (const p of this.d.patterns) {
        for (const c of p.cells) {
          if (c.effect === TrackerEffect.PositionJump && c.param > end) reached = true;
        }
      }

      this.losses.add(`The orders behind an end mark: ${this.name} has no such mark, so they are left out.`, trackerPlace(undefined,
        undefined, undefined, undefined, undefined, 0, end), reached);
    }

    this.remap(moved, kept.length);
    this.d.orders.length = 0;
    this.d.orders.push(...kept);
  }

  // Jumps and the restart place go to where their order went.
  remap(moved, count) {
    for (let p = 0; p < this.d.patterns.length; p++) {
      let old = this.d.patterns[p];
      let cells = null;
      for (let i = 0; i < old.cells.length; i++) {
        if (old.cells[i].effect !== TrackerEffect.PositionJump) continue;
        let to = old.cells[i].param < moved.length ? moved[old.cells[i].param] : Math.min(255, count);
        if (to === old.cells[i].param) continue;
        if (cells === null) cells = [...old.cells];
        cells[i] = ({ ...old.cells[i], param: (Math.min(to, 255) & 65535) });
      }

      if (cells !== null) this.d.patterns[p] = ({ ...old, cells: [...cells] });
    }

    this.d.restart = this.d.restart < moved.length ? moved[this.d.restart] : 0;
  }

  // ---- Rows ----

  pieces(p) { return Math.max(1, Math.trunc((p.rows + this.rules.highRows - 1) / this.rules.highRows)); }

  static leaves(p, row) {
    for (let c = 0; c < p.channels; c++) {
      if (p.cells[row * p.channels + c].effect === TrackerEffect.PatternBreak
        || p.cells[row * p.channels + c].effect === TrackerEffect.PositionJump) return true;
    }

    return false;
  }

  // Whether a pattern of more than one piece is left before its last piece: such a pattern needs its own way out for every order.
  leavesEarly(p) {
    let last = (this.pieces(p) - 1) * this.rules.highRows;
    for (let row = 0; row < last; row++) {
      if (OrderFit.leaves(p, row)) return true;
    }

    return false;
  }

  rows() {
    let any = false;
    for (const p of this.d.patterns) any |= p.rows < this.rules.lowRows || p.rows > this.rules.highRows;
    if (!any) return;
    let old = [...this.d.patterns];
    let orders = [...this.d.orders];
    let moved = new Int32Array(orders.length);
    let count = 0;
    for (let i = 0; i < orders.length; i++) {
      moved[i] = count;
      count += OrderFit.isPattern(orders[i]) && orders[i] < old.length ? this.pieces(old[orders[i]]) : 1;
    }

    let restart = this.d.restart < moved.length ? moved[this.d.restart] : 0;
    this.remap(moved, count);
    old = [...this.d.patterns];
    this.d.patterns.length = 0;
    let first = new Int32Array(old.length);
    for (let p = 0; p < old.length; p++) {
      first[p] = this.d.patterns.length;
      this.cut(old[p], p);
    }

    let clean = [...this.d.patterns];
    this.d.orders.length = 0;
    let used = new Array(old.length).fill(false);
    for (let i = 0; i < orders.length; i++) {
      if (!OrderFit.isPattern(orders[i]) || orders[i] >= old.length) {
        this.d.orders.push(orders[i]);
        continue;
      }

      let p = orders[i], from = first[p], pieces = this.pieces(old[p]);
      if (pieces > 1 && this.leavesEarly(old[p])) {
        if (used[p]) {
          from = this.d.patterns.length;
          for (let k = 0; k < pieces; k++) this.d.patterns.push(clean[first[p] + k]);
        }

        used[p] = true;
        this.waysOut(from, pieces, i + 1 < moved.length ? moved[i + 1] : restart, p, old[p]);
      }

      for (let k = 0; k < pieces; k++) this.d.orders.push(((from + k) & 65535));
    }
  }

  // One pattern as pieces of the rows that the format has; the last one is filled up and left where the pattern ended.
  cut(p, number) {
    if (p.rows >= this.rules.lowRows && p.rows <= this.rules.highRows) {
      this.d.patterns.push(p);
      return;
    }

    let rows = this.rules.lowRows === this.rules.highRows ? `${this.rules.lowRows} rows`
      : `${this.rules.lowRows} to ${this.rules.highRows} rows`;
    this.losses.add(`Patterns of another length: ${this.name} (${this.rules.flavour}) has ${rows}, so they are cut in pieces or filled up with rows that are not played.`,
      trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, number), false);
    this.loopsAcross(p, number);
    for (let at = 0; at < p.rows; at += this.rules.highRows) {
      let size = Math.min(this.rules.highRows, p.rows - at), whole = Math.max(size, this.rules.lowRows);
      let cells = new Array(whole * p.channels).fill(emptyCell);
      for (let i = 0; i < size * p.channels; i++) cells[i] = p.cells[at * p.channels + i];
      let piece = trackerPattern(whole, p.channels, [...cells], { name: at === 0 ? p.name : '', color: p.color,
        rowsPerBeat: p.rowsPerBeat, rowsPerMeasure: p.rowsPerMeasure });
      if (whole > size && !OrderFit.leaves(piece, size - 1)) piece = this.leaveAt(piece, size - 1, number);
      this.d.patterns.push(piece);
    }
  }

  leaveAt(p, row, number) {
    let at = OrderFit.free(p, row, p.channels);
    if (at < 0) {
      this.losses.refuse(`Pattern ${number} has no free effect in row ${row}, so it cannot be left there; ${this.name} has only longer patterns.`,
        trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, number, row));
      return p;
    }

    return OrderFit.with(p, at, TrackerEffect.PatternBreak, 0);
  }

  // The first cell of a row, before a channel, that has no effect; -1 when there is none.
  static free(p, row, before) {
    for (let c = 0; c < before; c++) {
      if (p.cells[row * p.channels + c].effect === TrackerEffect.None) return row * p.channels + c;
    }

    return -1;
  }

  static with(p, at, effect, param) { return ({ ...p, cells: p.cells.with(at, ({ ...p.cells[at], effect, param: (param & 65535) })) }); }

  // A pattern loop has to begin and end in one piece.
  loopsAcross(p, number) {
    let start = new Int32Array(p.channels);
    for (let i = 0; i < p.cells.length; i++) {
      let c = p.cells[i];
      let kind = c.effect === TrackerEffect.ModExtended ? 6 : c.effect === TrackerEffect.S3mExtended ? 11 : -1,
        row = Math.trunc(i / p.channels), channel = i % p.channels;
      if (c.param >> 4 !== kind) continue;
      if ((c.param & 15) === 0) start[channel] = row;
      else if (Math.trunc(start[channel] / this.rules.highRows) !== Math.trunc(row / this.rules.highRows)) {
        this.losses.add('Pattern loops that begin in another piece of a pattern than they end: they go back to the first row of the last piece.',
          trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, number, row, channel + 1), true);
      }
    }
  }

  // In the pieces before the last one a break has to jump over the pieces that are left.
  waysOut(from, pieces, next, number, whole) {
    for (let k = 0; k < pieces - 1; k++) {
      for (let row = 0; row < this.rules.highRows; row++) {
        if (OrderFit.leaves(whole, k * this.rules.highRows + row)) {
          this.d.patterns[from + k] = this.jump(this.d.patterns[from + k], row, next, trackerPlace(undefined, undefined, undefined,
            undefined, undefined, undefined, undefined, number, k * this.rules.highRows + row), true);
        }
      }
    }
  }

  // A row that is left with a break is left for a given order; nothing changes when it has a jump of its own.
  jump(p, row, order, place, refuse) {
    let leave = -1;
    for (let c = 0; c < p.channels; c++) {
      let cell = p.cells[row * p.channels + c];
      if (cell.effect === TrackerEffect.PositionJump) return p;
      if (cell.effect === TrackerEffect.PatternBreak) leave = c;
    }

    if (order > 255) {
      this.losses.refuse(`Order ${order} is over 255, where a jump of ${this.name} cannot go.`, place);
      return p;
    }

    // A break to the first row and a jump do the same. To another row both are needed, the jump first, because in ProTracker it
    // sets the row back to 0.
    if (leave >= 0 && p.cells[row * p.channels + leave].param === 0) return OrderFit.with(p, row * p.channels + leave,
      TrackerEffect.PositionJump, order);
    let at = OrderFit.free(p, row, leave < 0 ? p.channels : leave);
    if (at < 0 && this.rules.format !== TrackerFormat.Mod) at = OrderFit.free(p, row, p.channels);
    if (at >= 0) return OrderFit.with(p, at, TrackerEffect.PositionJump, order);
    let what = `Row ${place.row} of pattern ${place.pattern} has no free effect for a jump to order ${order}`;
    if (refuse) {
      this.losses.refuse(`${what}, which is needed because ${this.name} has shorter patterns.`, place);
    } else this.losses.add(`${what}: the song goes back to its start.`, place, true);
    return p;
  }

  // ---- What the head of the file has no place for ----

  // A copy of the pattern of an order when another order plays it too, so that this one can be changed.
  alone(order) {
    let uses = 0;
    for (const o of this.d.orders) {
      if (o === this.d.orders[order]) uses++;
    }

    if (uses < 2) return;
    this.d.patterns.push(this.d.patterns[this.d.orders[order]]);
    this.d.orders[order] = ((this.d.patterns.length - 1) & 65535);
  }

  // Writes the restart place as a jump at the end of the song, for a format that has no field for it.
  writeRestart() {
    if (this.d.restart === 0) return;
    let order = this.d.orders.indexOf(TrackerSequenceK.End) - 1, target = this.d.restart;
    if (order < 0) order = this.d.orders.length - 1;
    while (order >= 0 && (!OrderFit.isPattern(this.d.orders[order]) || this.d.orders[order] >= this.d.patterns.length)) order--;
    this.d.restart = 0;
    if (order < 0) return;
    this.alone(order);
    let number = this.d.orders[order], row = 0;
    let p = this.d.patterns[number];
    while (row < p.rows - 1 && !OrderFit.leaves(p, row)) row++;
    this.d.patterns[number] = this.jump(p, row, target, trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined,
      order, number, row), false);
  }

  // Writes a value of the start of the song as an effect in its first row, for a format whose head does not have it.
  writeStart(effect, param) {
    let order = 0;
    while (order < this.d.orders.length && (!OrderFit.isPattern(this.d.orders[order])
      || this.d.orders[order] >= this.d.patterns.length)) order++;
    if (order === this.d.orders.length) return true;
    let p = this.d.patterns[this.d.orders[order]];
    for (let c = 0; c < p.channels; c++) {
      if (p.cells[c].effect === effect && (effect === TrackerEffect.GlobalVolume
        || effect === TrackerEffect.Tempo || p.cells[c].param !== 0)) return true;
    }

    if (OrderFit.free(p, 0, p.channels) < 0) return false;
    this.alone(order);
    let number = this.d.orders[order];
    this.d.patterns[number] = OrderFit.with(this.d.patterns[number], OrderFit.free(p, 0, p.channels), effect, param);
    return true;
  }
}
