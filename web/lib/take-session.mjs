// The recording of a take (M25-W1): when it begins, which clock its notes follow and what ends it. Everything outside is given (the time, the player, the metronome), so a test runs it with a
// clock of its own. The rules are those of TakeSession in the Studio (src/Ample.Serendipity/MidiLive/TakeSession.cs); what is made of the messages is live-take.mjs.
// @ample:virtual-keyboard
import { buildTake } from './live-take.mjs';
import { createTakeClock } from './take-clock.mjs';
import { knobLanes } from './knob-take-writer.mjs';
import { besideKnobs } from './take-knobs.mjs';

const CAPTURE_MS = 120_000, MOST_HISTORY = 20_000, MOST_MESSAGES = 200_000, SAMPLE_MS = 40;
const NO_KNOBS = { open() {}, close: () => [], played: () => [], beside() {} };
const isStrike = (m) => m.kind === 'on' && m.value > 0;
const stands = (m) => m.kind === 'control' || m.kind === 'bend' || m.kind === 'channel-pressure';

/**
 * settings(): { click, countIn (bars), playSong, loopBars (a take without the song goes round in them), punchIn, punchOut (bars of the song, 0 is none) };
 * song(): { playing, beat, tempo, song (what plays), loop: { from, to } in beats or null }; playSong(): starts it; latency(): ms until a sound is heard;
 * metronome: { start({ tempo, beatsPerBar, from, until }) -> ms of beat 0, stop(), left() }; later(fn, ms) -> cancel;
 * knobs: the tape (web/app/knob-tape.js): open() when a take begins with the song, close() -> [{ block, name, ms, value }], played() -> what was turned without recording, beside([{ block, name,
 *   value }]): turned while the take listened, but not in its bars;
 * onChange(): the state changed; onFinish(take or null): a take ended, by Stop or because the song stopped, jumped or is another one.
 */
export function createTakeSession({ now, meter, settings, song, playSong, latency, metronome, later, knobs = NO_KNOBS, onChange = () => {}, onFinish = () => {} }) {
  let state = 'off', messages = [], history = [], startMs = 0, free = null, frame = {}, stretch = 0, played = null, cancelCount = null, began = 0, sampled = -Infinity;
  const clock = createTakeClock(), stood = new Map();   // the clock of the song; where every controller stands: a take begins with them
  const spot = () => ({ ...meter(), ...settings() });
  const go = (next) => { state = next; if (next === 'recording') began = now(); onChange(); };
  const before = (ms, list = stood.values()) => [...list].map((m) => ({ ...m, ms }));

  // a frame that starts at the place the song has at a moment, with the loop that plays there
  const inSong = (at, loop) => {
    const earlier = clock.lapsAt(at), from = Math.max(0, clock.beatAt(at) - earlier), goes = loop && loop.to > loop.from && from < loop.to;
    return { from, inSong: true, earlier, latency: latency(), ...(goes ? { loopFrom: loop.from, loopTo: loop.to } : {}) };
  };
  // the knobs on the beats of the notes: a knob is heard at once, and the person hears the song late by the output (TakeBuilder.Knobs)
  const turnedIn = (turns, end, by, { from = 0, loopFrom = 0, loopTo = 0, punchIn = null, punchOut = null, earlier = 0, latency: late = 0 }) => {
    const beatOf = (ms) => by.beatAt(ms - late) - earlier, last = Math.max(from, beatOf(end)), loops = loopTo > loopFrom && last > loopTo;
    return knobLanes(turns, beatOf, { first: Math.max(from, punchIn ?? from), last: Math.min(last, punchOut ?? last), loopFrom, loopTo: loops ? loopTo : 0 });
  };
  const build = (list, end, by, of, turns = []) => {
    const { tempo, beatsPerBar } = meter(), take = buildTake(list, { tempo, beatsPerBar, end, clock: by, frame: of }), turned = turns.length ? turnedIn(turns, end, by, of) : [];
    if (turned.length) take.knobs = turned;
    return turned.length || take.parts.some((part) => part.notes.length) ? take : null;
  };
  const beginFree = (ms, { tempo, beatsPerBar, loopBars }) => {
    free = createTakeClock({ ms, beat: 0, tempo });
    frame = loopBars > 0 ? { loopTo: loopBars * beatsPerBar } : {};
  };
  function beginWithSong(playing) {
    const at = now(), { tempo, beatsPerBar, click, punchIn, punchOut } = spot();
    clock.sample(at, playing.beat, playing.tempo, playing.loop);
    stretch = clock.stretch; played = playing.song; free = null; startMs = at;
    frame = inSong(at, playing.loop);
    if (punchIn > 0) frame.punchIn = (punchIn - 1) * beatsPerBar;
    if (punchOut > 0) frame.punchOut = (punchOut - 1) * beatsPerBar;
    messages = [...before(at - 1e6), ...messages.filter((m) => m.ms >= at - 1000)];   // a note just ahead of the song counts
    if (click) metronome.start({ tempo, beatsPerBar, from: frame.from }); else metronome.stop();
    knobs.open();
    go('recording');
  }
  function reset() {
    cancelCount?.(); cancelCount = null;
    metronome.stop(); knobs.close();   // a take that is cancelled drops them
    state = 'off'; messages = []; free = null; played = null;
  }
  function end(at) {
    const recorded = state === 'recording', turns = recorded ? knobs.close() : [], take = recorded ? build(messages, at, free ?? clock, frame, turns) : null;
    // a knob that was turned outside the punch only is in no curve: its value is written as without a take
    if (turns.length) knobs.beside(besideKnobs(turns, take?.knobs ?? []));
    reset(); onChange();
    if (recorded) onFinish(take);
  }
  // what was played last without recording: from the first note to the last message, or to now while a note is held
  function span() {
    const at = now();
    let gone = 0;
    while (gone < history.length && at - history[gone].ms > CAPTURE_MS) gone++;
    if (gone) history.splice(0, gone);
    const first = history.findIndex(isStrike);
    if (first < 0) return null;
    const open = new Set();
    for (const m of history) { const key = `${m.channel}:${m.number}`; if (isStrike(m)) open.add(key); else if (m.kind === 'on' || m.kind === 'off') open.delete(key); }
    return { first, from: history[first].ms, to: open.size ? at : history.at(-1).ms };
  }

  return {
    get state() { return state; },
    get active() { return state !== 'off'; },
    get waiting() { return state === 'waiting'; },
    /** Whether a take is recorded on its own, without the song: a knob has no bars to stand on then. */
    get loose() { return state === 'recording' && free !== null; },
    get waitsForSong() { return state === 'song'; },
    /** The beats that are left of the count-in, 0 without one. */
    get countLeft() { return state === 'counting' ? Math.max(1, metronome.left()) : 0; },
    get seconds() { return state === 'recording' ? (now() - began) / 1000 : 0; },
    /** The layer that is recorded, from 1; 0 without a loop. */
    get layer() {
      const { loopFrom = 0, loopTo = 0, earlier = 0 } = frame, round = loopTo - loopFrom;
      if (state !== 'recording' || !(round > 0)) return 0;
      const gone = free ? Math.floor(free.beatAt(now()) / round + 1e-9) * round : clock.lapsAt(now()) - earlier;
      return 1 + Math.max(0, Math.round(gone / round));
    },
    /** The seconds that Capture would take, 0 when nothing was played. */
    get captured() { const last = span(); return last ? Math.max(1, Math.round((last.to - last.from) / 1000)) : 0; },
    /** A message of the keys or pads, as it was played. */
    hear(message) {
      const m = { ...message, ms: now() };
      if (stands(m)) stood.set(`${m.kind}:${m.number}:${m.channel}:${m.drums}`, m);
      if (state === 'off') {
        if (history.length || m.kind === 'on') history.push(m);
        if (history.length > MOST_HISTORY) history.shift();
        return;
      }
      if (state === 'waiting') {
        if (!isStrike(m)) return;
        const s = spot();   // the first note is beat one of the take
        beginFree(m.ms, s); messages = before(m.ms - 1e6);
        if (s.click) metronome.start({ tempo: s.tempo, beatsPerBar: s.beatsPerBar, from: 0 });
        go('recording');
      }
      if (messages.length < MOST_MESSAGES) messages.push(m); else end(m.ms);
    },
    /** The player said something: where the song is, that it stopped or went to another place. Often while it plays. */
    follow() {
      const at = now(), playing = song();
      if (!playing.playing) {
        if (state === 'recording' && !free) { end(Math.max(clock.lastMs, startMs)); clock.break(); return; }
        clock.break();
        return;
      }
      if (state === 'recording' && !free && playing.song !== played) { end(Math.max(clock.lastMs, startMs)); clock.break(); return; }
      if (at - sampled < SAMPLE_MS && clock.known && state !== 'song') return;
      sampled = at;
      clock.sample(at, playing.beat, playing.tempo, playing.loop);
      if (state === 'off') clock.forget(at - CAPTURE_MS);
      else if (state === 'song') beginWithSong(playing);
      else if (state === 'recording' && !free && clock.stretch !== stretch) end(Math.max(clock.endOf(stretch), startMs));   // a jump: what comes after it is another place
    },
    /** Record: with a song that plays the take begins at once, in its place; else after the count-in, with the song when that was chosen, or at the first note. */
    arm() {
      reset();
      const s = spot(), playing = song(), count = Math.max(0, s.countIn) * s.beatsPerBar;
      if (playing.playing) { beginWithSong(playing); return; }
      if (!count) {
        if (s.playSong) { state = 'song'; onChange(); playSong(); return; }
        if (s.click) metronome.start({ tempo: s.tempo, beatsPerBar: s.beatsPerBar });
        go('waiting');
        return;
      }
      // beat one is where its click is heard; a note just ahead of it counts for the take (live-take.mjs)
      const zero = metronome.start({ tempo: s.tempo, beatsPerBar: s.beatsPerBar, from: -count, until: s.click && !s.playSong ? Infinity : 0 });
      if (!s.playSong) { beginFree(zero, s); messages = before(zero - 1e6); }
      cancelCount = later(() => {
        cancelCount = null;
        if (!s.playSong) { go('recording'); return; }
        state = 'song'; onChange();
        if (song().playing) beginWithSong(song()); else playSong();
      }, Math.max(0, zero - now()));
      go('counting');
    },
    cancel() { reset(); onChange(); },
    /** Stop: the take goes to onFinish. */
    finish() { if (state === 'recording') end(now()); else if (state !== 'off') { reset(); onChange(); } },
    /** The metronome is switched while a take runs. */
    clicks(on) {
      if (state !== 'recording') return;
      const { tempo, beatsPerBar } = meter(), beat = free ? free.beatAt(now()) : clock.beatAt(now()) - clock.lapsAt(now());
      if (on) metronome.start({ tempo, beatsPerBar, from: beat }); else metronome.stop();
    },
    /** Makes a take of what was played without recording, in its place in the song when that played along; or null. */
    capture() {
      const last = span();
      if (!last || state !== 'off') return null;
      const { tempo } = meter(), late = latency(), list = history.slice(last.first), from = last.from - late;
      const early = before(last.from - 1e6, [...stood.values()].filter((m) => !list.includes(m)));
      const withSong = clock.known && clock.covers(from, last.to);
      // a turn after the last note counts too, as long as the song played; the song has the last value of each knob already: Keep makes a curve of the turns that were heard with the song
      const turns = withSong ? knobs.played().filter((t) => t.ms >= last.from && clock.covers(from, t.ms - late)) : [];
      // the bars and the laps of the take go on to the last turn
      const end = Math.max(last.to, ...turns.slice(-1).map((t) => t.ms + 1));
      const take = withSong ? build([...early, ...list], end, clock, inSong(from, song().loop), turns) :
        build([...early, ...list], last.to, createTakeClock({ ms: last.from, beat: 0, tempo }), {});
      history = [];
      onChange();
      return take;
    },
    dispose() { reset(); },
  };
}
