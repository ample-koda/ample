// The twin of src/Ample.Tracker/Foundations/Contract/VoiceLifecycle.cs,
// src/Ample.Tracker/Foundations/VoiceLifecycle.cs: the same names, the same order of work, the same bits.
import { DuplicateAction, DuplicateCheck, NewNoteAction } from '../model/instrument.mjs';

// One voice, as far as the choice between voices needs it. Level is 0 to 16384.
export function voiceView(sounds, released, fading, level, note, sample, instrument, owner, age) {
  return { sounds, released, fading, level, note, sample, instrument, owner, age };
}

// What must happen to a voice.
export const VoiceFate = Object.freeze({
  // Nothing.
  Stay: 0,
  // It stops, with a short glide.
  Cut: 1,
  // Its key is released.
  Release: 2,
  // It fades out.
  Fade: 3,
});

export function voiceLifecycleOnNewNote(action) { return (action === NewNoteAction.Continue
  ? VoiceFate.Stay : action === NewNoteAction.Off ? VoiceFate.Release : action === NewNoteAction.Fade ? VoiceFate.Fade : VoiceFate.Cut); }

export function voiceLifecycleOnDuplicate(old, note, sample, instrument, check, action) {
  if (!old.sounds) return VoiceFate.Stay;
  let same = (check === DuplicateCheck.Note ? old.note === note
    && old.instrument === instrument : check === DuplicateCheck.Sample
    ? old.sample === sample && old.instrument === instrument
    : check === DuplicateCheck.Instrument ? old.instrument === instrument : false);
  if (!same) return VoiceFate.Stay;
  return (action === DuplicateAction.Off ? VoiceFate.Release : action === DuplicateAction.Fade ? VoiceFate.Fade : VoiceFate.Cut);
}

export function voiceLifecycleSteal(voices) {
  let best = -1, level = 0, age = 0;
  for (let i = 0; i < voices.length; i++) {
    let v = voices[i];
    if (!v.sounds) return i;
    let loud = v.fading && v.level === 0 ? -1 : v.level;
    if (best < 0 || loud < level || (loud === level && v.age > age)) {
      best = i;
      level = loud;
      age = v.age;
    }
  }

  return best;
}
