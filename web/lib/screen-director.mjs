// Decides what the device screens show (M25): the resting screen, what lasts (a count-in, a take) and what comes up for a moment and goes again. It knows no device and draws nothing.
// The twin of ScreenDirector (src/Ample.Serendipity/Screens/ScreenDirector.cs); both are held to spec-tests/twins/screen-director.json.
import { MOST_BARS, MOST_CELLS, screenModel } from './device-screens.mjs';
import { findCurve } from './device-curves.mjs';

/** How long something is shown, in milliseconds. */
export const SPLASH_MS = 3000, SPLASH_WAIT_MS = 3000, SPLASH_LEAST_MS = 1500, MOMENT_MS = 1500, TRANSPORT_MS = 900, MESSAGE_MS = 2500, WAITING_MS = 10_000, CHOICE_MS = 2000;
const LOOK_MS = 100;   // how often Performance is asked
/** Whether a drawing says more than the text a device has of its own: everything that comes up for a moment, and what is heard or counted. */
export const gains = (kind) => !['rest', 'transport', 'blank'].includes(kind);

/** The first two lines at rest: the chosen block; without one the song and the own sound of the keys, or the one of them that is there. of: { block(), song(), sound() }. */
export function restingLines(of) {
  const block = of.block(), song = of.song?.() ?? null, sound = of.sound?.() ?? null;
  if (block !== null && block !== undefined) return { title: 'AMPLE', name: block };
  return song !== null && sound !== null ? { title: song, name: sound } : { title: 'AMPLE', name: song ?? sound ?? '' };
}

/**
 * feed: { song() and sound() (the name of the song and of the own sound of the keys, or null),
 *   block(), beatsPerBar(), tempo(), beat(), playing(), recording(), countIn() (the beats of the count-in that runs, or 0), level() -> [left, right],
 *   waiting() -> { id, name, lane } | null (a clip or a scene of Performance), isPlaying(id) }; now(): milliseconds; changed(): something else may be shown.
 * Without `on` nothing is read or made.
 */
export function createScreenDirector({ feed, now, changed = () => {} }) {
  let moment = null, ends = 0, lit = 0, known = false, played = false, recorded = false, takeSince = 0, countSince = null, lookedAt = -Infinity, watched = null;
  let splashWaits = false;   // no screen took the logo yet
  const isSplashNew = (at) => moment?.kind === 'splash' && (splashWaits || at - moment.since < SPLASH_LEAST_MS);
  let held = false, inHeld = false, fresh = 0, over = 0;   // Shift is down; the moment came up in it
  let on = false, cells = [], model = screenModel(), text = { title: '', name: '', value: '' };

  function follow(at) {   // Play, Stop, a take, a count-in and Performance are seen here, whoever started them
    const playing = feed.playing(), recording = feed.recording(), counting = feed.countIn() > 0;
    countSince = counting ? countSince ?? at : null;
    if (recording && (!recorded || counting)) takeSince = at;
    if (known && playing !== played && !recording && moment?.kind !== 'splash') { moment = { kind: 'transport', since: at }; ends = at + TRANSPORT_MS; }
    known = true; played = playing; recorded = recording;
    if (at - lookedAt < LOOK_MS) return;
    lookedAt = at;
    const waits = feed.waiting(), clip = (one, isPlaying, lasts) => { moment = { kind: 'perform', since: at, title: one.lane, name: one.name, playing: isPlaying }; ends = at + lasts; };
    if (waits) { if (watched?.id !== waits.id) clip(waits, false, WAITING_MS); }
    else if (watched) { if (feed.isPlaying(watched.id)) clip(watched, true, MOMENT_MS); else if (moment?.kind === 'perform') moment = null; }
    watched = waits;
  }
  function restingModel() {
    const { title, name } = restingLines(feed);
    return title === 'AMPLE' ? { name: name || title } : { name: title, title: name };   // the song and the sound: two lines
  }
  function last(at) {   // what stays: a count-in, a take or the resting screen
    const kind = countSince !== null ? 'count' : recorded ? 'record' : 'rest', beats = (since) => ((at - since) * feed.tempo()) / 60_000;
    return {
      kind, ...restingModel(),
      ...(countSince !== null ? { count: Math.max(1, Math.ceil(feed.countIn() - beats(countSince))) } : {}), ...(recorded ? { length: beats(takeSince) } : {}),
    };
  }
  function tell() {
    const at = now();
    follow(at);
    if (moment && at >= ends && !(held && inHeld)) moment = null;
    const shown = moment && (moment.kind === 'splash' || countSince === null) ? moment : last(at), [left, right] = feed.level();
    model = screenModel({ ...shown, tempo: feed.tempo(), beatsPerBar: feed.beatsPerBar(), beat: feed.beat(), cells, left, right, lit, fresh, over });
    if (model.kind === 'rest' || model.kind === 'transport') model.playing = played;
    // the lines a device shows in Text: what has no text of its own shows the resting lines
    text = model.kind === 'splash' ? { title: 'AMPLE', name: model.name, value: model.value }
      : ['knob', 'bars', 'place', 'message'].includes(model.kind) ? { title: model.title, name: model.name, value: model.value }
        : { ...restingLines(feed), value: `${Math.floor(feed.tempo() + 0.5)} BPM` };
    changed();
  }
  function begin(kind, lasts, title, name, value, more = {}) {
    if (!on) return;
    const at = now();
    if (kind === 'drums' && isSplashNew(at)) return;   // the pads become drums when the device comes, and it is played at once
    moment = { kind, since: moment?.kind === kind && kind !== 'splash' ? moment.since : at, title, name, value, ...more };
    ends = at + lasts; inHeld = held;
    tell();
  }
  return {
    get on() { return on; }, set on(value) { on = value; },
    get cells() { return cells; }, set cells(value) { cells = value; },
    get model() { return model; },
    get text() { return text; },
    /** The logo: SPLASH_MS from the moment a screen took it (taken), and SPLASH_WAIT_MS at the most without one. */
    splash(product, line, device) { splashWaits = on; begin('splash', SPLASH_WAIT_MS, product, line, device); },
    get splashWaits() { return splashWaits && moment?.kind === 'splash'; },
    taken(at) {
      if (!on || !splashWaits || moment?.kind !== 'splash' || at < moment.since) return;
      splashWaits = false; moment.since = at; ends = at + SPLASH_MS; tell();
    },
    /** A key, pad, knob or button was used: the logo makes room, once it was seen. */
    touch() { if (on && moment?.kind === 'splash' && !isSplashNew(now())) { moment = null; tell(); } },
    /** A parameter turns; all: the values of its block for a curve, [{ name, norm, text }]; moving: which of them it is. */
    knob(block, name, value, norm, all, moving) { if (on) begin('knob', MOMENT_MS, block, name, value, { norm, curve: findCurve(all, moving) }); },
    /** A volume or a send turns, or their page is chosen; bars: positions 0 to 1; marked: the one that moves, or -1. */
    bars: (title, name, value, bars, marked) => begin('bars', MOMENT_MS, title, name, value, { bars: bars.slice(0, MOST_BARS), marked }),
    place: (title, name, value) => begin('place', MOMENT_MS, title, name, value),
    /** A sound was chosen. again: the button is held, and this is not its first step. */
    choice(title, name, again = false) { if (held && !again) over++; begin('place', CHOICE_MS, title, name, ''); },
    /** Shift of the device is down: it shows a picture of its own then. What came up meanwhile stays until Shift goes up, and is sent again and shown for CHOICE_MS from there. */
    get held() { return held; },
    set held(value) {
      if (held === value) return;
      held = value;
      if (held || !on || !moment || !inHeld) return;
      ends = now() + CHOICE_MS; inHeld = false; fresh++;
      tell();
    },
    message: (title, name, value) => begin('message', MESSAGE_MS, title, name, value),
    /** A pad in Drum mode was hit or let go. */
    strike(cell, hit, name) {
      if (!on || cell < 0 || cell >= MOST_CELLS) return;
      lit = hit ? lit | (1 << cell) : lit & ~(1 << cell);
      if (hit) begin('drums', MOMENT_MS, '', name, ''); else if (moment?.kind === 'drums') tell();
    },
    drums() { lit = 0; begin('drums', MOMENT_MS, '', '', ''); },
    /** About twenty times a second while there is a screen. */
    poll() { if (on) tell(); },
  };
}
