// The knobs of a take beside its notes: which of them the chosen bars keep, what they are called, and what is read back from the browser. The rules of the Studio: TakeEdit.KeepKnobs, TakeWords and
// TakeStore (src/Ample.Serendipity). How they become curves is knob-take-writer.mjs. Pure. @ample:virtual-keyboard
import { knobWrite } from './mix-channels.mjs';

const MOST_KNOBS = 256, MOST_POINTS = 200_000, MOST_VALUE = 1e9, LAST_BEAT = 100_000, LONGEST_CURVE = 200_000;
const clamp = (v, low, high) => Math.min(high, Math.max(low, v));

/** The knobs of the bars (0 based, up to but not including toBar) and the lap that are kept, with the timing they were turned with: a grid is for notes. */
export function keepKnobs(take, { fromBar = 0, toBar = Infinity, lap = null } = {}) {
  const first = clamp(fromBar, 0, take.bars - 1), after = clamp(toBar, first + 1, take.bars), begins = take.firstBar ?? 0;
  const from = (begins + first) * take.beatsPerBar, to = (begins + after) * take.beatsPerBar;
  return (take.knobs ?? [])
    .map((knob) => ({ ...knob, points: knob.points.filter((p) => (lap === null || p.lap === lap) && p.beat >= from - 1e-9 && p.beat < to - 1e-9) }))
    .filter((knob) => knob.points.length);
}

/** The bars a take shows at least, so its last turn is in it: counted from its first bar. */
export function knobBars(take) {
  const last = Math.max(0, ...(take.knobs ?? []).map((knob) => knob.points.reduce((most, p) => Math.max(most, p.beat), 0)));
  return Math.max(1, Math.floor(last / take.beatsPerBar + 1e-9) + 1 - (take.firstBar ?? 0));
}

const many = (count, word) => `${count} ${word}${count === 1 ? '' : 's'}`;
/** "Curve: cutoff of lead", or how many when there are more than three. */
export const curveWords = (names) => (names.length === 1 ? `Curve: ${names[0]}` : names.length <= 3 ? `Curves: ${names.join(', ')}`
  : `Curves: ${names.slice(0, 2).join(', ')} and ${names.length - 2} more`);
/** What Keep says for a take with only knobs. */
export const keepCurves = (count) => (count === 1 ? 'Keep as curve' : 'Keep as curves');
/** What is in a take: "4 notes, 1 knob". */
export function contentWords(take) {
  const notes = take.parts.reduce((all, part) => all + part.notes.length, 0), knobs = take.knobs?.length ?? 0;
  return !knobs ? many(notes, 'note') : !notes ? many(knobs, 'knob') : `${many(notes, 'note')}, ${many(knobs, 'knob')}`;
}

/** The last value of every knob that was turned while a take listened, but not in its bars: [{ block, name, value }]. */
export function besideKnobs(turns, knobs) {
  const kept = new Set(knobs.map((knob) => `${knob.block}.${knob.name}`)), last = new Map();
  for (const { block, name, value } of turns) if (!kept.has(`${block}.${name}`)) last.set(`${block}.${name}`, { block, name, value });
  return [...last.values()];
}

/** What is heard of a knob: { name, value }, with the other knobs of its block where they stand (turned: Map(name -> { value, unit })), because the inputs of a mixer share a list. */
export function heardAs(params, turned, name) {
  const now = { ...params };
  let heard = null;
  for (const [knob, { value, unit }] of turned) {
    const made = knobWrite(now, knob, value, unit);
    now[made.name] = made.value;
    if (knob === name) heard = made.name;
  }
  return { name: heard, value: now[heard] };
}

// ---- what the browser kept: it goes into the song when the take is kept, so it has the bounds of TakeStore ----

const list = (value, most) => (Array.isArray(value) ? value.slice(0, most) : []);
const isBlock = (text) => typeof text === 'string' && text.length > 0 && text.length < 128 && !/[\r\n{}"#]/.test(text);
const isName = (text) => typeof text === 'string' && /^[A-Za-z0-9_.-]{1,127}$/.test(text);
const number = (value) => (Number.isFinite(value) ? clamp(value, -MOST_VALUE, MOST_VALUE) : null);
// eslint-disable-next-line no-control-regex
const isValue = (text) => typeof text === 'string' && text.length > 0 && text.length <= LONGEST_CURVE && !/[{}#\u0000-\u001f\u007f]/.test(text) && text.split('"').length % 2 === 1;

/** The knobs of a take that was read back; what is no knob is left out. */
export function readKnobs(saved, laps = 1) {
  let room = MOST_POINTS;
  return list(saved, MOST_KNOBS).filter((one) => isBlock(one?.block) && isName(one.name)).map(({ block, name, points, from }) => {
    const made = list(points, room).filter((p) => Number.isFinite(p?.beat) && Number.isFinite(p.value))
      .map((p) => ({ beat: clamp(p.beat, 0, LAST_BEAT), value: number(p.value), lap: Number.isInteger(p.lap) ? clamp(p.lap, 0, Math.max(0, laps - 1)) : 0 }));
    room -= made.length;
    return { block, name, points: made, ...(number(from) === null ? {} : { from: number(from) }) };
  }).filter((knob) => knob.points.length);
}
/** The curves a kept take wrote ({ block, name, before, written }); one that is no single value of a parameter is left out. */
export const readCurves = (saved) => list(saved, MOST_KNOBS)
  .filter((one) => isBlock(one?.block) && isName(one.name) && isValue(one.written) && ((one.before ?? null) === null || isValue(one.before)))
  .map(({ block, name, before, written }) => ({ block, name, before: before ?? null, written }));
