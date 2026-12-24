// MIDI clock (M25, LK9), without ports or timers of its own: the clock that AMPLE sends, the tempo of a clock that comes in, and who leads. 24 clocks a beat.
export const CLOCKS_PER_BEAT = 24;
const START = 0xfa, CONTINUE = 0xfb, STOP = 0xfc, CLOCK = 0xf8, POSITION = 0xf2, AHEAD_MS = 100;

/**
 * Sends the clock of a song that plays. tick(state) about 40 times a second with { playing, beat (what is heard now), tempo }; send(bytes, at): a message at a time (ms of now()).
 * Start at the beginning of the song (its first sixteenth: a player is seen a moment after it started, and the clocks of that moment follow at once), else the position (in sixteenths) and
 * Continue; every clock is planned at most 100 ms ahead. A jump sends Stop, the new position and Continue. The rules of ClockOut in the Studio (MidiSongClock.cs), which sends each clock when
 * it is due.
 */
export function createClockSender({ send, now }) {
  let runs = false, next = 0, from = null;   // next: the clock that is sent next, counted from beat 0; from: where the song was, and when
  const stop = () => { if (runs) send([STOP], now()); runs = false; };
  function start(beat, tempo) {
    runs = true;
    if (beat < 0.25) { send([START], now()); next = 0; return; }
    const sixteenth = Math.max(0, Math.ceil(beat * 4 - 1e-6)), at = now() + ((sixteenth / 4 - beat) * 60_000) / tempo;
    const place = Math.min(sixteenth, 0x3fff);
    send([POSITION, place & 0x7f, place >> 7], now()); send([CONTINUE], at);
    next = (sixteenth * CLOCKS_PER_BEAT) / 4;
  }
  return {
    stop,
    tick({ playing, beat, tempo }) {
      if (!playing || !(tempo > 0)) { stop(); from = null; return; }
      const at = now(), expected = from && from.beat + ((at - from.at) * from.tempo) / 60_000;
      if (runs && expected !== null && Math.abs(beat - expected) > 0.25) stop();   // a jump, or a loop that went round
      from = { beat, at, tempo };
      if (!runs) start(beat, tempo);
      // the last clock in the time ahead, counted in clocks: in milliseconds the same clock is in or out by the rounding
      const last = Math.floor((beat + (AHEAD_MS * tempo) / 60_000) * CLOCKS_PER_BEAT + 1e-6);
      for (; next <= last; next++) send([CLOCK], Math.max(at, at + ((next / CLOCKS_PER_BEAT - beat) * 60_000) / tempo));
    },
  };
}

/** The tempo of a clock that comes in: hear(at) for each clock (ms); bpm(at): over the last beat, or null without a clock for half a second. */
export function createClockMeter() {
  const times = [];
  return {
    hear(at) { times.push(at); if (times.length > CLOCKS_PER_BEAT + 1) times.shift(); },
    bpm(at) {
      if (times.length < 7 || at - times.at(-1) > 500) return null;
      return (60_000 * (times.length - 1)) / ((times.at(-1) - times[0]) * CLOCKS_PER_BEAT);
    },
  };
}

/**
 * A device leads or follows, never both (contract D13). settings: { source: '' (AMPLE) or a device, send: { device: true } }; changed: 'source' or the device whose Send clock was switched.
 * Gives { settings, stopped }: stopped is the device that no longer gets the clock because it leads now. A device that leads cannot be switched on.
 */
export function settleClock({ source, send }) {
  if (!source || !send[source]) return { settings: { source, send }, stopped: null };
  return { settings: { source, send: { ...send, [source]: false } }, stopped: source };
}
