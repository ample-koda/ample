// MIDI-learn for knobs (local-preview chunk 6.1, M25 LK7): the pure part. A controller (channel + CC number) is bound to a parameter of a block or to a
// command of the transport; the state serializes to one small JSON text: {"1:21":{"block":"tone","name":"high"}}. Optional fields of a binding:
// "encoding" (how the controller counts; missing is absolute), "takeover" (what happens when it stands elsewhere than the parameter; missing is pickup),
// and "command" instead of block and name. Held to spec-tests/twins/midi-learn.json.

export const ENCODINGS = ['absolute', 'relative64', 'twos', 'signbit'];
export const TAKEOVERS = ['direct', 'pickup', 'scale'];
export const COMMANDS = ['play', 'stop', 'record', 'metronome', 'previousBlock', 'nextBlock'];
/** Whether a word can be an action. One that this version does not know (of the Studio, or of a newer AMPLE) is kept and does nothing here. */
export const isAction = (word) => typeof word === 'string' && /^[a-zA-Z][a-zA-Z0-9]{0,39}$/.test(word);
/** What letting go does for an action that is on while its button is down. */
export const RELEASED = { play: 'stop', record: 'record', metronome: 'metronome' };
const MOST_BINDINGS = 512, MOST_NAME = 200;   // a saved text is data from disk

export const ccKey = (channel, cc) => `${channel}:${cc}`;
/** The key of a target: "block.name", or "command:play" for a command, "chosen:3" for the third knob of whatever block is chosen. */
export const targetKey = (target) => (target.command ? `command:${target.command}` : target.chosen ? `chosen:${target.chosen}` : `${target.block}.${target.name}`);

/** A CC value 0..127 as 0..1. */
export const ccToNorm = (value) => Math.max(0, Math.min(127, Number(value) || 0)) / 127;

/** The steps of a relative controller (clockwise is positive), or null for one that sends its position. */
export function stepsOf(value, encoding) {
  const v = Math.max(0, Math.min(127, Math.trunc(Number(value) || 0)));
  if (encoding === 'relative64') return v - 64;
  if (encoding === 'twos') return v === 64 ? 0 : v < 64 ? v : v - 128;
  if (encoding === 'signbit') return v < 64 ? v : 64 - v;
  return null;
}

/**
 * Recognises how a controller counts, from the first values it sends after it was learned (`see(value)`: the encoding as far as it can be told, or null when
 * it is too early). A knob with a place never sends the same value twice in a row; a knob that sends steps does so all the time, and the value says which kind.
 */
export function createEncodingGuess() {
  const MOST = 24, FEWEST = 4, FARTHEST = 15;   // values that are looked at; steps are small
  let seen = 0, same = 0, last = -1, other = false, low = false, below = false, above = false, high = false;
  return {
    get done() { return seen >= MOST; },
    see(value) {
      if (seen < MOST) {
        seen++;
        if (value === last) same++;
        last = value;
        const isLow = value >= 1 && value <= FARTHEST, isBelow = value >= 64 - FARTHEST && value < 64;
        const isAbove = value > 64 && value <= 64 + FARTHEST, isHigh = value >= 128 - FARTHEST;
        low ||= isLow; below ||= isBelow; above ||= isAbove; high ||= isHigh;
        other ||= !(isLow || isBelow || isAbove || isHigh);
      }
      if (seen < FEWEST) return null;
      if (other || same < 2) return 'absolute';
      if (high && !below && !above) return 'twos';
      if (low && above && !below && !high) return 'signbit';
      if ((below || above) && !low && !high) return 'relative64';
      return low && !below && !high ? 'twos' : 'absolute';
    },
  };
}

const STEP = 1 / 127, SAME = 1e-6;
/**
 * What one controller does to one parameter, without jumps. move(value, current) gives the new place 0..1 of the parameter, or null when it stays; `current`
 * is where the parameter is now, and settled(place) tells where it came after its own rounding (small steps add up on a coarse parameter). A place that
 * differs from that means that something else moved the parameter: the controller has to take it over again.
 */
export function createTakeover(encoding = 'absolute', takeover = 'pickup') {
  let knob = null, wanted = 0, landed = NaN, holds = false;   // where the controller stood last; the place before rounding; the place after it; whether it has the parameter
  const take = (place) => { holds = true; wanted = place; return place; };
  return {
    settled(place) { landed = place; },
    move(value, current) {
      if (!(Math.abs(current - landed) <= SAME)) { wanted = current; holds = false; }
      const steps = stepsOf(value, encoding);
      if (steps !== null) return steps === 0 ? null : (wanted = Math.max(0, Math.min(1, wanted + steps * STEP)));
      const place = ccToNorm(value), before = knob;
      knob = place;
      if (takeover === 'direct' || holds) return take(place);
      if (takeover === 'scale') {
        if (before === null) return Math.abs(place - wanted) <= STEP ? take(place) : null;   // the first message says where the controller stands
        const way = place - before, room = way > 0 ? 1 - before : before, left = way > 0 ? 1 - wanted : wanted;
        return way === 0 || room <= 0 ? null : (wanted = Math.max(0, Math.min(1, wanted + (way * left) / room)));
      }
      const near = Math.abs(place - current) <= STEP + SAME, passed = before !== null && (before - current) * (place - current) <= 0;
      return near || passed ? take(place) : null;
    },
  };
}

/** When a controller that is bound to a command presses it: a button goes up past the middle, or sends the same high value every time. */
export function createPress() {
  let before = null;
  return (value) => {
    const press = value >= 64 && (before === null || before < 64 || before === value);
    before = value;
    return press;
  };
}

const word = (value, list) => (list.includes(value) ? value : undefined);
const nameOk = (value) => typeof value === 'string' && value.length > 0 && value.length <= MOST_NAME;
const keyOk = (key) => /^(?:n:)?([1-9]|1[0-6]):(\d{1,2}|1[01]\d|12[0-7])$/.test(key);
const KNOWN = new Set(['block', 'name', 'command', 'chosen', 'encoding', 'takeover', 'device', 'min', 'max', 'invert', 'press']), MOST_EXTRA = 8;
/** The fields of a newer version: simple values, a few, so that writing the file does not lose them. */
const extras = (raw) => Object.fromEntries(Object.entries(raw).filter(([field, value]) => !KNOWN.has(field) && field.length <= 40
  && (typeof value === 'boolean' || typeof value === 'number' || (typeof value === 'string' && value.length <= MOST_NAME))).slice(0, MOST_EXTRA));
/** The part of the parameter that a control reaches: 0 to 1, the first below the last. */
function rangeOf({ min, max }) {
  const low = typeof min === 'number' && min > 0 && min < 1 ? min : 0, high = typeof max === 'number' && max > 0 && max < 1 ? max : 1;
  return low < high ? [low, high] : [0, 1];
}
/** A saved binding with only the fields it may have (a word that is not known is left out: its default), or null. */
function clean(raw, key = '') {
  if (!raw || typeof raw !== 'object') return null;
  const target = nameOk(raw.block) && nameOk(raw.name) ? { block: raw.block, name: raw.name } : isAction(raw.command) ? { command: raw.command }
    : Number.isInteger(raw.chosen) && raw.chosen >= 1 && raw.chosen <= 8 ? { chosen: raw.chosen } : null;
  if (!target) return null;
  const encoding = word(raw.encoding, ENCODINGS.slice(1)), takeover = word(raw.takeover, ['direct', 'scale']);   // the defaults are not written
  const [min, max] = rangeOf(raw);
  // a pad and an action are a press of themselves; a controller on a parameter is a knob, so there a button says so
  const press = raw.press === 'momentary' || (raw.press === 'toggle' && !target.command && key !== '' && !key.startsWith('n:')) ? raw.press : null;
  return {
    ...extras(raw), ...target, ...(encoding ? { encoding } : {}), ...(takeover ? { takeover } : {}), ...(nameOk(raw.device) ? { device: raw.device } : {}),
    ...(min > 0 ? { min } : {}), ...(max < 1 ? { max } : {}), ...(raw.invert === true ? { invert: true } : {}), ...(press ? { press } : {}),
  };
}
/** Where a parameter goes when its control stands at a place (0 to 1), with the range and the direction of the mapping, and the way back (held to the range). */
export function toParameter(mapping, place) { const [low, high] = rangeOf(mapping); return low + (mapping.invert ? 1 - place : place) * (high - low); }
export function toControl(mapping, value) {
  const [low, high] = rangeOf(mapping), place = Math.max(0, Math.min(1, (value - low) / (high - low)));
  return mapping.invert ? 1 - place : place;
}

/** The state: bindings by controller, and at most one target waiting for its controller. */
export function createLearnState(saved = null) {
  const bindings = new Map();
  let waiting = null, fresh = null;   // fresh: the controller that was bound last, while its encoding is guessed
  try {
    for (const [key, raw] of Object.entries(JSON.parse(saved || '{}'))) {
      const target = keyOk(key) && bindings.size < MOST_BINDINGS ? clean(raw, key) : null;
      if (target) bindings.set(key, target);
    }
  } catch { bindings.clear(); /* an unreadable saved text starts empty */ }
  return {
    bindings,
    get waiting() { return waiting; },
    /** Starts waiting for a controller for this target (replacing any other wait). */
    listen(target) { waiting = clean(target); },
    cancel() { waiting = null; },
    /** Binds the controller to the waiting target (the target loses its old controller; the controller loses its old target). Returns the target or null. */
    hear(channel, cc) {
      if (!waiting) return null;
      const target = waiting, at = ccKey(channel, cc);
      waiting = null;
      for (const [key, value] of bindings) if (targetKey(value) === targetKey(target)) bindings.delete(key);
      if (bindings.size >= MOST_BINDINGS && !bindings.has(at)) return null;
      bindings.set(at, target);
      fresh = target.command ? null : { key: at, guess: createEncodingGuess() };
      return target;
    },
    /** Binds a control to a target, whatever it did before; a target can have more controls. Returns whether there was room. */
    bind(key, target) {
      const made = keyOk(key) ? clean(target, key) : null;
      if (!made || (bindings.size >= MOST_BINDINGS && !bindings.has(key))) return false;
      bindings.set(key, made);
      fresh = null;
      return true;
    },
    /** A value of the controller that was bound last: its first values tell how it counts. Returns true when that changed the binding. */
    note(channel, cc, value) {
      const at = ccKey(channel, cc), bound = fresh?.key === at ? bindings.get(at) : null;
      if (!bound || fresh.guess.done) return false;
      const encoding = fresh.guess.see(value);
      if (!encoding || encoding === (bound.encoding ?? 'absolute')) return false;
      bindings.set(at, clean({ ...bound, encoding }, at));
      return true;
    },
    /** Chooses the encoding or the takeover of a controller by hand. Returns whether it is bound. */
    change(key, patch) {
      const old = bindings.get(key), next = old && clean({ ...old, ...patch }, key);
      if (!next) return false;
      if (fresh?.key === key) fresh = null;   // the choice stands
      bindings.set(key, next);
      return true;
    },
    lookup(channel, cc) { return bindings.get(ccKey(channel, cc)) || null; },
    controllerOf(target) { for (const [key, value] of bindings) if (targetKey(value) === targetKey(target)) return key; return null; },
    clear(target) { for (const [key, value] of bindings) if (targetKey(value) === targetKey(target)) bindings.delete(key); },
    serialize() { return JSON.stringify(Object.fromEntries(bindings)); },
  };
}

const PITCHES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];
/** The key of a control as text for a label: "CC 21", "CC 21 ch 3" for another channel than 1, "note E2" for a pad or key. */
export function ccLabel(key) {
  const [first, second, third] = String(key).split(':'), isNote = first === 'n', channel = Number(isNote ? second : first), number = Number(isNote ? third : second);
  return `${isNote ? `note ${PITCHES[number % 12]}${Math.floor(number / 12) - 1}` : `CC ${second}`}${channel > 1 ? ` ch ${channel}` : ''}`;
}
