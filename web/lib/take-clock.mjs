// Where in the song a moment was (M25-W1). The player tells its place now and then (sample); a moment between two samples is worked out with the tempo, from the mean of the
// samples around it, so the steps of the audio buffer do not reach the notes. When the song goes round its loop the place keeps growing (every lap lies after the one before);
// a jump begins a new stretch. The twin of TakeClock (src/Ample.Serendipity/MidiLive/TakeClock.cs); both are held to spec-tests/twins/live-take.json. Times are milliseconds. Pure.

const JUMP_MS = 150, NEAR_MS = 1000;   // a place further off than this is a jump and not a late sample; the samples around a moment that count for it
const tempoOf = (tempo) => (Number.isFinite(tempo) && tempo > 0 ? tempo : 120);

/** first: { ms, beat, tempo } for a clock that runs at one tempo from one moment. */
export function createTakeClock(first = null) {
  const places = first ? [{ ms: first.ms, song: first.beat, beat: first.beat, tempo: tempoOf(first.tempo), stretch: 0 }] : [];
  let stretch = 0;
  const at = (ms) => {   // the last place at or before a moment, or the first one
    let low = 0, high = places.length;
    while (low < high) { const mid = (low + high) >> 1; if (places[mid].ms <= ms) low = mid + 1; else high = mid; }
    return Math.max(0, low - 1);
  };
  return {
    get known() { return places.length > 0; },
    get lastMs() { return places.at(-1)?.ms ?? 0; },
    /** The number of the stretch that runs now: another number after a jump. */
    get stretch() { return places.at(-1)?.stretch ?? stretch; },
    /** The place of the song at a moment, in beats from its start; loop: { from, to } in beats while one plays, or null. */
    sample(ms, songBeat, tempo, loop = null) {
      if (!Number.isFinite(songBeat)) return;
      const now = tempoOf(tempo), last = places.at(-1);
      if (!last || last.stretch !== stretch) { places.push({ ms, song: songBeat, beat: songBeat, tempo: now, stretch }); return; }
      if (ms < last.ms) return;
      const expected = last.song + ((ms - last.ms) / 60000) * last.tempo, off = songBeat - expected, near = (JUMP_MS / 60000) * now;
      let laps = 0;
      if (Math.abs(off) > near && loop && loop.to > loop.from) { const length = loop.to - loop.from; laps = Math.max(0, Math.round(-off / length)) * length; }
      if (Math.abs(off + laps) > near) { stretch++; places.push({ ms, song: songBeat, beat: songBeat, tempo: now, stretch }); return; }
      places.push({ ms, song: songBeat, beat: last.beat + (songBeat - last.song) + laps, tempo: now, stretch });
    },
    /** The song stopped: what comes next is a new stretch. */
    break() { if (places.length && places.at(-1).stretch === stretch) stretch++; },
    /** Forgets the places before a moment. */
    forget(ms) { let gone = 0; while (gone < places.length && places[gone].ms < ms) gone++; places.splice(0, gone); },
    /** Whether the song played all the time between two moments, without a jump. */
    covers(from, to) {
      if (!places.length || places[0].ms > from) return false;
      const a = places[at(from)], b = places[at(to)];
      return a.stretch === b.stretch && b.stretch === places.at(-1).stretch && to - b.ms <= 1000;
    },
    /** The beats of the laps the loop had gone round at a moment: the beat of the clock less this is the place in the song. */
    lapsAt(ms) { if (!places.length) return 0; const p = places[at(ms)]; return p.beat - p.song; },
    /** The last moment of a stretch, or 0. */
    endOf: (number) => places.findLast((p) => p.stretch === number)?.ms ?? 0,
    /** The beat of a moment, growing over the laps of a loop. */
    beatAt(ms) {
      if (!places.length) return 0;
      const here = at(ms), own = places[here].stretch;
      let sum = 0, count = 0;
      const take = (p) => { sum += p.beat + ((ms - p.ms) / 60000) * p.tempo; count++; };
      for (let i = here; i >= 0 && places[i].stretch === own && ms - places[i].ms <= NEAR_MS; i--) take(places[i]);
      for (let i = here + 1; i < places.length && places[i].stretch === own && places[i].ms - ms <= NEAR_MS; i++) take(places[i]);
      if (!count) take(places[here]);
      return sum / count;
    },
  };
}
