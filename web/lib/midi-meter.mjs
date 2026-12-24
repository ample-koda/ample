// The bar of the notes a midi block hands on and a gm or midi-render plays (twin of MidiMeter in src/Ample.Language): meter song (ample 3) counts the notes in
// bars of the song's meter, meter ample-legacy-v0.2.2 in bars of four quarters in every meter, as ample 1 and 2 did. In 4/4 both are the same.
import { barBeats } from './meter.mjs';
export { barFraction } from './meter.mjs';
import { blockVersion, songVersion } from './drum-grid.mjs';
import { playedParams } from './ample-steps.mjs';

export const MIDI_METER_SONG = 'song';
export const MIDI_METER_LEGACY = 'ample-legacy-v0.2.2';
export const MIDI_METER_SONG_SINCE = 3;

/** Whether a meter word as written (empty when not written) counts bars of the song's meter in a block of blockVersion (MidiMeter.FollowsSong). */
export function midiFollowsSong(written, version) {
  const word = String(written ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim();
  if (word) return word !== MIDI_METER_LEGACY;
  if (!Number.isInteger(version)) throw new Error('midiFollowsSong: the version of the block is needed');
  return version >= MIDI_METER_SONG_SINCE;
}

/** The quarters of a bar of the notes: the song's beats per bar when the block follows the song, else 4. */
export const midiBarBeats = (written, version, beatsPerBar = barBeats()) => (midiFollowsSong(written, version) ? beatsPerBar : 4);

/** The quarters of the bar in which a graph node places the notes it plays: a gm or midi-render by its meter word, every other instrument by the song. */
export const playsNotesIn = (node, project, beatsPerBar = barBeats()) => (['gm', 'midi-render'].includes(node?.tpl) ? nodeBarBeats(node, project, beatsPerBar) : beatsPerBar);

/**
 * The quarters of a bar of the notes of a graph node ({ tpl, params, hasSections, ampleVersion }) of the song whose composition line is `project`:
 * its meter word as the build reads it (the steps write the legacy word into an older block), else the version it is read as.
 */
export function nodeBarBeats(node, project, beatsPerBar = barBeats()) {
  const version = songVersion(project);
  return midiBarBeats(playedParams(node, {}, version)?.meter, blockVersion(node, version), beatsPerBar);
}
