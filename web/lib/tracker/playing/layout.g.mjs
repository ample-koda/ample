// Made by tools/gen-tracker-tables.mjs from src/Ample.Tracker/Playing/layout.json. Do not edit.
// The whole numbers of a voice: what sounds, and what a channel remembers.
export const V = Object.freeze({
  Sample: 0, // The sample, from 1; 0 is none.
  Instr: 1, // The instrument, from 1; 0 is none.
  Swap: 2, // The sample that takes over at the loop's end; 0 is none.
  NewInstr: 3, // An instrument that waits for the next note.
  OldInstr: 4, // The last instrument number in the pattern.
  Owner: 5, // For a background voice the channel that played it, from 1; else 0.
  Length: 6, // The frames that play.
  LoopStart: 7, // The loop's first frame.
  LoopEnd: 8, // The frame after the loop.
  Loop: 9, // 1 in a loop.
  PingPong: 10, // 1 when the loop goes forth and back.
  Held: 11, // 1 while the loop of the held key plays.
  Backward: 12, // 1 while the sample goes back.
  Wrapped: 13, // 1 after the first turn of the loop.
  Pos: 14, // The place in the sample, whole frames.
  Inc: 15, // The step per frame, whole frames.
  Kernel: 16, // How the sample is read: 0 nearest, 1 linear, 2 cubic, 3 sinc, 4 sinc with a filter, 5 the Paula chip.
  Note: 17, // The sounding note, moved by its sample; 0 is none.
  NewNote: 18, // The last note that was struck.
  LastNote: 19, // The last note of the pattern.
  ArpNote: 20, // The last note of an arpeggio.
  PanNote: 21, // The note that the pan follows.
  KeyOff: 22, // 1 after the key was released.
  WasOff: 23, // KeyOff one tick earlier.
  Fading: 24, // 1 while the voice fades out.
  Fade: 25, // What is left of the fade, out of 65536.
  Quick: 26, // 1: the volume glides fast at this tick.
  Filter: 27, // 1 with a filter.
  HighPass: 28, // 1 for a high-pass.
  FilterFresh: 29, // 1: the filter starts empty at this tick.
  Surround: 30, // 1 for surround.
  Opl: 31, // 1 for a sound of the FM chip.
  OplSound: 32, // The number of the sound that the FM chip plays for this voice, also after another sample took over.
  Trigger: 33, // 1 at the tick that strikes the note of the cell.
  Volume: 34, // 0 to 256.
  Pan: 35, // 0 to 256.
  RealPan: 36, // The pan with all its movements, 0 to 256.
  ChanVolume: 37, // 0 to 64.
  InstVolume: 38, // Instrument times sample volume, 0 to 8192.
  Fine: 39, // The fine tune.
  Transpose: 40, // Semitones that the sample adds.
  C5: 41, // The rate of C-5.
  Period: 42, // What pitch is by the law of the module; 0 is silent.
  PortaTarget: 43, // The period that a glide goes to.
  PortaSlide: 44, // Its speed.
  PortaReached: 45, // 1 when it has arrived.
  Porta: 46, // 1 while the row glides.
  Up: 47, // Memory of pitch up.
  Down: 48, // Memory of pitch down.
  FineUp: 49, // Memory of fine slides up.
  FineDown: 50, // Memory of fine slides down.
  ExtraUp: 51, // Memory of extra fine slides up.
  ExtraDown: 52, // Memory of extra fine slides down.
  Glissando: 53, // 1: glides move by semitones.
  StepFrom: 54, // The period that a glissando last rounded.
  StepTo: 55, // The period of its note; it stays while only the rate of the sample changes.
  Command: 56, // What goes on in this row: 0, 1 arpeggio, 2 tremor.
  Arpeggio: 57, // Its two steps.
  Vibrato: 58, // 1 while the row swings its pitch.
  VibratoPos: 59, // Its place in the wave.
  VibratoSpeed: 60, // Its speed.
  VibratoDepth: 61, // Its depth, times 4.
  VibratoWave: 62, // Its wave.
  Tremolo: 63, // 1 while the row swings its volume.
  TremoloPos: 64, // Its place in the wave.
  TremoloSpeed: 65, // Its speed.
  TremoloDepth: 66, // Its depth, times 4.
  TremoloWave: 67, // Its wave.
  Panbrello: 68, // 1 while the row swings its pan.
  PanbrelloPos: 69, // Its place in the wave.
  PanbrelloSpeed: 70, // Its speed.
  PanbrelloDepth: 71, // Its depth.
  PanbrelloWave: 72, // Its wave.
  PanbrelloOffset: 73, // What it adds to the pan.
  PanbrelloRandom: 74, // The random value that is held.
  AutoPos: 75, // Place in the sample's own vibrato.
  AutoDepth: 76, // Its depth now, times 256.
  VolumeSlide: 77, // Memory of the volume slide.
  VolumeColumn: 78, // Memory of the volume column.
  FineVolUp: 79, // Memory of fine volume slides up.
  FineVolDown: 80, // Memory of fine volume slides down.
  PanSlide: 81, // Memory of the pan slide.
  ChanSlide: 82, // Memory of the channel volume slide.
  GlobalSlide: 83, // Memory of the global volume slide.
  TempoSlide: 84, // Memory of the tempo.
  Extended: 85, // Memory of Exy and Sxy.
  Offset: 86, // Memory of the offset, frames.
  HighOffset: 87, // The 65536s of the offset.
  NoteOffset: 88, // ProTracker's sum of offsets.
  Tremor: 89, // On and off ticks.
  TremorCount: 90, // Its counter.
  Retrigger: 91, // Memory of the retrigger.
  RetrigCount: 92, // Its counter.
  LoopRow: 93, // The first row of the pattern loop.
  LoopCount: 94, // How often it still goes back.
  Macro: 95, // The chosen macro of 16.
  MacroValue: 96, // One more than the last value of a macro; 0 is none.
  Cutoff: 97, // 0 to 127.
  Resonance: 98, // 0 to 127.
  CutSwing: 99, // Random part of the cutoff.
  ResSwing: 100, // Random part of the resonance.
  VolSwing: 101, // Random part of the volume.
  PanSwing: 102, // Random part of the pan.
  KeepPan: 103, // The pan before an instrument set its own, plus 1; 0 is none.
  KeepSurround: 104, // 1 when that was surround.
  KeepCutoff: 105, // The cutoff before the instrument's, plus 1.
  KeepResonance: 106, // The resonance before the instrument's, plus 1.
  Nna: 107, // What the next note does to this voice.
  VolOn: 108, // 1 while the volume envelope works.
  VolPos: 109, // Its tick.
  VolRelease: 110, // Its value at the release, or -1.
  PanOn: 111, // 1 while the pan envelope works.
  PanPos: 112, // Its tick.
  PitchOn: 113, // 1 while the pitch envelope works.
  PitchPos: 114, // Its tick.
  PitchFilter: 115, // 1 when it moves the filter.
  EfxSpeed: 116, // Speed of the inverted loop.
  EfxDelay: 117, // Its counter.
  EfxOffset: 118, // Its place.
  Finetune: 119, // The fine tune of FT2's plus effects, 0 to 65535.
  RowNote: 120, // The cell of this row: note.
  RowInstr: 121, // Its instrument.
  RowVolCmd: 122, // Its volume command.
  RowVol: 123, // Its volume value.
  RowCmd: 124, // Its effect.
  RowParam: 125, // Its parameter.
  OwnTick: 126, // Ticks since a note from outside, or -1.
  Ramp: 127, // Frames that the volume still glides.
  PlugNote: 128, // The MIDI note that a plugin plays, or 0.
  PlugSlot: 129, // The slot that plays it.
  PlugVelocity: 130, // Its velocity.
  PlugChannel: 131, // Its MIDI channel.
  PlugBend: 132, // The last bend sent.
  PlugArp: 133, // The note of an arpeggio that the plugin plays for it, or 0.
  TuneSteps: 134, // Fine steps away from the note, for a tuning of the module.
  TuneSlide: 135, // Fine steps that the glide has made in this row.
  Sounding: 136, // 1 when the voice is in the mix at this tick.
  MuteLeft: 137, // Frames that a mute or its end still glides.
  Muted: 138, // 1 when the channel is muted.
  Struck: 139, // The number of the note that sounds, counted from 1.
  Shift: 140, // Semitones between Note and the note as it is written.
  Bent: 141, // Cents that a note from outside is bent.
  LastSound: 142, // The number of the sound of LastL and LastR, as lanes count it.
  LastEffect: 143, // The plugin slot that they went to.
  Size: 144,
});

// The fractions of a voice.
export const W = Object.freeze({
  Frac: 0, // The place between two frames, in 1/2^32.
  IncFrac: 1, // The step's part below one frame, in 1/2^32.
  GainL: 2, // The gain on the left now.
  GainR: 3, // The gain on the right now.
  StepL: 4, // What it gains per frame while it glides.
  StepR: 5, // The same on the right.
  GoalL: 6, // Where the glide ends.
  GoalR: 7, // The same on the right.
  A0: 8, // Filter: the input.
  B0: 9, // Filter: the last output.
  B1: 10, // Filter: the one before.
  Y1L: 11, // Filter memory.
  Y2L: 12, // Filter memory.
  Y1R: 13, // Filter memory.
  Y2R: 14, // Filter memory.
  Level: 15, // The volume with everything in it, 0 to 1.
  Frequency: 16, // Hz.
  VibratoFactor: 17, // A factor on the pitch, for a tuning of the module.
  LastL: 18, // What the voice gave in its last frame, before a mute: from here it dies out when it ends.
  LastR: 19, // The same on the right.
  Size: 20,
});

// The whole numbers of the song.
export const G = Object.freeze({
  Order: 0, // The order that plays.
  Row: 1, // Its row.
  NextOrder: 2, // The order after this row.
  NextRow: 3, // The row after this row.
  Pattern: 4, // The pattern that plays, or -1.
  Tick: 5, // The tick in the row.
  Speed: 6, // Ticks per row.
  Tempo: 7, // In 1/10000 BPM.
  GlobalVolume: 8, // 0 to 256.
  RowDelay: 9, // How often the row plays; 0 is once.
  TickDelay: 10, // Ticks more in this row.
  BreakRow: 11, // The row that a break asks for, or -1.
  JumpOrder: 12, // The order that a jump asks for, or -1.
  LoopTarget: 13, // The row that a pattern loop goes back to, or -1.
  LoopStart: 14, // FT2: the row where the next pattern starts.
  Broken: 15, // 1 after a break or a jump.
  Pass: 16, // How often the song has started again.
  Random: 17, // The state of the random numbers.
  Ended: 18, // 1 after the last row.
  Turned: 19, // 1 when the row is the first of a pattern.
  First: 20, // 1 at the first tick of a row, and of each repetition.
  SurroundAll: 21, // 1: pan and surround go together.
  Light: 22, // 1 with the Amiga's filter.
  GlobalSlide: 23, // Memory of the global volume slide, when all channels share it.
  Left: 24, // Frames left in the tick.
  Outside: 25, // Notes from outside that were struck.
  Tail: 26, // 1 after the song's end.
  Stopped: 27, // 1 when an effect stopped the song.
  Strikes: 28, // How many notes were struck.
  LastMoved: 29, // IT: the voice in the background that took the last note of its instrument, or 0.
  OldFilter: 30, // 1 after S9D: the filter of a channel stays closed until something sets it.
  MasterFrom: 31, // What the whole mix had of the global volume when its glide began, times 4096.
  MasterGoal: 32, // Where that glide goes; -1 before the first tick.
  MasterLeft: 33, // Frames left in the glide.
  MasterFrames: 34, // Frames of the whole glide.
  Size: 35,
});

// The clock.
export const K = Object.freeze({
  N: 0, // The length of a tick, above the line.
  D: 8, // Below the line.
  Part: 16, // What a tick has over whole frames, in D.
  Rem: 24, // What has been saved up, in D.
  Step: 32, // Whole frames of a tick.
  Tempo: 33, // The tempo it was made for.
  Speed: 34, // The speed.
  Rows: 35, // The rows per beat.
  Weight: 36, // The swing, high and low half.
  Loose: 38, // With the ticks of OpenMPT and the modern tempo: the part of a frame it has saved up, a double, high and low half.
  Size: 40,
});
