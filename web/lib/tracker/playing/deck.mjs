// The twin of src/Ample.Tracker/Playing/Deck.cs: the same names, the same order of work, the same bits.
import { emptyCell } from '../model/cell.mjs';
import { bitsOfHex, bitsSum } from './bits.mjs';
import { Engine } from './engine.mjs';
import { G, V } from './layout.g.mjs';
import { Mixer } from './mixer.mjs';
import { trackerPosition } from './plan.mjs';
import { PluginRack } from './plugin-rack.mjs';
import { Score } from './score.mjs';
import { StateReader } from './state-io.mjs';

// Everything of a player that a saved state replaces: the engine, the mix, the plugins and the frames that were made ahead. A state is
// read into a new deck, so one that is wrong changes nothing.
export class Deck {
  // The first word of a state: AMPT.
  static magic = 0x414D5054;
  // Goes up when the words of a state mean something else.
  static layout = 3;
  // The words before the first section: magic, layout, four of the plan, frame, count.
  static head = 8;
  static quantum = PluginRack.quantum;
  static spots = 128;
  static spotFields = 8;
  engine = null;
  mixer = null;
  rack = null;
  // The next frame that is given.
  position = 0;
  // What the last call of Make gave.
  left = new Float64Array(Deck.quantum);
  right = new Float64Array(Deck.quantum);
  laneL = new Array(Mixer.lanes).fill(null);
  laneR = new Array(Mixer.lanes).fill(null);
  // True when a plugin of the machine plays: then sound is made in whole blocks and ahead of time.
  ahead = false;
  score = null;
  events = null;
  hasLanes = false;
  // notes for the ear that wait for the next frame: 1 strikes, 2 releases
  earCells = new Array(Score.mostOutside).fill(emptyCell);
  earWaits = new Uint8Array(Score.mostOutside);
  earBusy = false;
  // the block that was made ahead, what of it was given, and what has to be thrown away before the first frame
  blockL = new Float64Array(Deck.quantum);
  blockR = new Float64Array(Deck.quantum);
  blockLaneL = new Array(Mixer.lanes).fill(null);
  blockLaneR = new Array(Mixer.lanes).fill(null);
  given = Deck.quantum;
  early = 0;
  // the lanes wait as long as the slowest plugin
  laneLine = null;
  laneAt = 0;
  latency = 0;
  // the global volume over the piece or the block, which waits as long as the sound does
  master = new Float64Array(Deck.quantum);
  masterLine = null;
  masterAt = 0;
  // where the song was at the last ticks, for the place that is heard
  spotsField = null;
  spotCount = 0;

  constructor(plan, score, plugins, events, controls) {
    this.score = score;
    this.events = events;
    this.rack = score.module.plugins.length > 0 ? new PluginRack(score, plugins) : null;
    this.engine = new Engine(score, this.rack, controls, true);
    this.engine.endFrame = plan.songFrames;
    this.engine.passes = plan.passes;
    this.mixer = new Mixer(this.engine);
    this.ahead = this.rack !== null && this.rack.hasHost;
    this.latency = this.ahead ? this.rack.latency : 0;
    this.hasLanes = Deck.hasAny(score.options.laneOfChannel) || Deck.hasAny(score.options.laneOfInstrument);
    for (let i = 0; i < Mixer.lanes; i++) {
      this.laneL[i] = this.ahead ? new Float64Array(Deck.quantum) : this.mixer.laneL[i];
      this.laneR[i] = this.ahead ? new Float64Array(Deck.quantum) : this.mixer.laneR[i];
      this.blockLaneL[i] = new Float64Array(this.ahead ? Deck.quantum : 0);
      this.blockLaneR[i] = new Float64Array(this.ahead ? Deck.quantum : 0);
    }

    this.laneLine = new Float32Array(this.ahead && this.hasLanes ? this.latency * Mixer.lanes * 2 : 0);
    this.masterLine = new Float64Array(this.latency);
    this.spotsField = new Array(this.ahead ? Deck.spots * Deck.spotFields : 0).fill(null);
    this.early = this.latency;
  }

  static hasAny(lanes) {
    for (const lane of lanes) {
      if (lane !== 0) return true;
    }

    return false;
  }

  // To frame 0. Channels that a person muted stay so.
  reset() {
    let mutes = this.mutes();
    this.engine.reset();
    this.setMutes(mutes);
    this.position = 0;
    this.given = Deck.quantum;
    this.early = this.latency;
    this.laneLine.fill(0);
    this.laneAt = 0;
    this.masterLine.fill(0);
    this.masterAt = 0;
    this.spotCount = 0;
    this.earWaits.fill(0);
    this.earBusy = false;
    this.mixer.peaks.fill(0);
  }

  // Which channels are muted now.
  mutes() {
    let mutes = new Int32Array(this.score.channels);
    for (let c = 0; c < mutes.length; c++) mutes[c] = this.engine.vi[c * V.Size + V.Muted];
    return mutes;
  }

  // Mutes at once, without a glide.
  setMutes(mutes) {
    for (let c = 0; c < mutes.length; c++) {
      this.engine.vi[c * V.Size + V.Muted] = mutes[c];
      this.engine.vi[c * V.Size + V.MuteLeft] = 0;
    }
  }

  // A note for the ear at the next frame.
  ear(channel, cell, off) {
    this.earCells[channel - 1] = cell;
    this.earWaits[channel - 1] = ((off ? 2 : 1) & 255);
    this.earBusy = true;
  }

  strikeEar() {
    this.earBusy = false;
    let random = this.engine.gi[G.Random];
    for (let i = 0; i < this.earWaits.length; i++) {
      if (this.earWaits[i] === 0) continue;
      this.engine.strikeNow(this.score.ear + i, this.earCells[i], this.earWaits[i] === 2, 0);
      this.earWaits[i] = 0;
    }

    // the song itself goes on with its own random numbers
    this.engine.gi[G.Random] = random;
  }

  beginTick() {
    this.engine.beginTick();
    if (this.ahead) this.keepSpot();
    if (this.engine.rowBegan && this.events !== null) this.events.row(this.spot());
  }

  // The place of the engine now.
  spot() {
    let g = this.engine.gi;
    return trackerPosition(this.engine.frame, this.score.options.sequence, g[G.Order], g[G.Pattern], g[G.Row], g[G.Tick], g[G.Pass],
      g[G.Speed], g[G.Tempo]);
  }

  keepSpot() {
    let at = this.spotCount % Deck.spots * Deck.spotFields;
    let g = this.engine.gi;
    this.spotsField[at] = this.engine.frame;
    this.spotsField[at + 1] = g[G.Order];
    this.spotsField[at + 2] = g[G.Pattern];
    this.spotsField[at + 3] = g[G.Row];
    this.spotsField[at + 4] = g[G.Tick];
    this.spotsField[at + 5] = g[G.Pass];
    this.spotsField[at + 6] = g[G.Speed];
    this.spotsField[at + 7] = g[G.Tempo];
    this.spotCount++;
  }

  // The place of the last frame that was given.
  now() {
    let frame = Math.max(0, this.position - 1);
    if (this.position === 0) {
      let o = this.score.options;
      let pattern = o.startOrder < this.score.orders.length ? Math.max(-1, this.score.orders[o.startOrder]) : -1;
      return trackerPosition(0, o.sequence, o.startOrder, pattern, o.startRow, 0, 0, this.score.firstSpeed, this.score.firstTempo);
    }

    if (!this.ahead) return ({ ...this.spot(), frame });
    for (let back = 1; back <= Math.min(this.spotCount, Deck.spots); back++) {
      let at = (this.spotCount - back) % Deck.spots * Deck.spotFields;
      if (this.spotsField[at] > frame && back < Math.min(this.spotCount, Deck.spots)) continue;
      return trackerPosition(frame, this.score.options.sequence, this.spotsField[at + 1], this.spotsField[at + 2],
        this.spotsField[at + 3], this.spotsField[at + 4], this.spotsField[at + 5], this.spotsField[at + 6], this.spotsField[at + 7]);
    }

    return ({ ...this.spot(), frame });
  }

  // Makes at most so many frames and gives how many it made. A quiet call makes no sound and moves everything.
  make(most, lanes, quiet) {
    let frames = this.ahead ? this.fromBlock(most) : this.direct(most, lanes, quiet && (this.rack === null || !this.rack.sounds));
    this.position += frames;
    return frames;
  }

  // The frames until the next thing happens, after everything that happens now.
  piece(most) {
    if (this.engine.gi[G.Left] === 0) this.beginTick();
    else if (this.engine.nextOutside <= this.engine.frame) this.engine.strikeInside();
    if (this.earBusy) this.strikeEar();
    let frames = Math.min(most, this.engine.gi[G.Left]);
    let next = this.engine.nextOutside - this.engine.frame;
    return next < frames ? Math.max(1, next) : frames;
  }

  pass(frames) {
    this.engine.moveMaster(frames);
    this.engine.frame += frames;
    this.engine.gi[G.Left] -= frames;
  }

  // Gives two sides the global volume of the piece or the block.
  scale(left, right, frames) {
    for (let i = 0; i < frames; i++) {
      left[i] *= this.master[i];
      right[i] *= this.master[i];
    }
  }

  // Lets the global volume wait for the slowest plugin.
  delayMaster() {
    for (let i = 0; this.latency > 0 && i < Deck.quantum; i++) {
      let now = this.master[i];
      this.master[i] = this.masterLine[this.masterAt];
      this.masterLine[this.masterAt] = now;
      this.masterAt = (this.masterAt + 1) % this.latency;
    }
  }

  direct(most, lanes, quiet) {
    let frames = this.piece(most);
    if (this.rack !== null) this.rack.clearBuses(frames);
    this.mixer.mix(frames, lanes, quiet);
    if (this.rack !== null) this.rack.run(this.mixer.sumL, this.mixer.sumR, frames);
    if (this.score.byMaster) {
      this.engine.fillMaster(this.master, 0, frames);
      this.scale(this.mixer.sumL, this.mixer.sumR, frames);
      for (let i = 0; lanes && i < Mixer.lanes; i++) this.scale(this.mixer.laneL[i], this.mixer.laneR[i], frames);
    }

    this.left.set(this.mixer.sumL.subarray(0, frames));
    this.right.set(this.mixer.sumR.subarray(0, frames));
    this.pass(frames);
    return frames;
  }

  // A whole block with the plugins of the machine.
  makeBlock() {
    this.rack.clearBuses(Deck.quantum);
    for (let i = 0; this.hasLanes && i < Mixer.lanes; i++) {
      this.blockLaneL[i].fill(0);
      this.blockLaneR[i].fill(0);
    }

    let at = 0;
    while (at < Deck.quantum) {
      this.rack.offset = at;
      let frames = this.piece(Deck.quantum - at);
      this.mixer.busAt = at;
      this.mixer.mix(frames, this.hasLanes, false);
      this.blockL.set(this.mixer.sumL.subarray(0, frames), at);
      this.blockR.set(this.mixer.sumR.subarray(0, frames), at);
      if (this.score.byMaster) this.engine.fillMaster(this.master, at, frames);
      for (let i = 0; this.hasLanes && i < Mixer.lanes; i++) {
        this.blockLaneL[i].set(this.mixer.laneL[i].subarray(0, frames), at);
        this.blockLaneR[i].set(this.mixer.laneR[i].subarray(0, frames), at);
      }

      this.pass(frames);
      at += frames;
    }

    this.rack.run(this.blockL, this.blockR, Deck.quantum);
    if (this.score.byMaster) {
      // the lanes are made to wait later, when they are given
      for (let i = 0; this.hasLanes && i < Mixer.lanes; i++) this.scale(this.blockLaneL[i], this.blockLaneR[i], Deck.quantum);
      this.delayMaster();
      this.scale(this.blockL, this.blockR, Deck.quantum);
    }

    this.given = 0;
  }

  fromBlock(most) {
    while (true) {
      if (this.given === Deck.quantum) this.makeBlock();
      let frames = Math.min(this.early > 0 ? this.early : most, Deck.quantum - this.given);
      for (let i = 0; i < frames; i++) {
        this.left[i] = this.blockL[this.given + i];
        this.right[i] = this.blockR[this.given + i];
      }

      for (let lane = 0; this.hasLanes && lane < Mixer.lanes; lane++) this.delayLane(lane, frames);
      if (this.latency > 0) this.laneAt = (this.laneAt + frames) % this.latency;
      this.given += frames;
      if (this.early === 0) return frames;
      this.early -= frames;
    }
  }

  delayLane(lane, frames) {
    let fromL = this.blockLaneL[lane], fromR = this.blockLaneR[lane], toL = this.laneL[lane], toR = this.laneR[lane];
    let at = this.laneAt, first = lane * this.latency * 2;
    for (let i = 0; i < frames; i++) {
      if (this.latency === 0) {
        toL[i] = fromL[this.given + i];
        toR[i] = fromR[this.given + i];
        continue;
      }

      toL[i] = this.laneLine[first + at * 2];
      toR[i] = this.laneLine[first + at * 2 + 1];
      this.laneLine[first + at * 2] = Math.fround(fromL[this.given + i]);
      this.laneLine[first + at * 2 + 1] = Math.fround(fromR[this.given + i]);
      at++;
      if (at === this.latency) at = 0;
    }
  }

  // Writes the state, or counts its words when the writer is empty.
  save(to, plan, host) {
    to.put(Deck.magic);
    to.put(Deck.layout);
    for (let i = 0; i < 4; i++) to.put(bitsOfHex(plan, i * 8));
    to.put(this.position);
    to.put(to.words.length);
    this.engine.save(to);
    if (this.rack !== null) this.rack.save(to);
    if (this.ahead) {
      to.put(this.given);
      to.put(this.early);
      to.put(this.laneAt);
      to.putFloats(this.laneLine);
      to.put(this.masterAt);
      for (let i = 0; i < this.latency; i++) to.putDouble(this.masterLine[i]);
      this.saveBlock(to, this.blockL);
      this.saveBlock(to, this.blockR);
      for (let i = 0; this.hasLanes && i < Mixer.lanes; i++) {
        this.saveBlock(to, this.blockLaneL[i]);
        this.saveBlock(to, this.blockLaneR[i]);
      }

      to.put(Math.min(this.spotCount, Deck.spots) + this.spotCount % Deck.spots * 1000);
      for (let i = 0; i < this.spotsField.length; i++) to.put(this.spotsField[i]);
      for (let i = 0; i < host.length; i++) to.putBytes(host[i]);
    }

    to.put(to.words.length > 0 ? bitsSum(to.words, to.count) : 0);
  }

  // What is left of the block.
  saveBlock(to, block) {
    for (let i = this.given; i < Deck.quantum; i++) to.putDouble(block[i]);
  }

  loadBlock(from, block) {
    for (let i = this.given; i < Deck.quantum; i++) block[i] = from.takeDouble();
  }

  // Reads a state into this new deck; null when it is wrong, else the states of the plugins of the machine.
  load(words, plan) {
    let end = words.length - 1;
    if (end <= Deck.head || words[0] !== Deck.magic || words[1] !== Deck.layout || words[6] < 0 || words[7] !== words.length) return null;
    for (let i = 0; i < 4; i++) {
      if (words[2 + i] !== bitsOfHex(plan, i * 8)) return null;
    }

    if (words[end] !== bitsSum(words, end)) return null;
    this.position = words[6];
    let from = new StateReader(words, Deck.head, end);
    this.engine.load(from);
    if (from.good && this.rack !== null) this.rack.load(from);
    let host = new Array(this.ahead ? this.rack.count : 0).fill(null);
    if (from.good && this.ahead) {
      this.given = from.takeInt(0, Deck.quantum);
      this.early = from.takeInt(0, this.latency);
      this.laneAt = from.takeInt(0, Math.max(0, this.latency - 1));
      from.takeFloats(this.laneLine);
      this.masterAt = from.takeInt(0, Math.max(0, this.latency - 1));
      for (let i = 0; i < this.latency; i++) this.masterLine[i] = from.takeDouble();
      this.loadBlock(from, this.blockL);
      this.loadBlock(from, this.blockR);
      for (let i = 0; this.hasLanes && i < Mixer.lanes; i++) {
        this.loadBlock(from, this.blockLaneL[i]);
        this.loadBlock(from, this.blockLaneR[i]);
      }

      let count = from.takeInt(0, 1000 * Deck.spots), place = Math.trunc(count / 1000);
      this.spotCount = count % 1000 === Deck.spots ? Deck.spots + place : place;
      for (let i = 0; i < this.spotsField.length; i++) this.spotsField[i] = from.take(-1, 1 * 2 ** 52);
      for (let i = 0; i < host.length; i++) host[i] = from.takeBytes();
    }

    return from.isWhole ? host : null;
  }
}
