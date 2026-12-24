// The twin of src/Ample.Tracker/Playing/PluginChase.cs: the same names, the same order of work, the same bits.
import { TrackerPluginEventKind, trackerPluginEvent } from './plugin-contract.mjs';

// What the rows before the first one leave in the plugins when a song starts in the middle: the last value of every parameter,
// controller, program, bend and pressure, in the order in which they came. It stands in for the plugins of the machine while these
// rows are walked without sound. Notes are not in it: what sounded before the first row is missing. Neither are other MIDI messages:
// one of a macro may do more than set a value.
export class PluginChase {
  // A Map keeps the order in which its keys came.
  last = new Map();

  // The slot and the event of every value, the oldest first.
  events = [];

  // As in PluginRack: the values, the dry parts and the programs of all slots.
  values = new Float64Array(0);
  dry = new Float64Array(0);
  programs = new Int32Array(0);

  // Where the waves are, by place; empty for another effect.
  memory = [];
  marks = [];

  exact = true;

  has() { return true; }

  latency() { return 0; }

  send(slot, e) {
    let key = PluginChase.keyOf(slot, e);
    if (key < 0) return;
    let b = e.b, had = this.last.get(key);

    // a program without a bank stays in the bank that was chosen before it
    if (e.kind === TrackerPluginEventKind.ProgramChange && b < 0 && had !== undefined) b = had.event.b;
    this.last.delete(key);
    this.last.set(key, { slot, event: trackerPluginEvent(0, e.kind, e.channel, e.a, b, e.value) });
  }

  process(slot, input, output) { output.fill(0); }

  reset() { }

  saveState() { return null; }

  restoreState() { return false; }

  // The bend of a slot is that of a note, which is not there after the start.
  forgetBend(slot, channel) {
    this.last.delete(PluginChase.keyOf(slot, trackerPluginEvent(0, TrackerPluginEventKind.Bend, channel, 0, 0, 0)));
  }

  // Puts the values in their order; nothing comes after this.
  close() {
    this.events = [...this.last.values()];
    this.last.clear();
  }

  // Whether two starts leave the same behind.
  static same(a, b) {
    if (a === null || b === null) return a === null && b === null;
    if (a.events.length !== b.events.length || !PluginChase.sameList(a.values, b.values) || !PluginChase.sameList(a.dry, b.dry)
      || !PluginChase.sameList(a.programs, b.programs)) return false;
    for (let i = 0; i < a.events.length; i++) {
      let one = a.events[i].event, two = b.events[i].event;
      if (a.events[i].slot !== b.events[i].slot || one.kind !== two.kind || one.channel !== two.channel || one.a !== two.a
        || one.b !== two.b || one.value !== two.value) return false;
    }

    for (let i = 0; i < a.memory.length; i++) {
      if (!PluginChase.sameList(a.memory[i], b.memory[i]) || !PluginChase.sameList(a.marks[i], b.marks[i])) return false;
    }

    return true;
  }

  static keyOf(slot, e) {
    let kind = (slot * 16 + e.kind) * 32 + e.channel;
    switch (e.kind) {
      case TrackerPluginEventKind.Parameter:
      case TrackerPluginEventKind.Controller:
        return kind * 65536 + e.a;
      case TrackerPluginEventKind.ProgramChange:
      case TrackerPluginEventKind.Bend:
        return kind * 65536;
      case TrackerPluginEventKind.RawMidi:
        // the pressure of a whole channel is a value too
        return e.b === 2 && e.value === 1 && (e.a & 0xF0) === 0xD0 ? kind * 65536 + (e.a & 15) : -1;
      default:
        return -1;
    }
  }

  static sameList(a, b) {
    if (a.length !== b.length) return false;
    for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return false;
    return true;
  }
}
