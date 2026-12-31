// What was played on a MIDI keyboard as the text of new clips (M25, LK5 and LK6): notes with their pressure, and the wheel, the pedal and the other controllers
// as the curves of a midi-clip. The same take gives the same text as the native Studio: the twin of src/Ample.Serendipity/MidiLive/TakeWriter.cs (with
// src/Ample.Serendipity/MidiLive/TakeEdit.cs and src/Ample.Serendipity/MidiLive/ClipCurve.cs); spec-tests/twins/live-take.json holds them. Pure.
import { swingOffset } from './swing.mjs';
import { hiddenBars } from './clip-window.mjs';
import { formatCurve, percentOf, reduceCurve, simplifyCurve, MAX_MICRO } from './note-curves.mjs';

export const BEND = -1, PEDAL = 64;
const EARLY_BEATS = 0.25, MICRO = 1_000_000, MOST_BARS = 512, MOST_POINTS = 1000, HOLD_BEATS = 0.125, BEFORE = 0.001, DEFAULT_BARS = 8;   // the bars of a clip that does not write them
const NAMED = {
  1: ['modwheel', 'percent'], 7: ['volume', 'db'], 11: ['expression', 'db'], 10: ['pan', 'pan'], 64: ['sustain', 'onoff'],
  91: ['reverb_send', 'percent'], 93: ['chorus_send', 'percent'],
};
const REST = { [BEND]: 8192, 1: 0, 64: 0, 91: 0, 93: 0, 7: 127, 11: 127, 10: 64 };
const clamp = (v, low, high) => Math.min(high, Math.max(low, v));

// the roundings of .NET: a half to the even number (Math.Round), or away from zero
const even = (v) => { const low = Math.floor(v), part = v - low; return part < 0.5 ? low : part > 0.5 ? low + 1 : low % 2 === 0 ? low : low + 1; };
// sample-math-ok: 10 to a whole power, for the text of a take
const evenTo = (v, digits) => even(v * 10 ** digits) / 10 ** digits;
const away = (v) => Math.trunc(v + Math.sign(v) * 0.49999999999999994);
const decimals = (v) => String((away(v * MICRO) || 0) / MICRO);   // at most six decimals, never -0

// ---- the messages of a recording as notes and controllers ----

// the bank, the parameter numbers and the channel mode messages are settings of a device and no movement
const isStored = (cc) => !(cc === 0 || cc === 32 || cc === 6 || cc === 38 || (cc >= 96 && cc <= 101) || cc >= 120);

/**
 * messages: [{ ms, kind, number, value, channel, drums }] in the order they were played, `ms` from the start of the take (also from before it: they say where
 * the controllers stood); kinds: 'on', 'off', 'pressure' (one key), 'channel-pressure', 'control', 'bend' (0 to 16383). `end` is the last moment in ms.
 * clock: a take clock (take-clock.mjs) that says the beat of a moment; without one the take runs at `tempo` from beat 0. frame: { from (the first beat), inSong (the beats are places
 * in the song), loopFrom, loopTo (the loop the song or the take goes round in), punchIn, punchOut (the beats it is recorded between), earlier (the beats of laps before the take),
 * latency (ms between a sound leaving the page and being heard) }, all optional: the rule of TakeBuilder in the Studio.
 * Returns { parts: [{ drums, notes: [{ start, length, pitch, velocity, lap, press: [[beat, value]] }], lanes: [{ number, initial, points: [[beat, value, lap]] }] }],
 * bars, firstBar, beatsPerBar, from, to, loopFrom, loopTo, laps, inSong }.
 */
export function buildTake(messages, { tempo, beatsPerBar, end, clock = null, frame = {} }) {
  const { from = 0, inSong = false, loopFrom = 0, loopTo = 0, punchIn = null, punchOut = null, earlier = 0, latency = 0 } = frame;
  const beatOf = (ms) => (clock ? clock.beatAt(ms - latency) - earlier : ((ms / 1000) * tempo) / 60), last = Math.max(from, beatOf(end)), parts = new Map();
  // a punch is exact: before it the player plays along
  const first = Math.max(from, punchIn ?? from), early = punchIn !== null && punchIn > from ? 0 : EARLY_BEATS, loops = loopTo > loopFrom && last > loopTo;
  for (const m of [...messages].sort((a, b) => a.ms - b.ms)) {
    if (m.ms > end) continue;
    const drums = Boolean(m.drums);
    if (!parts.has(drums)) parts.set(drums, { drums, notes: [], open: new Map(), pressed: new Map(), lanes: new Map() });
    hear(parts.get(drums), m, beatOf(m.ms), first, early);
  }
  const loop = loops ? { from: loopFrom, to: loopTo } : null, stop = Math.min(last, punchOut ?? last);
  const made = [...parts.values()].sort((a, b) => a.drums - b.drums).map((part) => finish(part, stop, loop)).filter((p) => p.notes.length || p.lanes.length);
  const begin = loop ? Math.min(from, loopFrom) : from, to = loop ? loopTo : last, firstBar = Math.floor(begin / beatsPerBar + 1e-9);
  return {
    parts: made, bars: Math.max(1, Math.ceil(to / beatsPerBar - 1e-9) - firstBar), firstBar, beatsPerBar, from: begin, to, inSong,
    loopFrom: loop?.from ?? 0, loopTo: loop?.to ?? 0, laps: loop ? 1 + Math.floor((last - loopFrom) / (loopTo - loopFrom) - 1e-9) : 1,
  };
}

/** The place in the loop of a beat that grows over the laps: [beat, lap]. */
function fold(beat, loop) {
  if (!loop || beat < loop.to - 1e-9) return [beat, 0];
  const length = loop.to - loop.from, lap = Math.floor((beat - loop.from) / length + 1e-9);
  return [Math.max(loop.from, beat - lap * length), lap];
}

function hear(part, m, beat, first, early) {
  const key = `${m.channel}:${m.number}`;
  const close = () => { const note = part.open.get(key); if (note) { note.end = Math.max(beat, note.start); part.open.delete(key); } };
  const move = (number, value) => {
    if (!part.lanes.has(number)) part.lanes.set(number, { initial: REST[number] ?? value, points: [] });
    const lane = part.lanes.get(number);
    if (beat <= first) lane.initial = value; else lane.points.push([beat, value]);
  };
  if (m.kind === 'on' && m.value > 0) {
    close();
    if (beat < first - early) return;
    const note = { start: Math.max(beat, first), end: Infinity, pitch: m.number, velocity: clamp(m.value, 1, 127), channel: m.channel, key: [], whole: [] };
    if (part.pressed.get(m.channel) > 0) note.whole.push([note.start, part.pressed.get(m.channel)]);
    part.notes.push(note); part.open.set(key, note);
  } else if (m.kind === 'on' || m.kind === 'off') close();
  else if (m.kind === 'pressure') { const note = part.open.get(key); note?.key.push([Math.max(beat, note.start), m.value]); }
  else if (m.kind === 'channel-pressure') {
    part.pressed.set(m.channel, m.value);
    for (const note of part.open.values()) if (note.channel === m.channel) note.whole.push([Math.max(beat, note.start), m.value]);
  } else if (m.kind === 'control' && isStored(m.number)) move(m.number, m.value);
  else if (m.kind === 'bend') move(BEND, m.value);
}

// a note held over the end of the loop is a note in every lap it sounds in
function split(note, end, press, loop, into) {
  let from = note.start;
  do {
    const [start, lap] = fold(from, loop), to = loop ? Math.min(end, from + (loop.to - start)) : end, own = [];
    for (const [beat, value] of press) {
      if (beat >= to && own.length) break;
      if (beat <= from) own.length = 0;   // where the pressure stood when this piece began
      if (beat < to) own.push([Math.max(0, beat - from), value]);
    }
    into.push({ start, length: Math.max(0.001, to - from), pitch: note.pitch, velocity: note.velocity, lap, press: own });
    from = to;
  } while (from < end - 1e-6);
}

function finish(part, last, loop) {
  const notes = [];
  for (const n of part.notes) {
    // the pressure of the whole channel counts first, as in the import of a MIDI file; the pressure of the key when the channel has none
    if (n.start < last) split(n, Math.min(n.end, last), [n.whole, n.key].find((list) => list.some(([, v]) => v > 0)) ?? [], loop, notes);
  }
  notes.sort((a, b) => a.lap - b.lap || a.start - b.start || a.pitch - b.pitch);
  const lanes = [...part.lanes].sort(([a], [b]) => a - b).map(([number, lane]) => ({
    number, initial: lane.initial, points: lane.points.filter(([beat]) => beat < last).map(([beat, value]) => { const [at, lap] = fold(beat, loop); return [at, value, lap]; }),
  }));
  const stood = (l) => (l.number === BEND || l.number === 1 || l.number === PEDAL) && l.initial !== REST[l.number];
  return { drums: part.drums, notes, lanes: lanes.filter((l) => l.points.length || stood(l)) };
}

// ---- what is kept: the bars and the grid ----

/** The marks for the pressure on a note: { marks: ';pressure=50' | ';pressurecurve=auto(...)' | '', fields: the same for the note model }. */
export function pressureMarks(press) {
  if (press.every(([, value]) => value <= 0)) return { marks: '', fields: {} };
  const points = press[0][0] > 0 ? [[0, 0]] : [];   // it was struck without pressure
  points.push(...press.map(([beat, value]) => [even(Math.max(0, beat) * 1000) * 1000, percentOf(value)]).filter(([micro]) => micro <= MAX_MICRO));
  if (!points.length) return { marks: '', fields: {} };
  const kept = reduceCurve(points, 1);
  if (kept.length > 1) { const pressurecurve = formatCurve(kept); return { marks: `;pressurecurve=${pressurecurve}`, fields: { pressurecurve } }; }
  return kept[0][1] > 0 ? { marks: `;pressure=${kept[0][1]}`, fields: { pressure: kept[0][1] } } : { marks: '', fields: {} };
}

/**
 * A start and a length on the grid (beats): the start goes to the nearest place of the swung grid, the length to whole steps, at least one, both by the strength (0 as played to 1). swing: percent
 * of a step, 0 to 60. The rule of TakeEdit.Quantized in the Studio.
 */
export function onGrid(start, length, { grid = 0, strength = 1, swing = 0 } = {}) {
  const part = Number.isFinite(strength) ? clamp(strength, 0, 1) : 1;
  if (!(grid > 0) || part === 0) return [start, length];
  const step = even(grid * MICRO), place = (k) => (k * step + swingOffset(step, k, swing * 100)) / MICRO, near = away(start / grid);
  let best = place(near);
  for (const k of [near - 1, near + 1]) if (Math.abs(place(k) - start) < Math.abs(best - start) - 1e-9) best = place(k);
  return [start + (best - start) * part, length + (Math.max(1, away(length / grid)) * grid - length) * part];
}

/**
 * The part per clip of the bars that are kept (0 based, up to but not including `toBar`), on a grid in beats (0: as played) with its strength and swing; lap: one layer of a loop, or null for
 * all of them. A part without notes is left out. The beats of a part count from the first bar that is kept; `at` is where that is (in the song when `inSong`).
 */
export function keepTake(take, { fromBar = 0, toBar = Infinity, lap = null, ...quantize } = {}) {
  const first = clamp(fromBar, 0, take.bars - 1), after = clamp(toBar, first + 1, take.bars), bar = take.beatsPerBar, begins = take.firstBar ?? 0;
  const from = (begins + first) * bar, to = (begins + after) * bar, loops = take.loopTo > take.loopFrom;
  const round = (beats) => Math.max(0, evenTo(beats, 3));
  return take.parts.map((part) => {
    const notes = [];
    for (const n of part.notes) {
      if (lap !== null && (n.lap ?? 0) !== lap) continue;
      let [start, length] = onGrid(n.start, n.length, quantize);
      if (loops && start >= take.loopTo - 1e-9 && n.start < take.loopTo) start = take.loopFrom;   // just ahead of the first beat of the next lap
      if (start < from - 1e-9 || start >= to - 1e-9) continue;
      const { marks, fields } = pressureMarks(n.press);
      notes.push({ start: round(start - from), length: round(Math.min(length, to - start)), pitch: n.pitch, velocity: n.velocity, marks, fields });
    }
    notes.sort((a, b) => a.start - b.start || a.pitch - b.pitch);
    return { drums: part.drums, notes, lanes: part.lanes.map((l) => laneIn(l, lap, from, to)).filter(Boolean), to: to - from, at: from, inSong: take.inSong === true };
  }).filter((part) => part.notes.length);
}

// the moves of one lap inside the range; of all laps the last one that moved the controller
function laneIn(lane, lap, from, to) {
  const own = lap ?? Math.max(0, ...lane.points.map(([, , at = 0]) => at)), points = [];
  let initial = lane.initial;
  for (const [beat, value, at = 0] of lane.points) {
    if (at > own || (at === own && beat >= to)) break;
    if (at < own || beat <= from) initial = value; else points.push([beat - from, value]);
  }
  const rest = REST[lane.number];
  return points.length === 0 && (rest === undefined || rest === initial) ? null : { number: lane.number, initial, points };
}

// ---- the text of a clip ----

/** The notes as long as the pedal held them, for an instrument that does not follow the pedal. */
function pedalled(notes, pedal, to) {
  return notes.map((n) => {
    let end = n.start + n.length, up = to, down = pedal.initial >= 64;
    for (const [beat, value] of pedal.points) {
      if (beat <= end) { down = value >= 64; continue; }
      if (value >= 64) continue;
      up = beat;
      break;
    }
    if (down) {
      const again = Math.min(Infinity, ...notes.filter((x) => x.pitch === n.pitch && x.start > n.start + 1e-6).map((x) => x.start));
      end = Math.max(end, Math.min(up, again));
    }
    return { ...n, length: evenTo(end - n.start, 3) };
  });
}

// the language wants a note inside its bar: a longer one is written as tied pieces, with the pressure on the first
function pieces(notes, bar, tie = 0) {
  const made = [];
  for (const n of notes) {
    const start = Math.max(0, evenTo(n.start, 6)), end = start + Math.max(0.001, n.length), first = Math.floor(start / bar + 1e-9), last = Math.ceil(end / bar - 1e-9) - 1;
    const add = (b, beat, length, marks) => made.push({ bar: b + 1, beat, length, pitch: clamp(n.pitch, 0, 127), velocity: clamp(n.velocity, 1, 127), marks });
    if (last <= first) { const at = Math.max(0, start - first * bar); add(first, at, evenTo(Math.min(end - start, bar - at), 6), n.marks); continue; }
    tie++;
    for (let b = first; b <= last; b++) {
      const from = Math.max(start, b * bar), length = evenTo(Math.min(end, (b + 1) * bar) - from, 6);
      if (length > 0) add(b, from - b * bar, length, `${b === first ? n.marks : ''};tie=${tie}`);
    }
  }
  return made.sort((a, b) => a.bar - b.bar || a.beat - b.beat || a.pitch - b.pitch);
}
const entry = (n) => `${n.bar}:${decimals(n.beat)}:${decimals(n.length)}:${n.pitch}:${n.velocity}${n.marks}`;

/** How many steps of a curve point are one of what the song writes: a bend has two decimals. */
export const stepsOf = (unit) => (unit === 'bend' ? 100 : 1);

/** A MIDI value in steps of the unit of a parameter of a clip. */
export function clipValue(value, unit) {
  switch (unit) {
    // the wheel has 8192 places to a side; the last one up (16383) is the whole range
    case 'bend': return value >= 16383 ? 10000 : away(((clamp(value, 0, 16383) - 8192) * 10000) / 8192) || 0;
    case 'percent': return percentOf(value);
    case 'onoff': return value >= 64 ? 100 : 0;
    case 'pan': return clamp(away(((value - 64) * 100) / 63) || 0, -100, 100);
    // sample-math-ok: a level in whole dB as text in a clip
    case 'db': return value <= 0 ? -96 : clamp(away(40 * Math.log10(Math.min(value, 127) / 127)) || 0, -96, 0);
    default: return clamp(value, 0, 127);
  }
}

// the moves as points { beat, value, hold }: what stood still is held, what glided is a line with only the points it needs
function moves(lane, unit, from) {
  const all = [[even(from * MICRO), clipValue(lane.initial, unit)]];
  for (const [beat, raw] of lane.points) {
    const value = clipValue(raw, unit), at = even(beat * MICRO), before = all.at(-1);
    if (value === before[1]) continue;
    if (at <= before[0]) before[1] = value; else all.push([at, value]);
  }
  const first = unit === 'bend' ? 4 : 1;   // 0.04 percent: half a cent at a range of 12
  for (let tolerance = first; ; tolerance *= 2) {
    const made = [];
    for (let i = 0; i < all.length;) {
      let end = i;
      while (unit !== 'onoff' && end + 1 < all.length && all[end + 1][0] - all[end][0] <= HOLD_BEATS * MICRO) end++;
      const run = simplifyCurve(all.slice(i, end + 1), tolerance);
      run.forEach(([micro, value], k) => made.push({ beat: micro / MICRO, value, hold: k === run.length - 1 }));
      i = end + 1;
    }
    if (made.length <= MOST_POINTS) return made;
    if (tolerance <= 128 * first) continue;
    const every = Math.trunc(made.length / MOST_POINTS) + 1;
    return made.filter((_, i) => i % every === 0 || i === made.length - 1);
  }
}

/** The value of points at a beat, or null without points. */
export function clipCurveAt(points, beat) {
  if (!points.length) return null;
  if (beat <= points[0].beat) return points[0].value;
  for (let i = 1; i < points.length; i++) {
    if (beat >= points[i].beat) continue;
    const a = points[i - 1], b = points[i];
    return a.hold ? a.value : away(a.value + ((b.value - a.value) * (beat - a.beat)) / (b.beat - a.beat)) || 0;
  }
  return points.at(-1).value;
}

/** The curve of a parameter with a take in it (the lane in beats of the clip): the take changes it from its first beat to the beat after it. `after`: the clip has notes after the take. */
export function withTake(had, lane, unit, from, to, after) {
  const made = moves(lane, unit, from), all = [], rest = unit === 'raw' ? null : 0;
  if (from > 0) {
    all.push(...had.filter((p) => p.beat < from - BEFORE));
    const level = clipCurveAt(had, from - BEFORE) ?? rest;
    if (level !== null) {
      if (!all.length) all.push({ beat: 0, value: level, hold: true });
      if (!all.at(-1).hold) all.push({ beat: from - BEFORE, value: level, hold: true });
    }
  }
  all.push(...made);
  const resets = unit === 'bend' || unit === 'onoff' || after;   // a wheel or a pedal that was not let go must not reach what is played later
  const next = had.length ? clipCurveAt(had, to) : resets ? rest : null;
  if (next !== null && (next !== made.at(-1).value || had.some((p) => p.beat > to))) {
    all[all.length - 1] = { ...all.at(-1), hold: true };
    all.push({ beat: to, value: next, hold: had.findLast((p) => p.beat <= to)?.hold ?? false });
  }
  all.push(...had.filter((p) => p.beat > to));
  const kept = [];
  for (const p of all) {
    if (kept.length && p.beat - kept.at(-1).beat < 0.0001) kept[kept.length - 1] = p;
    else if (!(kept.length && kept.at(-1).hold && p.hold && kept.at(-1).value === p.value)) kept.push(p);
  }
  return kept;
}

/** Points as the value of a parameter: auto(bar:value, ...). */
// beatsPerBar: the beats of a bar, or { beatAt(bars), barsAt(beat) } in a song whose bars differ (bars count from 1, beats from the start of the clip)
const barsAt = (beat, beatsPerBar) => (typeof beatsPerBar === 'number' ? 1 + beat / beatsPerBar : beatsPerBar.barsAt(beat));
export const writeClipCurve = (points, beatsPerBar, steps = 1) => `auto(${points
  .map((p, i) => `${decimals(barsAt(p.beat, beatsPerBar))}:${p.value / steps}${p.hold && i < points.length - 1 ? ' hold' : ''}`).join(', ')})`;

/** Reads a value that a take can be written into (a number, on or off, auto(...) with straight or held points): the points, [] for nothing, null for any other curve. */
export function readClipCurve(text, beatsPerBar, steps = 1) {
  // a number as steps, or null when it is finer than they are
  const number = (word) => { const value = Number(word) * steps, near = Math.round(value); return Math.abs(value - near) < 1e-6 ? near : null; };
  const plain = String(text ?? '').trim().replace(/^"+|"+$/g, '').replace(/dB/gi, '').trim();
  if (!plain) return [];
  if (plain === 'on' || plain === 'off') return [{ beat: 0, value: plain === 'on' ? 100 : 0, hold: true }];
  if (/^[-+]?\d+(?:\.\d+)?$/.test(plain)) return number(plain) === null ? null : [{ beat: 0, value: number(plain), hold: true }];
  const body = /^auto\(([^()]*)\)$/.exec(plain)?.[1];
  if (body === undefined) return null;
  const points = body.split(',').map((part) => /^\s*(\d+(?:\.\d+)?)\s*:\s*([-+]?\d+(?:\.\d+)?)(?:\s+(linear|hold))?\s*$/.exec(part));
  if (!points.length || points.some((m) => !m || Number(m[1]) < 1 || number(m[2]) === null)) return null;
  const beatOf = (bars) => (typeof beatsPerBar === 'number' ? (bars - 1) * beatsPerBar : beatsPerBar.beatAt(bars));
  return points.map((m) => ({ beat: beatOf(Number(m[1])), value: number(m[2]), hold: m[3] === 'hold' })).sort((a, b) => a.beat - b.beat);
}

/** The controllers of a take as parameters of a clip: { values: [[name, value]], left: the names of curves that stay as they are written }. `clip(name)`: the value the clip has now. */
export function clipCurves(lanes, { from, to, after, beatsPerBar, bendRange, clip = () => '' }) {
  const values = [], left = [], cc = new Map();
  const written = String(clip('cc') ?? '').trim().replace(/^"+|"+$/g, ''), entries = [...written.matchAll(/(\d{1,3})=((?:auto\([^()]*\))|\d+)/g)];
  const ccReadable = entries.reduce((rest, m) => rest.replace(m[0], ''), written).trim() === '';
  for (const m of entries) cc.set(Number(m[1]), m[2]);
  let ccMoved = false;
  for (const lane of lanes) {
    const [name, unit] = lane.number === BEND ? ['bend', 'bend'] : NAMED[lane.number] ?? ['cc', 'raw'];
    const steps = stepsOf(unit);
    let had = name === 'cc' && !ccReadable ? null : readClipCurve(name === 'cc' ? cc.get(lane.number) : clip(name), beatsPerBar, steps), own = lane;
    if (!had) { left.push(name); continue; }
    if (name === 'bend') ({ had, own } = sameRange(had, lane, bendRange, clip('bend_range'), values));
    const text = writeClipCurve(withTake(had, own, unit, from, to, after), beatsPerBar, steps);
    if (name !== 'cc') { values.push([name, text]); continue; }
    cc.delete(lane.number); cc.set(lane.number, text); ccMoved = true;
  }
  if (ccMoved) values.push(['cc', `"${[...cc].map(([number, value]) => `${number}=${value}`).join(' ')}"`]);
  return { values, left };
}

// one bend range for the clip: the larger of its own and the wheel's, and both curves in it
function sameRange(had, lane, wheel, given, values) {
  const own = clamp(even(Number.isFinite(wheel) ? wheel : 2), 1, 48), set = /^\d+$/.test(String(given ?? '').trim()), range = set ? clamp(Number(given), 1, 48) : 2;
  const used = had.length ? Math.max(own, range) : own;
  if (used !== range) { values.push(['bend_range', String(used)]); had = had.map((p) => ({ ...p, value: away((p.value * range) / used) || 0 })); }
  if (used === own) return { had, own: lane };
  const scaled = (value) => 8192 + away(((value - 8192) * own) / used);
  return { had, own: { ...lane, initial: scaled(lane.initial), points: lane.points.map(([beat, value]) => [beat, scaled(value)]) } };
}

/**
 * The parameters of the new clip of a part: { values: [[name, value]], pedal: whether the pedal went into the length of the notes }, or { error }.
 * `everything`: what plays the clip follows every controller (a gm block, or nothing yet); any other instrument gets longer notes instead of a pedal.
 */
export function newClip(part, { beatsPerBar, bendRange = 2, everything = true }) {
  const pedal = part.drums || everything ? null : part.lanes.find((l) => l.number === PEDAL);
  const notes = pieces(pedal ? pedalled(part.notes, pedal, part.to) : part.notes, beatsPerBar), bars = Math.max(...notes.map((n) => n.bar));
  if (bars > MOST_BARS) return { error: `A clip holds ${MOST_BARS} bars and the take ends in bar ${bars}.` };
  const lanes = part.lanes.filter((l) => l.number !== PEDAL || (everything && !part.drums));
  const curves = clipCurves(lanes, { from: 0, to: part.to, after: false, beatsPerBar, bendRange });
  return { values: [['notes', `"${notes.map(entry).join(' ')}"`], ['bars', String(bars)], ...curves.values], pedal: Boolean(pedal) };
}
// ---- into a clip that is there ----

// an entry of a clip as { bar, beat, pitch, tie, text }, or null for one that is no note
function entryOf(text) {
  const [base] = text.split(';'), f = base.split(':'), marked = /;tie=(\d+)/.exec(text)?.[1] ?? f[8] ?? null;
  if (![5, 8, 9].includes(f.length) || !f.every((word) => /^\d+(\.\d+)?$/.test(word)) || Number(f[0]) < 1) return null;
  return { bar: Number(f[0]), beat: Number(f[1]), pitch: Number(f[3]), tie: marked, text };
}
const plain = (value) => String(value ?? '').trim().replace(/^"+|"+$/g, '').trim();

/** Whether notes can be written into a clip (its parameters): not into ticks of its own, a formula, a melody or chords, which notes would silence. */
export function takesNotes(params) {
  const ppq = plain(params.ppq), notes = plain(params.notes);
  if (ppq && ppq !== '1000000') return false;
  return notes ? notes.split(/\s+/).every((word) => /^\d+:/.test(word)) : !plain(params.melody) && !plain(params.chords);
}

/**
 * A part of a take in a clip that is there: { values: [[name, value]], entries (what was added, to take it out again), pedal, left (the curves that stay as they are written) }, or { error }.
 * start: the beat of the song the clip starts at (for a part with places in the song); replace: the notes in the bars of the take make room, else they stay; earlier: the entries that the same
 * take added before; everything: as newClip. The bars that the clip hides at its start (clip-window.mjs) are in front of the place where it begins, and are not in its length.
 */
export function intoClip(part, params, { beatsPerBar, bendRange = 2, everything = true, start = 0, replace = false, earlier = [] }) {
  const hidden = hiddenBars(params), from = (part.inSong ? part.at - start : 0) + hidden * beatsPerBar, to = from + part.to;
  const gone = new Set(earlier), beatOf = (n) => (n.bar - 1) * beatsPerBar + n.beat;
  const pedal = part.drums || everything ? null : part.lanes.find((l) => l.number === PEDAL);
  let had = [];
  const unread = [];
  for (const word of plain(params.notes).split(/\s+/).filter(Boolean)) {
    const note = entryOf(word);
    if (!note) unread.push(word); else if (!gone.has(word)) had.push(note);
  }
  if (replace) {   // a tied note goes or stays as a whole
    const ties = new Map(), key = (n) => `${n.tie}:${n.pitch}`;
    for (const n of had) if (n.tie !== null) ties.set(key(n), Math.min(ties.get(key(n)) ?? Infinity, beatOf(n)));
    had = had.filter((n) => { const at = n.tie !== null ? ties.get(key(n)) : beatOf(n); return at < from - 1e-6 || at >= to - 1e-6; });
  }
  const tie = Math.max(0, ...had.map((n) => Number(n.tie ?? 0)), ...unread.map((word) => Number(/;tie=(\d+)/.exec(word)?.[1] ?? 0)));
  const played = pedal ? pedalled(part.notes, pedal, part.to) : part.notes, added = pieces(played.map((n) => ({ ...n, start: n.start + from })), beatsPerBar, tie);
  const bars = Math.max(...added.map((n) => n.bar)), entries = added.map(entry);
  if (bars > MOST_BARS) return { error: `A clip holds ${MOST_BARS} bars and the take ends in bar ${bars}.` };
  const all = [...had, ...added.map((n, i) => ({ ...n, text: entries[i] }))].sort((a, b) => a.bar - b.bar || a.beat - b.beat || a.pitch - b.pitch);
  const values = [['notes', `"${[...all.map((n) => n.text), ...unread].join(' ')}"`]], length = /^\d+$/.test(plain(params.bars)) ? Number(plain(params.bars)) : DEFAULT_BARS;
  if (bars - hidden > length) values.push(['bars', String(bars - hidden)]);
  const lanes = part.lanes.filter((l) => l.number !== PEDAL || (everything && !part.drums)).map((l) => ({ ...l, points: l.points.map(([beat, value]) => [beat + from, value]) }));
  const after = had.some((n) => beatOf(n) >= to), curves = clipCurves(lanes, { from, to, after, beatsPerBar, bendRange, clip: (name) => params[name] ?? '' });
  return { values: [...values, ...curves.values], entries, pedal: Boolean(pedal), left: curves.left };
}

/** The names of the new clips, as the native Studio gives them. */
export const clipName = (part, taken) => {
  const wanted = part.own ? 'pads-notes' : part.drums ? 'drums-notes' : 'played-notes';
  let name = wanted;
  for (let i = 2; taken.has(name); i++) name = `${wanted}-${i}`;
  return name;
};

/**
 * What keeping a take does: 'auto' (with the sound that was heard), 'ask' or 'off' (the clip only). setting: take.connect; chosen: what was chosen for this take, or null; atOnce: nobody can
 * be asked (Keep at once, Capture, a song that closes). The rule of TakeSettings.ConnectOf in the Studio.
 */
export const takeConnect = (setting, { chosen = null, atOnce = false } = {}) => {
  if (chosen === 'auto' || chosen === 'off') return chosen;
  return setting === 'off' ? 'off' : setting === 'ask' && !atOnce ? 'ask' : 'auto';
};
