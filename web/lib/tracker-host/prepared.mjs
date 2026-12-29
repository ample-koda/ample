// A tracker block that is ready to play in the browser: the twin of TrackerPrepared (src/Ample.Audio/Tracker/TrackerRun.cs).
import { TrackerPlayer, trackerNotes } from '../tracker/index.mjs';
import { optionRulesText as trackerOptionsKey } from '../tracker/playing/option-rules.mjs';
import { decodeNotes, encodeNotes, lossSentences, notesOf } from './note-take.mjs';
import { planOf, trackerPlaces } from './run.mjs';
import { readTrackerSettings } from './settings.mjs';
import { notesOnSong } from './song-time.mjs';
import { notesMoved } from './tempo-map.mjs';

export const INFO = 0;

/**
 * Makes a block ready.
 * block: { params, sections, notes, parts: [{ at, length }] }; loaded: { module, names, missing: [{ code, sentence }] }; bars: of a block without a placement;
 * notes: the take of the notes input ({ ppq, notes }) or null; limits of the core; prepare: where the plan comes from (walked.mjs). It throws an Error that names the code of what cannot be played.
 */
export function prepareTracker(block, loaded, clock, bars, notes, limits, signal = null, prepare = TrackerPlayer.prepare) {
  const places = trackerPlaces(block.parts, clock.samplesPerBar, bars, block.params?.placements === 'restart', clock.song);
  const settings = readTrackerSettings(block, loaded, clock, places.longest, limits, signal, places);
  if (settings.problems.length > 0) throw new Error(`${settings.problems[0].message} (${settings.problems[0].code})`);
  const warnings = settings.warnings.map((w) => `${w.message} (${w.code})`);
  for (const gone of loaded.missing ?? []) {
    if (!settings.silentWhenMissing) throw new Error(`${gone.sentence} Put the file there, name another folder in samples, or write missing silent. (${gone.code})`);
    warnings.push(`${gone.sentence} It is silent. (${gone.code})`);
  }
  if (notes && block.params?.play !== 'patterns') {
    const given = clock.song ? notesOnSong(notes, clock, block.parts, bars) : { take: notes, clock };
    settings.options = { ...settings.options, notes: decodeNotes(given.take, settings, places, given.clock, loaded.module.format, warnings) };
  }
  const plan = prepare(loaded.module, settings.options, limits, signal);
  for (const i of plan.issues) if (i.severity !== INFO) warnings.push(`${i.message} (${i.code})`);
  // a placement that begins the module again follows the tempos at its own place: a first tempo, a map and notes of its own, so a plan of its own
  const { song } = clock, made = new Map([[trackerOptionsKey(settings.options), plan]]);
  const plans = settings.each.map((options, i) => {
    if (i === 0) return plan;
    const own = { ...options, notes: notesMoved(settings.options.notes, song, song.from(song.barAt(places.parts[i].start))) }, key = trackerOptionsKey(own);
    if (!made.has(key)) made.set(key, prepare(loaded.module, own, limits, signal));
    return made.get(key);
  });
  return { module: loaded.module, loaded, settings, plan, plans: made.size > 1 ? plans : [], places, warnings };
}

/** The notes outputs of a block that is ready: { notes, notes1 … }, the losses go into warnings. wanted: the names that are asked for. */
export function preparedNotes(prepared, wanted, warnings = prepared.warnings, signal = null) {
  const { settings, plan, places } = prepared, routing = settings.routing, out = {};
  const lanes = [...routing.noteLanes.keys()].sort((a, b) => a - b).filter((n) => wanted.includes(`notes${n}`));
  if (!wanted.includes('notes') && lanes.length === 0) return out;
  const notes = notesOf((part) => trackerNotes.events(planOf(prepared, part), signal), places), channel = (i) => routing.midiChannelOf(i);
  if (wanted.includes('notes')) out.notes = encodeNotes(notes, settings.clock, channel);
  for (const lane of lanes) out[`notes${lane}`] = encodeNotes(notes.filter((n) => routing.takesNote(lane, n.first.channel, n.first.instrument)), settings.clock, channel);
  warnings.push(...lossSentences(trackerNotes.project(plan, {}, signal).losses));
  return out;
}
