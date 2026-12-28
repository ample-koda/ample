// The twin of src/Ample.Tracker/Notes/NoteTimeline.cs: the same names, the same order of work, the same bits.
import { checkToken } from '../base.mjs';
import { logsLog2 } from '../foundations/logs.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { trackerNoteEvent } from '../model/notes.mjs';
import { Engine } from '../playing/engine.mjs';
import { G, V, W } from '../playing/layout.g.mjs';
import { Score } from '../playing/score.mjs';
import { silentMoveGo } from '../playing/silent-move.mjs';
import { VoiceReader } from '../playing/voice-reader.mjs';

// Plays a plan without sound and writes down every note: when it starts and ends, how high and how loud. A note whose pitch moves comes in
// pieces, one from every tick where it is another cent.
export class NoteTimeline {
  // After so many events a moving pitch makes no new pieces, and after twice as many the list ends.
  static most = 1_000_000;
  engine = null;
  reader = null;
  endField = 0;
  token = null;
  events = [];
  lengths = [];
  // the notes that sound: their number, their last event, and its pitch in cents
  openStrike = [];
  openEvent = [];
  openCents = [];
  openSeen = [];
  looks = 0;

  constructor(plan, score, token) {
    this.token = token;
    this.endField = plan.songFrames;
    this.engine = new Engine(score, null, null, false);
    this.engine.endFrame = plan.songFrames;
    this.engine.passes = plan.passes;
    this.reader = new VoiceReader(this.engine);
  }

  // The notes of a plan, by frame and channel.
  static of(plan, token) {
    checkToken(token);
    let score = plan.score ?? new Score(plan.module, plan.options, TrackerLimitsK.Default);
    let timeline = new NoteTimeline(plan, score, token);
    return timeline.run();
  }

  run() {
    let ticks = 0;
    while (this.engine.frame < this.endField && this.events.length < NoteTimeline.most * 2) {
      this.engine.beginTick();
      if (this.engine.gi[G.Ended] !== 0) break;
      this.look();
      while (this.engine.gi[G.Left] > 0) {
        if (this.engine.nextOutside <= this.engine.frame) {
          this.engine.strikeInside();
          this.look();
        }

        silentMoveGo(this.engine, this.reader);
      }

      ticks++;
      if (ticks % 1024 === 0) checkToken(this.token);
    }

    let last = Math.min(this.endField, this.engine.frame);
    for (let i = 0; i < this.openStrike.length; i++) this.end(i, last);
    let all = [];
    for (let i = 0; i < this.events.length; i++) all.push(({ ...this.events[i], frames: Math.max(1, this.lengths[i]) }));
    return all;
  }

  end(open, frame) { this.lengths[this.openEvent[open]] = (frame - this.events[this.openEvent[open]].frame); }

  // Compares the voices with the notes that are open.
  look() {
    this.looks++;
    for (let c = 0; c < this.engine.score.voices; c++) {
      let v = c * V.Size, strike = this.engine.vi[v + V.Struck];
      if (strike === 0 || !this.isHeld(v)) continue;
      let open = this.openStrike.indexOf(strike);
      if (open < 0) {
        // only a channel strikes notes; a background voice goes on with one that is known
        if (c >= this.engine.score.spare) continue;
        this.start(c, v, strike);
        continue;
      }

      this.openSeen[open] = this.looks;
      if (c < this.engine.score.spare) this.bend(c, v, open);
    }

    let kept = 0;
    for (let i = 0; i < this.openStrike.length; i++) {
      if (this.openSeen[i] !== this.looks) {
        this.end(i, this.engine.frame);
        continue;
      }

      this.openStrike[kept] = this.openStrike[i];
      this.openEvent[kept] = this.openEvent[i];
      this.openCents[kept] = this.openCents[i];
      this.openSeen[kept] = this.openSeen[i];
      kept++;
    }

    while (this.openStrike.length > kept) {
      let at = this.openStrike.length - 1;
      this.openStrike.splice(at, 1);
      this.openEvent.splice(at, 1);
      this.openCents.splice(at, 1);
      this.openSeen.splice(at, 1);
    }
  }

  // Whether the key of a voice is down and something sounds, here or in a plugin.
  isHeld(v) {
    if (this.engine.vi[v + V.KeyOff] !== 0 || this.engine.vi[v + V.Fading] !== 0) return false;
    return this.engine.vi[v + V.Length] !== 0 || (this.engine.vi[v
      + V.Sample] === 0 && this.engine.score.instruments[this.engine.vi[v + V.Instr]].midi);
  }

  start(c, v, strike) {
    let cents = this.centsOf(c, v), pitch = NoteTimeline.pitchOf(cents);
    let loud = this.engine.vi[v + V.Volume] * this.engine.vi[v + V.ChanVolume], velocity = Math.min(127, Math.max(1,
      Math.trunc((loud * 127 + 8192) / 16384)));
    let side = this.engine.vi[v + V.Surround] !== 0 ? 0 : this.engine.vi[v + V.RealPan] - 128;
    let pan = Math.min(100, Math.max(-100, (Math.floor(side * 100 / 128.0 + 0.5) | 0)));
    this.openStrike.push(strike);
    this.openEvent.push(this.events.length);
    this.openCents.push(cents);
    this.openSeen.push(this.looks);
    this.lengths.push(0);
    let channel = c < this.engine.score.channels ? c + 1 : c - this.engine.score.channels + 1;
    this.events.push(trackerNoteEvent(this.engine.frame, 0, channel, this.engine.soundNumber(v), pitch, cents - pitch * 100, velocity,
      pan, false));
  }

  bend(c, v, open) {
    let cents = this.centsOf(c, v);
    if (cents === this.openCents[open] || this.events.length >= NoteTimeline.most) return;
    this.end(open, this.engine.frame);
    let before = this.events[this.openEvent[open]];
    let pitch = NoteTimeline.pitchOf(cents);
    this.openEvent[open] = this.events.length;
    this.openCents[open] = cents;
    this.lengths.push(0);
    this.events.push(({ ...before, frame: this.engine.frame, pitch, cents: cents - pitch * 100, tied: true }));
  }

  // half a semitone above note 127, the last pitch that has a note
  static highestCents = 12749;

  // The nearest MIDI note.
  static pitchOf(cents) { return Math.min(127, Math.max(0, (Math.floor((cents + 50) / 100.0) | 0))); }

  // How high a voice sounds, in cents above MIDI note 0, as if its sample were in tune.
  centsOf(c, v) {
    // a fade without instruments takes the note of a voice away while it goes on sounding: the last written note is kept beside it
    let kept = this.engine.vi[v + V.Note], note = kept === 0 ? this.engine.vi[v + V.PanNote] : kept;
    let c5 = this.engine.vi[v + V.C5], written = (note - this.engine.vi[v + V.Shift] - 1) * 100;
    let now = this.engine.vd[c * W.Size + W.Frequency];
    if (this.engine.vi[v + V.Length] === 0 || this.engine.vi[v + V.Period] === 0 || now <= 0) return Math.min(NoteTimeline.highestCents, Math.max(0,
      written));
    let home = this.engine.score.tuningOf(this.engine.vi[v + V.Instr]) === null ? this.engine.frequencyOf(this.engine.periodOf(note,
      this.engine.vi[v + V.Fine], c5), 0, c5) / 16 : c5 * Engine.centsToRatio((note - 61) * 100);
    let ratio = now / home;
    if (!(ratio > 0) || !Number.isFinite(ratio)) return Math.min(NoteTimeline.highestCents, Math.max(0, written));
    return Math.min(NoteTimeline.highestCents, Math.max(0, written + (Math.floor(1200 * logsLog2(ratio) + 0.5) | 0)));
  }
}
