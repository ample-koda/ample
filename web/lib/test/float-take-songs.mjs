// Songs of one tempo in the versions whose takes are floats (ample 3 and 4), and the same songs with `takes 16`: the CLI builds them (tools/gen-float-take-vectors.mjs) and the
// preview of the browser is held against that (spec-tests/parity/client-float-takes.spec.ts). Only blocks whose preview is the build to the bit are here.
import { busSong, fadeSong, filterSong, sequencerSong, tempoMapSong, trackerSong } from '../tempo-map-references.mjs';

const effect = (name, line) => fadeSong('', 1, 3).replace(/fade ef at 1 for 3 \{[^}]*\}/, `${name} ef at 1 for 3 {\n  from fx.audio -> audio\n  ${line}\n}`);
const BLOCKS = {
  ...Object.fromEntries(['synth', 'bass', 'mda-dx10', 'mda-epiano', 'modal', 'macro'].map((type) => [type, tempoMapSong(type, '', 1, 3)])),
  sequencer: sequencerSong('', 1, 3), mixer: tempoMapSong('synth', '', 1, 3, undefined, { also: 'bass', mixed: true }), bus: busSong('', 1, 3),
  'tracker in a mixer': trackerSong('', 1, 3, { mixed: true }), filter: filterSong('', 1, 3), compressor: effect('compressor', 'threshold -24'), limiter: effect('limiter', 'ceiling -6'),
};
// what a 16-bit song makes of a sum or an effect is a rounding away from the build here, as it was before; the instruments are the build in both
const EXACT_IN_16 = new Set(['synth', 'bass', 'mda-dx10', 'mda-epiano', 'modal', 'macro', 'sequencer', 'filter']);
// of an ample 2 song with takes float the sums are floats and the master rounds them once, with dither; the synth stays 16 bit
const AMPLE_2 = new Set(['synth', 'mixer', 'bus']);

/** [{ name, song, bits }]: bits: of the master, 32 or 16. */
export const FLOAT_TAKE_SONGS = Object.entries(BLOCKS).flatMap(([name, song]) => [
  { name: `${name}, ample 4`, song: song.replace('takes 16  ', ''), bits: 32 },
  { name: `${name}, ample 3`, song: song.replace('takes 16  ', '').replace('ample 4', 'ample 3'), bits: 32 },
  ...(AMPLE_2.has(name) ? [{ name: `${name}, ample 2, takes float`, song: song.replace('ample 4  takes 16', 'ample 2  takes float'), bits: 16 }] : []),
  ...(EXACT_IN_16.has(name) ? [{ name: `${name}, ample 4, takes 16`, song, bits: 16 }] : []),
]);
