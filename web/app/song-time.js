// The places of the song that is open, for every view and player that turns a bar into seconds or back (web/lib/song-places.mjs), kept until the song changes.
import { BarTicks } from '../lib/bar-ticks.mjs';
import { ClipBars } from '../lib/clip-bars.mjs';
import { SongPlaces } from '../lib/song-places.mjs';
import { S, flat } from './store.js';

let kept = null;

/** The places of the open song. */
export function songPlaces() {
  const project = S.doc?.project ?? null;
  if (!kept || kept.of !== project) kept = { of: project, places: new SongPlaces(project) };
  return kept.places;
}

/** Whether the open song has later tempos or meters. */
export const songChanges = () => Boolean(S.doc?.project?.timeline?.length);

/** What the players take as the time of the song: its places when it has later tempos or meters, else its one tempo. */
export const songTime = () => (songChanges() ? songPlaces() : S.doc?.project?.tempo);

/** The bar of the song where a block starts. */
export const originOf = (node) => (node?.parts?.length ? Math.max(1, Math.min(...node.parts.map((p) => p.at))) : 1);

/** The bars of a clip, counted from the bar where it starts. */
export const barsOfClip = (node) => ClipBars.of(S.doc?.project, originOf(node));

/** The bars of a clip in the ticks of its notes text. */
export const ticksOfClip = (node, ppq) => new BarTicks(barsOfClip(node), ppq);

/**
 * The clock of a clip, counted in quarter notes and seconds from the bar where it starts: { secondsAt(beat), beatAt(seconds), bpmAt(beat) } (the interface of
 * tempoMap in web/lib/audio-clock.mjs). With one tempo in the song it is that tempo.
 */
export function clipClock(node) {
  if (!songChanges()) {
    const bpm = Number(S.doc?.project?.tempo) || 120;
    return { secondsAt: (beat) => (beat * 60) / bpm, beatAt: (seconds) => (seconds * bpm) / 60, bpmAt: () => bpm };
  }
  const places = songPlaces().from(originOf(node));
  return {
    secondsAt: (beat) => places.secondsAt(places.barsOfQuarters(beat)),
    beatAt: (seconds) => places.quartersAt(places.barsAt(seconds)),
    bpmAt: (beat) => places.tempoAt(places.barsOfQuarters(beat)),
  };
}

/** The tempo where a block starts. */
export const tempoOfBlock = (node) => songPlaces().tempoAt(originOf(node));

/** The quarter-note beats of the bar where a block starts. */
export const beatsOfBlock = (node) => songPlaces().beatsIn(originOf(node));

/** The places of a block, counted from its own bar 1; by its id. */
export const placesOfBlock = (id) => songPlaces().from(originOf(flat().nodes.find((n) => n.id === id)));

/** The seconds from the start of the song (or of a block, with its places) to a number of quarter notes after it. */
export const secondsOfQuarters = (quarters, places = songPlaces()) => places.secondsAt(places.barsOfQuarters(quarters));

/**
 * How a text of a block that counts its times in bars from the start of the block is read (the fixes of autotune, the events of rewind), in units of which there
 * are `rate` in a second: the length of a bar, or in a song with later tempos or meters { at(bars): the units before that many bars, lengthAt(units): the
 * length of the bar that plays there }.
 */
export function barTimes(id, rate) {
  const places = placesOfBlock(id);
  if (!songChanges()) return Math.round(places.barSeconds * rate);
  return {
    at: (bars) => places.secondsAt(1 + bars) * rate,
    lengthAt: (units) => places.lengthOf(Math.max(1, Math.floor(places.barsAt(units / rate) + 1e-9)), 1) * rate,
  };
}
