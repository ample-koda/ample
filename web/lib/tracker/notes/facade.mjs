// The twin of src/Ample.Tracker/Notes/TrackerNotes.cs, written by hand: notes, movements and clip texts of a plan.
import { trackerNoteOptions } from '../model/notes.mjs';
import { controlTimelineOf } from './control-timeline.mjs';
import { NoteTimeline } from './note-timeline.mjs';
import { projectionOf } from './projection.mjs';

export const trackerNotes = {
  // { tracks, tempo, losses }; options that are left out have the values of TrackerNoteOptions.
  project: (plan, options = {}, signal = null) => projectionOf(plan, { ...trackerNoteOptions(), ...options }, signal),
  // The notes with exact frames, by frame and channel.
  events: (plan, signal = null) => NoteTimeline.of(plan, signal),
  // Steps { frame, value } from 0 to 1000; source is { kind, a, b } with a kind of TrackerControlKind.
  controls: (plan, source, signal = null) => controlTimelineOf(plan, { a: 0, b: 0, ...source }, signal),
};
