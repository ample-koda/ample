// The twin of src/Ample.Tracker/Playing/PluginRack.cs,
// src/Ample.Tracker/Playing/PluginRack.Mixing.cs,
// src/Ample.Tracker/Playing/PluginRack.State.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/plugins/PlugInterface.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
// After OpenMPT soundlib/plugins/PlugInterface.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { Quirk } from '../model/quirk.mjs';
import { BuiltIn, BuiltInKind } from './built-in.mjs';
import { dataWordsFloat, dataWordsInt } from './data-words.mjs';
import { levelsInPlugins, levelsOfPlugins } from './levels.mjs';
import { TrackerPluginEventKind, trackerPluginEvent } from './plugin-contract.mjs';

// The plugin slots of a module: the effects that are built in, those of the machine, the order in which they run and how their sound joins
// the rest. What a tick asks of them waits here until its frames are made.
export class PluginRack {
  // where the sound of a slot goes: another place, or Count for the sum; and what a slot of the master takes in first, -1 for nothing
  goal = null;
  gather = null;
  // delay lines that make up for slow plugins: the voices of every slot, the voices of the sum, the result of every slot, and what a
  // slot of the master takes in
  delays = null;
  delayAt = null;
  // the dry sound of a slow plugin waits for the wet one
  dryDelays = null;
  dryAt = null;
  // The frames of one call to a plugin of the machine.
  static quantum = 512;
  static parameters = 1000;
  static mostEvents = 2048;
  static heldWords = 64;
  // The event that sets the dry part, next to the numbers of the parameters.
  static dryEvent = -1;
  static tickEvent = -2;
  // How many slots there are.
  count = 0;
  // True when a plugin of the machine plays: then the song is made in blocks of Quantum.
  hasHost = false;
  // True when an effect or a plugin really plays.
  sounds = false;
  // True when a built-in effect plays.
  hasBuiltIn = false;
  // How many frames the sound comes later than it was asked for, through the slowest way.
  latency = 0;
  // Where voices of a slot are added, left and right, per place in the row of slots.
  busL = null;
  busR = null;
  // The effects, by place.
  effects = null;
  // The last known values: 1000 per slot, or -1.
  values = null;
  // The dry parts.
  dry = null;
  // The notes that a plugin still holds: 16 channels of 128, as bits.
  held = null;
  // The program and the bank (times 256) that every channel of every slot has, both from 1; 0 is not known.
  programs = null;
  unchosen = 0;
  slots = null;
  placeOfField = new Int32Array(256);
  host = null;
  hosted = null;
  output = null;
  gain = null;
  mode = null;
  wide = null;
  inside = 0;
  mixedDry = null;
  tickRate = 0;
  // what waits: place, offset, parameter, value
  eventPlace = new Int32Array(PluginRack.mostEvents);
  eventAt = new Int32Array(PluginRack.mostEvents);
  eventWhat = new Int32Array(PluginRack.mostEvents);
  eventValue = new Float64Array(PluginRack.mostEvents);
  waiting = 0;
  // The offset in the block that is being made; the engine's tick starts there.
  offset = 0;
  wetL = new Float64Array(PluginRack.quantum);
  wetR = new Float64Array(PluginRack.quantum);
  given = new Float32Array(PluginRack.quantum * 2);
  taken = new Float32Array(PluginRack.quantum * 2);

  // The way of the sound through the slots, in their order. A slot of the master takes in all that was mixed until then, and what comes out
  // is the new mix: a later slot is added behind it. Every buffer that is taken over starts anew, so it counts as another place in time.
  measureLatency() {
    let late = new Int32Array(this.count * 2 + 1), now = new Int32Array(this.count + 1), into = new Int32Array(this.count),
      from = new Int32Array(this.count), result = new Int32Array(this.count);
    let mixed = new Int32Array(this.count);
    for (let b = 0; b <= this.count; b++) now[b] = b;
    let mix = this.count, next = this.count + 1;
    for (let i = 0; i < this.count; i++) {
      let here = mix === i;
      if (here) mix = this.count;
      this.goal[i] = this.output[i] >= 0 ? this.output[i] : mix;
      this.gather[i] = -1;
      into[i] = now[i];
      if ((this.slots[i].routing & 1) !== 0) {
        if (!here) {
          this.gather[i] = mix;
          mixed[i] = now[mix];
          late[into[i]] = Math.max(late[into[i]], late[now[mix]]);
          now[mix] = next++;
        }

        mix = this.goal[i];
      }

      let own = this.hosted[i] && (this.slots[i].routing & 2) === 0 ? Math.max(0, this.host.latency(this.slots[i].slot)) : 0;
      from[i] = late[into[i]] + own;
      this.dryDelays[i] = new Float32Array(own * 2);
      result[i] = now[this.goal[i]];
      late[result[i]] = Math.max(late[result[i]], from[i]);
    }

    for (let b = 0; b <= this.count; b++) this.delays[b] = new Float32Array(late[b] * 2);
    for (let i = 0; i < this.count; i++) {
      this.delays[this.count + 1 + i] = new Float32Array((late[result[i]] - from[i]) * 2);
      this.delays[this.count * 2 + 1 + i] = new Float32Array((this.gather[i] < 0 ? 0 : late[into[i]] - late[mixed[i]]) * 2);
    }

    return late[now[this.count]];
  }

  clearDelays() {
    for (const line of this.delays) line.fill(0);
    for (const line of this.dryDelays) line.fill(0);
    this.delayAt.fill(0);
    this.dryAt.fill(0);
  }

  // Lets a sound wait for the length of a line.
  static delay(line, places, number, left, right, frames) {
    let size = Math.trunc(line.length / 2), at = places[number];
    if (size === 0) return;
    for (let i = 0; i < frames; i++) {
      let l = line[at * 2], r = line[at * 2 + 1];
      line[at * 2] = Math.fround(left[i]);
      line[at * 2 + 1] = Math.fround(right[i]);
      left[i] = l;
      right[i] = r;
      at++;
      if (at === size) at = 0;
    }

    places[number] = at;
  }

  // Makes a block at the start of the buses empty.
  clearBuses(frames) {
    for (let i = 0; i < this.count; i++) {
      this.busL[i].fill(0, 0, frames);
      this.busR[i].fill(0, 0, frames);
    }
  }

  // Runs all slots, in their order, over the block that lies in the buses, and adds what comes out to the sum or to the slot behind it. A
  // slot of the master takes the whole mix until then.
  run(sumL, sumR, frames) {
    for (let i = 0; i < this.count; i++) PluginRack.delay(this.delays[i], this.delayAt, i, this.busL[i], this.busR[i], frames);
    PluginRack.delay(this.delays[this.count], this.delayAt, this.count, sumL, sumR, frames);
    for (let i = 0; i < this.count; i++) {
      if (this.gather[i] >= 0) {
        let mixL = this.gather[i] < this.count ? this.busL[this.gather[i]] : sumL,
          mixR = this.gather[i] < this.count ? this.busR[this.gather[i]] : sumR;
        PluginRack.delay(this.delays[this.count * 2 + 1 + i], this.delayAt, this.count * 2 + 1 + i, mixL, mixR, frames);
        PluginRack.add(mixL, mixR, this.busL[i], this.busR[i], frames);
        mixL.fill(0, 0, frames);
        mixR.fill(0, 0, frames);
      }

      let toL = this.goal[i] < this.count ? this.busL[this.goal[i]] : sumL,
        toR = this.goal[i] < this.count ? this.busR[this.goal[i]] : sumR;
      this.runSlot(i, this.busL[i], this.busR[i], toL, toR, frames);
      PluginRack.delay(this.delays[this.count + 1 + i], this.delayAt, this.count + 1 + i, this.wetL, this.wetR, frames);
      PluginRack.add(this.wetL, this.wetR, toL, toR, frames);
    }

    this.waiting = 0;
  }

  static add(fromL, fromR, toL, toR, frames) {
    for (let i = 0; i < frames; i++) {
      toL[i] += fromL[i];
      toR[i] += fromR[i];
    }
  }

  // One slot: from its bus into the wet block, mixed as the slot says; one way of mixing looks at what the goal holds already.
  runSlot(place, inL, inR, toL, toR, frames) {
    let pass = (this.slots[place].routing & 2) !== 0 || (!this.hosted[place] && this.effects[place].kind === BuiltInKind.None);
    if (pass) {
      this.follow(place);
      for (let i = 0; i < frames; i++) {
        this.wetL[i] = inL[i];
        this.wetR[i] = inR[i];
      }

      return;
    }

    for (let i = 0; this.inside !== 1 && i < frames; i++) {
      inL[i] *= this.inside;
      inR[i] *= this.inside;
    }

    if (this.hosted[place]) {
      for (let i = 0; i < frames; i++) {
        this.given[i * 2] = Math.fround(inL[i]);
        this.given[i * 2 + 1] = Math.fround(inR[i]);
      }

      this.host.process(this.slots[place].slot, this.given, this.taken, frames);
      for (let i = 0; i < frames; i++) {
        let l = this.taken[i * 2], r = this.taken[i * 2 + 1];
        this.wetL[i] = Number.isFinite(l) ? l : 0;
        this.wetR[i] = Number.isFinite(r) ? r : 0;
      }

      PluginRack.delay(this.dryDelays[place], this.dryAt, place, inL, inR, frames);
    }

    let done = 0;
    for (let e = 0; e <= this.waiting; e++) {
      if (e < this.waiting && this.eventPlace[e] !== place) continue;
      let until = e < this.waiting ? Math.min(this.eventAt[e], frames) : frames;
      if (until > done) {
        if (!this.hosted[place]) this.effects[place].run(inL, inR, this.wetL, this.wetR, done, until - done);
        this.mix(place, inL, inR, toL, toR, done, until);
        done = until;
      }

      if (e < this.waiting) this.apply(place, this.eventWhat[e], this.eventValue[e]);
    }
  }

  // A slot that rests still takes its values.
  follow(place) {
    for (let e = 0; e < this.waiting; e++) {
      if (this.eventPlace[e] === place) this.apply(place, this.eventWhat[e], this.eventValue[e]);
    }
  }

  // The wet and the dry sound together, in the six ways of OpenMPT; the result takes the place of the wet one.
  mix(place, inL, inR, toL, toR, from, until) {
    let slot = this.slots[place];
    let wet = 1 - this.mixedDry[place], dry = this.mode[place] === 6 ? 1 : this.mixedDry[place];
    if (this.wide[place]) {
      wet = 2 * wet - 1;
      dry = -wet;
    }

    wet *= this.gain[place];
    dry *= this.gain[place];
    let also = (slot.routing & 4) !== 0 && this.mode[place] !== 6, wave = this.effects[place].kind === BuiltInKind.Lfo;
    for (let i = from; i < until; i++) {
      let a = inL[i], b = inR[i], l = wave ? a : this.wetL[i], r = wave ? b : this.wetR[i], outL = 0, outR = 0;
      switch (this.mode[place]) {
        case 1:
          outL = a - l * wet;
          outR = b - r * wet;
          break;
        case 2:
          outL = l - a * dry;
          outR = r - b * dry;
          break;
        case 3:
          outL = a * wet - l;
          outR = b * wet - r;
          break;
        case 4:
          let middle = (toL[i] + toR[i]) * this.inside + a + b;
          outL = l * wet + a - middle;
          outR = r * wet + b - middle;
          break;
        case 5:
          let w = this.wide[place] ? wet / 2 : wet, d = this.wide[place] ? dry / 2 : dry;
          outL = w * (l - a) + d * (b - r);
          outR = d * (l - a) + w * (b - r);
          break;
        default:
          outL = l * wet + a * dry;
          outR = r * wet + b * dry;
          break;
      }

      this.wetL[i] = (also ? outL + a : outL) / this.inside;
      this.wetR[i] = (also ? outR + b : outR) / this.inside;
    }
  }

  // The states of the plugins of the machine, one per slot; null when one of them gives none.
  hostStates() {
    let states = new Array(this.count).fill(null);
    for (let i = 0; i < this.count; i++) {
      states[i] = [];
      if (!this.hosted[i]) continue;
      let state = this.host.saveState(this.slots[i].slot);
      if (state === null) return null;
      states[i] = state;
    }

    return states;
  }

  // Gives the plugins of the machine their states; false when one refuses.
  setHostStates(states) {
    for (let i = 0; i < this.count; i++) {
      if (this.hosted[i] && !this.host.restoreState(this.slots[i].slot, states[i])) return false;
    }

    return true;
  }

  // Keeps how the slots are now, for a song that starts here.
  give(to) {
    to.close();
    to.values = this.values.slice();
    to.dry = this.dry.slice();
    to.programs = this.programs.slice();
    to.memory = new Array(this.count);
    to.marks = new Array(this.count);
    for (let i = 0; i < this.count; i++) {
      let wave = this.effects[i].kind === BuiltInKind.Lfo;
      to.memory[i] = wave ? this.effects[i].memory.slice() : new Float64Array(0);
      to.marks[i] = wave ? this.effects[i].marks.slice() : new Int32Array(0);
    }
  }

  // Sets every slot as the rows before the first one left it, right after reset. Echoes and notes from before are missing.
  take(from) {
    if (from.dry.length !== this.count) return;
    this.values.set(from.values);
    this.programs.set(from.programs);
    for (let i = 0; i < this.count; i++) {
      this.dry[i] = from.dry[i];
      this.mixedDry[i] = from.dry[i];
      let effect = this.effects[i];
      for (let k = 0; k < effect.knobs.length; k++) {
        let value = from.values[i * PluginRack.parameters + k];
        if (effect.knobs[k] !== value) effect.set(k, value);
      }

      for (let m = 0; m < from.memory[i].length; m++) effect.memory[m] = from.memory[i][m];
      for (let m = 0; m < from.marks[i].length; m++) effect.marks[m] = from.marks[i][m];
    }

    for (const { slot, event } of from.events) {
      let place = this.placeOf(slot);
      if (place >= 0 && this.hosted[place]) this.host.send(slot, event);
    }
  }

  // Writes everything but the plugins of the machine. No event waits between two blocks.
  save(to) {
    let known = 0;
    for (let i = 0; i < this.values.length; i++) known += this.values[i] >= 0 ? 1 : 0;
    to.put(known);
    for (let i = 0; i < this.values.length; i++) {
      if (this.values[i] < 0) continue;
      to.put(i);
      to.putDouble(this.values[i]);
    }

    to.putDoubles(this.dry);
    to.putDoubles(this.mixedDry);
    to.putInts(this.held);
    to.putInts(this.programs);
    to.putInts(this.delayAt);
    to.putInts(this.dryAt);
    for (let i = 0; i < this.delays.length; i++) to.putFloats(this.delays[i]);
    for (let i = 0; i < this.count; i++) {
      to.putFloats(this.dryDelays[i]);
      to.putDoubles(this.effects[i].knobs);
      to.putFloats(this.effects[i].line);
      to.putInts(this.effects[i].marks);
      to.putDoubles(this.effects[i].memory);
    }
  }

  // Reads what Save wrote.
  load(from) {
    this.waiting = 0;
    this.offset = 0;
    this.values.fill(-1);
    let known = from.takeInt(0, this.values.length);
    for (let i = 0; i < known && from.good; i++) {
      let at = from.takeInt(0, this.values.length - 1);
      this.values[at] = from.takeDouble();
    }

    from.takeDoubles(this.dry);
    from.takeDoubles(this.mixedDry);
    from.takeInts(this.held);
    from.takeInts(this.programs);
    from.takeInts(this.delayAt);
    from.takeInts(this.dryAt);
    for (let i = 0; i < this.delays.length; i++) {
      from.takeFloats(this.delays[i]);
      if (this.delayAt[i] < 0 || this.delayAt[i] >= Math.max(1, Math.trunc(this.delays[i].length / 2))) from.good = false;
    }

    for (let i = 0; i < this.count; i++) {
      if (this.dryAt[i] < 0 || this.dryAt[i] >= Math.max(1, Math.trunc(this.dryDelays[i].length / 2))) from.good = false;
      from.takeFloats(this.dryDelays[i]);
      let effect = this.effects[i];
      from.takeDoubles(effect.knobs);
      if (!from.good || !effect.hasGoodKnobs()) {
        from.good = false;
        return;
      }

      effect.tune();
      from.takeFloats(effect.line);
      from.takeInts(effect.marks);
      from.takeDoubles(effect.memory);
      if (!effect.hasGoodMarks()) from.good = false;
    }
  }

  // Set for the walk up to a first row in the middle: it keeps what the plugins are told.
  keeps = null;

  constructor(score, plugins) {
    this.host = plugins;
    this.tickRate = score.rate;
    this.slots = PluginRack.slotsOf(score.module);
    this.count = this.slots.length;
    this.effects = new Array(this.count).fill(null);
    this.busL = new Array(this.count).fill(null);
    this.busR = new Array(this.count).fill(null);
    this.values = new Float64Array(this.count * PluginRack.parameters);
    this.dry = new Float64Array(this.count);
    this.held = new Int32Array(this.count * PluginRack.heldWords);
    this.programs = new Int32Array(this.count * 16);
    this.unchosen = score.quirks.bits[Quirk.PluginDefaultProgramAndBank1] !== 0 ? 257 : 0;
    this.hosted = new Array(this.count).fill(false);
    this.output = new Int32Array(this.count);
    this.gain = new Float64Array(this.count);
    this.mode = new Int32Array(this.count);
    this.wide = new Array(this.count).fill(false);
    this.mixedDry = new Float64Array(this.count);
    this.placeOfField.fill(-1);
    for (let i = 0; i < this.count; i++) this.placeOfField[this.slots[i].slot] = i;
    let any = false, built = false, own = false;
    for (let i = 0; i < this.count; i++) {
      let slot = this.slots[i];
      this.effects[i] = new BuiltIn(BuiltIn.kindOf(slot), slot, score.rate, score.saltOf(slot.slot));
      this.hosted[i] = this.effects[i].kind === BuiltInKind.None && this.host !== null && this.host.has(slot.slot);
      this.busL[i] = new Float64Array(PluginRack.quantum);
      this.busR[i] = new Float64Array(PluginRack.quantum);
      this.output[i] = slot.output > slot.slot && slot.output < 256 ? this.placeOfField[slot.output] : -1;
      let effect = this.effects[i].kind !== BuiltInKind.None && this.effects[i].kind !== BuiltInKind.Midi;
      any = any || this.hosted[i] || effect;
      built = built || effect;
      own = own || this.hosted[i];
    }

    // a plugin that is an instrument is as loud as the mix law says; one that says nothing is one when an instrument of the module plays it
    for (let i = 0; i < this.count; i++) {
      let slot = this.slots[i];
      let plays = this.hosted[i] && (this.says(slot.slot) ?? this.isPlayed(score, i)),
        old = plays && score.quirks.bits[Quirk.PluginInstrumentMix] !== 0;
      this.gain[i] = (slot.gain === 0 ? 1 : slot.gain / 10.0) * (plays ? levelsOfPlugins(score.profile) : 1);
      this.mode[i] = old ? 6 : slot.mixMode;
      this.wide[i] = !old && (slot.routing & 8) !== 0;
    }

    this.sounds = any;
    this.hasBuiltIn = built;
    this.hasHost = own;
    this.inside = levelsInPlugins(score.profile);
    this.goal = new Int32Array(this.count);
    this.gather = new Int32Array(this.count);
    this.delays = new Array(this.count * 3 + 1).fill(null);
    this.delayAt = new Int32Array(this.count * 3 + 1);
    this.dryDelays = new Array(this.count).fill(null);
    this.dryAt = new Int32Array(this.count);
    this.latency = this.measureLatency();
    this.reset();
  }

  static slotsOf(module) {
    let most = 0, count = 0;
    for (const slot of module.plugins) most = Math.max(most, slot.slot);
    most = Math.min(most, 255);
    let all = new Array(module.plugins.length).fill(null);
    for (let number = 1; number <= most; number++) {
      for (const slot of module.plugins) {
        if (slot.slot !== number || (count > 0 && all[count - 1].slot === number)) continue;
        all[count++] = slot;
      }
    }

    let result = new Array(count).fill(null);
    for (let i = 0; i < count; i++) result[i] = all[i];
    return result;
  }

  says(slot) { return this.host.isInstrument?.(slot) ?? null; }

  isPlayed(score, place) {
    for (const i of score.instruments) {
      // an LFO hands the notes on to the slot behind it
      if (i.plugin !== 0 && this.behind(this.placeOf(i.plugin)) === place) return true;
    }

    return false;
  }

  // As at the start of the song; the plugins of the machine too.
  reset() {
    this.waiting = 0;
    this.offset = 0;
    this.held.fill(0);
    this.programs.fill(this.unchosen);
    this.values.fill(-1);
    for (let i = 0; i < this.count; i++) {
      this.effects[i].reset();
      let dry = this.slots[i].dryWet;
      this.dry[i] = dry > 0 ? Math.min(dry, 1) : 0;
      this.mixedDry[i] = this.dry[i];
      this.readValues(i);
      if (this.hosted[i]) this.host.reset(this.slots[i].slot);
    }

    this.clearDelays();
  }

  readValues(place) {
    let from = place * PluginRack.parameters;
    let knobs = this.effects[place].knobs;
    for (let i = 0; i < knobs.length; i++) this.values[from + i] = knobs[i];
    if (this.effects[place].kind !== BuiltInKind.None) return;
    let data = this.slots[place].data.slice();
    if (data.length < 8 || dataWordsInt(data, 0) !== 0) return;
    for (let i = 0; i < PluginRack.parameters && i * 4 + 8 <= data.length; i++) {
      let value = dataWordsFloat(data, i * 4 + 4);
      if (value >= 0 && value <= 1) this.values[from + i] = value;
    }
  }

  // The place of a slot, or -1.
  placeOf(slot) { return slot > 0 && slot < 256 ? this.placeOfField[slot] : -1; }

  // The place where the voices of a slot sound, or -1 when they go to the sum: nothing plays there.
  busOf(slot) {
    let place = this.placeOf(slot);
    return place >= 0 && (this.hosted[place] || this.effects[place].kind !== BuiltInKind.None || this.output[place] >= 0) ? place : -1;
  }

  // Whether a slot plays notes.
  plays(slot) {
    let place = this.behind(this.placeOf(slot));
    return place >= 0 && this.hosted[place];
  }

  // An LFO hands on what it is told to the slot behind it.
  behind(place) {
    let at = place;
    while (at >= 0 && this.effects[at].kind === BuiltInKind.Lfo) at = this.output[at];
    return at;
  }

  wait(place, what, value) {
    if (this.waiting === PluginRack.mostEvents) {
      // more than one block can hold: at once
      this.apply(place, what, value);
      return;
    }

    this.eventPlace[this.waiting] = place;
    this.eventAt[this.waiting] = this.offset;
    this.eventWhat[this.waiting] = what;
    this.eventValue[this.waiting] = value;
    this.waiting++;
  }

  // Takes over at once what waits for the next frames; for a run without sound.
  settle() {
    for (let i = 0; i < this.waiting; i++) this.apply(this.eventPlace[i], this.eventWhat[i], this.eventValue[i]);
    this.waiting = 0;
  }

  apply(place, what, value) {
    if (what === PluginRack.dryEvent) this.mixedDry[place] = value;
    else if (what === PluginRack.tickEvent) this.effects[place].marks[1] = (value | 0);
    else this.effects[place].set(what, value);
  }

  // The value of a parameter, or that a person asks for it when nobody knows it: -1.
  get(slot, parameter) {
    let place = this.placeOf(slot);
    return place < 0 || parameter < 0 || parameter >= PluginRack.parameters ? -1 : this.values[place * PluginRack.parameters + parameter];
  }

  set(slot, parameter, value) {
    let place = this.placeOf(slot);
    if (place < 0 || parameter < 0 || parameter >= PluginRack.parameters) return;
    let now = Math.min(1.0, Math.max(0.0, value));
    this.values[place * PluginRack.parameters + parameter] = now;
    if (this.hosted[place]) {
      this.host.send(slot, trackerPluginEvent(this.offset, TrackerPluginEventKind.Parameter, 0, parameter, 0, Math.fround(now)));
    } else if (this.effects[place].kind === BuiltInKind.Lfo) this.effects[place].set(parameter, now);
    else if (this.effects[place].kind !== BuiltInKind.None) this.wait(place, parameter, now);
  }

  dryOf(slot) {
    let place = this.placeOf(slot);
    return place < 0 ? 0 : this.dry[place];
  }

  setDry(slot, value) {
    let place = this.placeOf(slot);
    if (place < 0) return;
    this.dry[place] = Math.min(1.0, Math.max(0.0, value));
    this.wait(place, PluginRack.dryEvent, this.dry[place]);
  }

  // Sends an event to a plugin of the machine; nothing happens without one.
  send(slot, kind, channel, a, b, value) {
    let place = this.behind(this.placeOf(slot));
    if (place >= 0 && this.hosted[place]) {
      this.host.send(this.slots[place].slot, trackerPluginEvent(this.offset, kind, channel, a, b, Math.fround(value)));
    }
  }

  // The bend of a note.
  bend(slot, channel, bend) {
    this.send(slot, TrackerPluginEventKind.Bend, channel, bend, 0, 0);
    let place = this.behind(this.placeOf(slot));
    if (place >= 0) this.keeps?.forgetBend(this.slots[place].slot, channel);
  }

  // Gives a channel the program and the bank of an instrument, when it has another; 0 leaves it as it is.
  choose(slot, channel, program, bank) {
    let place = this.placeOf(slot);
    if (place < 0) return;
    let at = place * 16 + Math.min(16, Math.max(1, channel)) - 1, now = this.programs[at], hadProgram = now % 256,
      hadBank = Math.trunc(now / 256);
    if ((program <= 0 || program === hadProgram) && (bank <= 0 || bank === hadBank)) return;
    let wanted = program > 0 ? program : hadProgram, from = bank > 0 ? bank : hadBank;
    this.programs[at] = wanted + from * 256;
    this.send(slot, TrackerPluginEventKind.ProgramChange, channel, Math.max(0, wanted - 1), bank > 0 ? bank - 1 : -1, 0);
  }

  // Strikes a note.
  noteOn(slot, channel, note, velocity) {
    let place = this.placeOf(slot);
    if (place < 0) return;
    let bit = Math.max(0, channel - 1) * 128 + note;
    this.held[place * PluginRack.heldWords + Math.trunc(bit / 32)] |= 1 << (bit % 32);
    for (let at = place; at >= 0 && this.effects[at].kind === BuiltInKind.Lfo; at = this.output[at]) this.effects[at].set(8, 0);
    this.send(slot, TrackerPluginEventKind.NoteOn, channel, note, velocity, 0);
  }

  // Whether a plugin holds a note.
  holds(slot, channel, note) {
    let place = this.placeOf(slot), bit = Math.max(0, channel - 1) * 128 + note;
    return place >= 0 && (this.held[place * PluginRack.heldWords + Math.trunc(bit / 32)] >> (bit % 32) & 1) !== 0;
  }

  // Releases a note.
  noteOff(slot, channel, note) {
    let place = this.placeOf(slot);
    if (place < 0) return;
    let bit = Math.max(0, channel - 1) * 128 + note;
    this.held[place * PluginRack.heldWords + Math.trunc(bit / 32)] &= ~(1 << (bit % 32));
    this.send(slot, TrackerPluginEventKind.NoteOff, channel, note, 0, 0);
  }

  // Releases every note that a plugin still holds: the end of the song.
  allNotesOff() {
    for (let i = 0; i < this.count; i++) {
      for (let bit = 0; bit < PluginRack.heldWords * 32; bit++) {
        if ((this.held[i * PluginRack.heldWords + Math.trunc(bit / 32)] >> (bit % 32) & 1) !== 0) this.noteOff(this.slots[i].slot,
          Math.trunc(bit / 128) + 1, bit % 128);
      }
    }
  }

  // A MIDI message of a macro. Notes, controllers and bends go as what they are, the rest as bytes.
  raw(slot, channel, message, at, length) {
    let place = this.placeOf(slot);
    if (place < 0 || length < 1) return;
    let status = message[at] & 0xF0, own = message[at] < 0xF0 ? (message[at] & 15) + 1 : Math.max(1, channel);
    let one = length > 1 ? message[at + 1] & 127 : 0, two = length > 2 ? message[at + 2] & 127 : 0;
    if (status === 0xB0 && length === 3) this.send(slot, TrackerPluginEventKind.Controller, own, one, two, 0);
    else if (status === 0xC0 && length === 2) this.send(slot, TrackerPluginEventKind.ProgramChange, own, one, -1, 0);
    else if (status === 0xE0 && length === 3) this.send(slot, TrackerPluginEventKind.Bend, own, one + two * 128, 0, 0);
    else if (status === 0x90 && length === 3 && two > 0) this.noteOn(slot, own, one, two);
    else if ((status === 0x80 || status === 0x90) && length === 3) this.noteOff(slot, own, one);
    else {
      for (let i = 0; i < length; i += 4) {
        let bytes = 0, count = Math.min(4, length - i);
        for (let b = 0; b < count; b++) bytes |= (message[at + i + b] & 255) << (b * 8);
        this.send(slot, TrackerPluginEventKind.RawMidi, own, bytes, count, i + 4 >= length ? 1 : 0);
      }
    }
  }

  // What the slots themselves do at the start of a tick: waves that move other slots, echoes that count in ticks.
  tick(frames, tempo) {
    for (let i = 0; i < this.count; i++) {
      let effect = this.effects[i];
      if (effect.kind === BuiltInKind.SymModEcho) this.wait(i, PluginRack.tickEvent, frames);
      if (effect.kind !== BuiltInKind.Lfo || effect.moves < 0 || this.output[i] < 0 || (this.slots[i].routing & 2) !== 0) continue;
      if (!effect.moveLfo(frames, tempo)) continue;
      let target = this.slots[this.output[i]].slot;
      if (!effect.toController) this.set(target, effect.moves, effect.waveValue);
      else {
        let value = (Math.floor(effect.waveValue * 127 + 0.5) | 0);
        if (effect.marks[1] === value + 1) continue;
        effect.marks[1] = value + 1;
        this.send(target, TrackerPluginEventKind.Controller, (effect.moves >> 8 & 15) + 1, effect.moves & 127, value, 0);
      }
    }
  }
}
