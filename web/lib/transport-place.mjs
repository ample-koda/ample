// Where the song starts, and how the bar on top writes a place (issues 46, 62). Pure; the Studio has the same in StartPlace.cs, the shared cases are spec-tests/nectar/start-place.json.

/** The place to start at, inside the song: a start bar behind the end of a song that became shorter is its last bar. songBars 0: not known. */
export const startIn = (bar, songBars) => { const at = Math.max(1, Math.floor(Number(bar)) || 1); return songBars > 0 ? Math.min(at, songBars) : at; };

/**
 * How Play makes a song that is not built: 'exact' or 'live'. start: the value of transport.start; last: the way that was chosen last, on any visit; chosen: the choice of this visit, which wins.
 * Without any choice it is exact, as the page always did.
 */
export function playWay({ start, last = null, chosen = null }) {
  const known = (way) => (way === 'live' || way === 'exact' ? way : null);
  return known(chosen) ?? (start === 'build' ? 'exact' : start === 'fuse' || start === 'pulse' ? 'live' : known(last) ?? 'exact');
}

/** What Stop leaves: playing: the start bar again; standing still: bar 1. */
export const afterStop = (playing, startBar) => (playing ? startBar : 1);

/** "005:1:00": the bar, the beat of that bar and the hundredths of the beat. places: SongPlaces. */
export function barText(places, place) {
  const bar = Math.max(1, Math.floor(place + 1e-9)), [, bottom] = places.meterAt(bar), beats = ((place - bar) * places.beatsIn(bar) * bottom) / 4;
  const beat = Math.max(0, Math.floor(beats + 1e-9));
  return `${String(bar).padStart(3, '0')}:${beat + 1}:${String(Math.max(0, Math.floor((beats - beat) * 100 + 1e-6))).padStart(2, '0')}`;
}

/** "1:05.3" */
export function timeText(seconds) {
  const tenths = Math.floor(Math.max(0, seconds) * 10 + 1e-6), minutes = Math.floor(tenths / 600), rest = tenths - minutes * 600;
  return `${minutes}:${String(Math.floor(rest / 10)).padStart(2, '0')}.${rest % 10}`;
}

/** The clicks of a metronome between two places of the song: [{ at (bars), strong }], one for every beat of the meter, the first of a bar strong. */
export function clicksBetween(places, from, to) {
  const clicks = [];
  for (let bar = Math.max(1, Math.floor(from + 1e-9)); bar < to; bar++) {
    const [top] = places.meterAt(bar);
    for (let beat = 0; beat < top; beat++) {
      const at = bar + beat / top;
      if (at >= from - 1e-9 && at < to - 1e-9) clicks.push({ at, strong: beat === 0 });
    }
  }
  return clicks;
}
