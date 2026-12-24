// The twin of src/Ample.Tracker/Model/TrackerInstrument.cs: the same names, the same order of work, the same bits.
import { TrackerNote } from './cell.mjs';

// What a key plays: a note (0 is the key itself) and a sample from 1 (0 is none).
export function noteMapEntry(note, sample) {
  return { note, sample };
}

// What happens to a note when the next one comes.
export const NewNoteAction = Object.freeze({
  // It stops.
  Cut: 0,
  // It sounds on.
  Continue: 1,
  // Its key is released.
  Off: 2,
  // It fades out.
  Fade: 3,
});

// Which older notes count as the same.
export const DuplicateCheck = Object.freeze({
  // None.
  None: 0,
  // The same note.
  Note: 1,
  // The same sample.
  Sample: 2,
  // The same instrument.
  Instrument: 3,
  // The same plugin.
  Plugin: 4,
});

// What happens to an older note that is the same.
export const DuplicateAction = Object.freeze({
  // It stops.
  Cut: 0,
  // Its key is released.
  Off: 1,
  // It fades out.
  Fade: 2,
});

// The kind of filter an instrument asks for.
export const FilterMode = Object.freeze({
  // The channel's.
  Unchanged: 0,
  // Low-pass.
  LowPass: 1,
  // High-pass.
  HighPass: 2,
});

// What a plugin's velocity comes from.
export const PluginVelocity = Object.freeze({
  // The channel volume.
  ChannelVolume: 0,
  // The volume of the note.
  NoteVolume: 1,
});

// What the volume does to a plugin's sound.
export const PluginVolume = Object.freeze({
  // MIDI controller 7.
  MidiVolume: 0,
  // The dry and wet mix.
  DryWet: 1,
  // Nothing.
  Ignore: 2,
  // An older way of OpenMPT; kept.
  Custom: 3,
});

// One point of an envelope: a tick and a value (volume 0 to 64, pan and pitch -32 to 32).
export function envelopePoint(tick, value) {
  return { tick, value };
}

// Two points of an envelope, by number from 0.
export function envelopeRange(start, end) {
  return { start, end };
}

// One envelope.
export function trackerEnvelope(init = {}) {
  return {
    // The points, by tick.
    points: [],
    // Whether it works.
    on: false,
    // A new note goes on where the last one was.
    carry: false,
    // The pitch envelope moves the filter.
    isFilter: false,
    // The loop.
    loop: null,
    // The loop while the key is held.
    sustain: null,
    // The point where the release starts.
    releaseNode: null,
    ...init,
  };
}

export const TrackerEnvelopeK = {
  None: trackerEnvelope(),
};

// One instrument.
export function trackerInstrument(init = {}) {
  return {
    // The name.
    name: '',
    // The file name in the module.
    fileName: '',
    // What each of the 120 keys plays; empty is nothing.
    map: [],
    // Out of 32768 per tick: 32 times the IT value, and the XM value itself.
    fadeout: 0,
    // 0 to 128.
    globalVolume: 128,
    // 0 to 256, or null.
    pan: null,
    // How far the pan follows the key, -32 to 32.
    pitchPanSeparation: 0,
    // The key that stays in place.
    pitchPanCenter: TrackerNote.Middle,
    // The volume envelope.
    volumeEnvelope: TrackerEnvelopeK.None,
    // The pan envelope.
    panEnvelope: TrackerEnvelopeK.None,
    // The pitch or filter envelope.
    pitchEnvelope: TrackerEnvelopeK.None,
    // What the next note does to this one.
    nna: 0,
    // Which older notes are the same.
    dct: 0,
    // What happens to them.
    dca: 0,
    // The filter's cutoff, 0 to 127, or null.
    cutoff: null,
    // The filter's resonance, 0 to 127, or null.
    resonance: null,
    // The filter's kind.
    filter: 0,
    // Percent.
    randomVolume: 0,
    // 0 to 64.
    randomPan: 0,
    // 0 to 64.
    randomCutoff: 0,
    // 0 to 64.
    randomResonance: 0,
    // The plugin slot, or 0.
    plugin: 0,
    // 0 none, 1 to 16, 17 is the pattern channel's own.
    midiChannel: 0,
    // 0 none, 1 to 128.
    midiProgram: 0,
    // 0 none, 1 to 16384.
    midiBank: 0,
    // Semitones.
    pitchWheelDepth: 2,
    // What velocity is.
    velocityStyle: 0,
    // What volume does.
    volumeStyle: 0,
    // The attack in 1/100000 s; 0 is the song's.
    volumeRamp: 0,
    // How its samples are read.
    resampling: 0,
    // The tuning, from 1, or null.
    tuning: null,
    // The tempo at which its pitch is right, in 1/10000 BPM; 0 is no lock.
    lockTempo: 0,
    // The type byte of the XM header, which FT2 leaves unset.
    xmTypeByte: 0,
    ...init,
  };
}

export const TrackerInstrumentK = {
  Keys: 120,
  Empty: trackerInstrument(),
};

// Tuning of the notes of an instrument.
export const TuningKind = Object.freeze({
  // A ratio for every note.
  General: 0,
  // Ratios of one group; the group repeats at a ratio.
  GroupGeometric: 1,
  // Equal steps.
  Geometric: 2,
});

// One tuning of a module: Ratios for the notes from FirstNote on (0 is C-5).
export function trackerTuning(name, kind, firstNote, ratios, groupSize, groupRatio, fineSteps, noteNames) {
  return { name, kind, firstNote, ratios, groupSize, groupRatio, fineSteps, noteNames };
}

// The name of a note in its group.
export function tuningName(index, name) {
  return { index, name };
}
