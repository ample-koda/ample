// Which drum a pad plays (M25, contract part 8). A pad sends a note; a mapping gives that note another drum: a voice of the kit by its name, or a General MIDI drum. Pure.
import { laneOfNote } from './live-drums-model.mjs';

/** The voices of a kit and the note each one is played and written with. */
export const VOICES = [
  ['kick', 36], ['snare', 38], ['hat', 42], ['hat-open', 46], ['clap', 39], ['rim', 37], ['tom-low', 41], ['tom', 45], ['tom-hi', 50], ['crash', 49], ['ride', 51],
];
const NOTE_OF = new Map(VOICES);
/** The drums of General MIDI in families, for a song without a kit: [family, [[note, name]]]. */
export const FAMILIES = [
  ['Kicks', [[36, 'Kick'], [35, 'Kick 2']]], ['Snares', [[38, 'Snare'], [40, 'Snare 2'], [37, 'Side stick'], [39, 'Clap']]],
  ['Hats', [[42, 'Closed hat'], [44, 'Pedal hat'], [46, 'Open hat']]],
  ['Toms', [[41, 'Floor tom'], [43, 'Floor tom 2'], [45, 'Low tom'], [47, 'Mid tom'], [48, 'Mid tom 2'], [50, 'High tom']]],
  ['Cymbals', [[49, 'Crash'], [57, 'Crash 2'], [55, 'Splash'], [52, 'China'], [51, 'Ride'], [59, 'Ride 2'], [53, 'Ride bell']]],
  ['Percussion', [
    [54, 'Tambourine'], [56, 'Cowbell'], [58, 'Vibraslap'], [60, 'High bongo'], [61, 'Low bongo'], [62, 'Muted conga'], [63, 'Open conga'], [64, 'Low conga'], [65, 'High timbale'],
    [66, 'Low timbale'], [67, 'High agogo'], [68, 'Low agogo'], [69, 'Cabasa'], [70, 'Maracas'], [71, 'Short whistle'], [72, 'Long whistle'], [73, 'Short guiro'], [74, 'Long guiro'],
    [75, 'Claves'], [76, 'High wood block'], [77, 'Low wood block'], [78, 'Muted cuica'], [79, 'Open cuica'], [80, 'Muted triangle'], [81, 'Open triangle'],
  ]],
];
const GENERAL = new Map(FAMILIES.flatMap(([, drums]) => drums));
/** Two by eight pads, pad 1 at the bottom left, as a Launchkey has them: from the top left, the place and the note of each. */
export const TWO_BY_EIGHT = [...Array.from({ length: 8 }, (_, i) => [9 + i, [40, 41, 42, 43, 48, 49, 50, 51][i]]), ...Array.from({ length: 8 }, (_, i) => [1 + i, [36, 37, 38, 39, 44, 45, 46, 47][i]])]
  .map(([place, note]) => ({ place, note }));
const MOST_PADS = 128, isNote = (note) => Number.isInteger(note) && note >= 0 && note <= 127;

/** A map of pads from outside: { note: { drum } | { pitch } } with only what is valid. */
export function cleanPads(saved) {
  const entries = Object.entries(saved && typeof saved === 'object' ? saved : {}).map(([note, to]) => [Number(note), to]);
  return Object.fromEntries(entries.filter(([note, to]) => isNote(note) && to && (NOTE_OF.has(to.drum) || isNote(to.pitch))).slice(0, MOST_PADS)
    .map(([note, to]) => [note, NOTE_OF.has(to.drum) ? { drum: to.drum } : { pitch: to.pitch }]));
}
/** The note a pad plays: its own, or the one of the drum it was given. */
export const padNote = (map, note) => { const to = map[note]; return to ? to.pitch ?? NOTE_OF.get(to.drum) : note; };
/** What a pad plays in words; kit: whether the song has a drums block; own(note): the name of a sound file of its own. Null when the kit has no such voice. */
export function drumOf(map, note, kit, own = () => null) {
  const sounds = padNote(map, note);
  return own(sounds) ?? (kit ? laneOfNote(sounds) : GENERAL.get(sounds) ?? null);
}
