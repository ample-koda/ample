// The bar in which a sequencer counts the notes of its channels (twin of SequencerMeter in src/Ample.Language): meter song (ample 4) counts bars of the song's
// meter, the two legacy words bars of four quarters, as ample 1 to 3 did. In 4/4 all are the same.
import { barBeats } from './meter.mjs';
import { blockVersion, songVersion } from './drum-grid.mjs';
import { playedParams } from './ample-steps.mjs';

export const SEQUENCER_METER_LEGACY = 'ample-legacy-v0.2.2';
export const SEQUENCER_METER_LEGACY_030 = 'ample-legacy-v0.3.0';
export const SEQUENCER_METER_SONG_FROM = 4;

/** Whether a meter word as written (empty when not written) counts bars of the song's meter in a sequencer of blockVersion (SequencerMeter.FollowsSong). */
export function sequencerFollowsSong(written, version) {
  const word = String(written ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim();
  if (word) return word !== SEQUENCER_METER_LEGACY && word !== SEQUENCER_METER_LEGACY_030;
  if (!Number.isInteger(version)) throw new Error('sequencerFollowsSong: the version of the block is needed');
  return version >= SEQUENCER_METER_SONG_FROM;
}

/** The quarters of a bar of a sequencer node ({ tpl, params, hasSections, ampleVersion }) of the song whose composition line is `project`. */
export function sequencerBarBeats(node, project, beatsPerBar = barBeats()) {
  const version = songVersion(project);
  return sequencerFollowsSong(playedParams(node, {}, version)?.meter, blockVersion(node, version)) ? beatsPerBar : 4;
}
