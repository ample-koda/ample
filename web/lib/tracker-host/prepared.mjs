// A tracker block that is ready to play in the browser: the twin of TrackerPrepared (src/Ample.Audio/Tracker/TrackerRun.cs).
import { TrackerPlayer, trackerNotes } from '../tracker/index.mjs';
import { decodeNotes, encodeNotes, lossSentences, notesOf } from './note-take.mjs';
import { trackerPlaces } from './run.mjs';
import { readTrackerSettings } from './settings.mjs';

export const INFO = 0;

/**
 * Makes a block ready.
 * block: { params, sections, notes, parts: [{ at, length }] }; loaded: { module, names, missing: [{ code, sentence }] }; bars: of a block without a placement;
 * notes: the take of the notes input ({ ppq, notes }) or null; limits of the core; prepare: where the plan comes from (walked.mjs). It throws an Error that names the code of what cannot be played.
 */
export function prepareTracker(block, loaded, clock, bars, notes, limits, signal = null, prepare = TrackerPlayer.prepare) {
  const places = trackerPlaces(block.parts, clock.samplesPerBar, bars, block.params?.placements === 'restart');
  const settings = readTrackerSettings(block, loaded, clock, places.longest, limits, signal);
  if (settings.problems.length > 0) throw new Error(`${settings.problems[0].message} (${settings.problems[0].code})`);
  const warnings = settings.warnings.map((w) => `${w.message} (${w.code})`);
  for (const gone of loaded.missing ?? []) {
    if (!settings.silentWhenMissing) throw new Error(`${gone.sentence} Put the file there, name another folder in samples, or write missing silent. (${gone.code})`);
    warnings.push(`${gone.sentence} It is silent. (${gone.code})`);
  }
  if (notes && block.params?.play !== 'patterns') settings.options = { ...settings.options, notes: decodeNotes(notes, settings, places, clock, loaded.module.format, warnings) };
  const plan = prepare(loaded.module, settings.options, limits, signal);
  for (const i of plan.issues) if (i.severity !== INFO) warnings.push(`${i.message} (${i.code})`);
  return { module: loaded.module, loaded, settings, plan, places, warnings };
}

/** The notes outputs of a block that is ready: { notes, notes1 … }, the losses go into warnings. wanted: the names that are asked for. */
export function preparedNotes(prepared, wanted, warnings = prepared.warnings, signal = null) {
  const { settings, plan, places } = prepared, routing = settings.routing, out = {};
  const lanes = [...routing.noteLanes.keys()].sort((a, b) => a - b).filter((n) => wanted.includes(`notes${n}`));
  if (!wanted.includes('notes') && lanes.length === 0) return out;
  const notes = notesOf(trackerNotes.events(plan, signal), places), channel = (i) => routing.midiChannelOf(i);
  if (wanted.includes('notes')) out.notes = encodeNotes(notes, settings.clock, channel);
  for (const lane of lanes) out[`notes${lane}`] = encodeNotes(notes.filter((n) => routing.takesNote(lane, n.first.channel, n.first.instrument)), settings.clock, channel);
  warnings.push(...lossSentences(trackerNotes.project(plan, {}, signal).losses));
  return out;
}
