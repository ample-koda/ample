// Drum helpers (plan note-tools NT12): the JavaScript twin of Ample.Language.DrumHelpers (src/Ample.Language/DrumHelpers.cs). A voice line of a drums block,
// hat = every(1/8) | accent(every 4) | chance(85%), is evaluated into the grid of NT11. The shared corpus spec-tests/drum-helpers/cases.json runs both;
// the helpers are listed in spec/note-ops.json (drumOps). @ample:drum-helpers
import { parseGrid, CURRENT_VERSION, STRENGTH_SINCE } from './drum-grid.mjs';
import { chanceHit, drawBits, explicitKey, forkKey } from './note-random.mjs';

export const MAX_STEPS = 4096, MAX_TEXT = 4000, MAX_DEPTH = 32, MAX_FUEL = 2000000, MAX_ROLL = 32;
/** The helpers by name (the same list as drumOps in spec/note-ops.json). */
export const NAMES = ['grid', 'euclid', 'every', 'on', 'off', 'roll', 'rotate', 'shift', 'reverse', 'invert', 'density', 'mutate', 'humanize', 'accent', 'strength',
  'crescendo', 'decrescendo', 'swing', 'chance', 'ratchet', 'flam', 'choose', 'variation'];
/** The named patterns as grids (the same text as the engine and the step editors). */
export const NAMED = {
  'beat-A': 'kick:x.......x....... snare:....x.......x... hat:x.x.x.x.x.x.x.x.',
  'beat-B': 'kick:x.....x.x.....x. snare:....x.......x... hat:x.x.x.x.x.x.x.x.',
};

/** Whether a parameter value of a drums block is a voice line (it starts with =). */
export const isVoiceLine = (value) => String(value ?? '').trimStart().startsWith('=');

const REST = Object.freeze({ text: '.', base: '.', strength: -1, nudge: 0, roll: 0, chance: 0, extra: 0 });
const HIT = Object.freeze({ text: 'x', base: 'x', strength: -1, nudge: 0, roll: 0, chance: 0, extra: 0 });
const isRest = (s) => s.base === '.';
const clampChance = (v) => Math.max(1, Math.min(100, v));
const isDigit = (c) => c >= '1' && c <= '9';
class Failure extends Error {}
const fail = (message) => { throw new Failure(message); };

/**
 * The text of one step from its fields (twin of DrumHelpers.WriteStep). Before ample 2 a digit is a step of its own: x with a strength is written as the digit,
 * and X o f lose the strength they cannot have there.
 */
export function writeStep(s, version = CURRENT_VERSION) {
  if (isRest(s)) return '.';
  const digits = version >= STRENGTH_SINCE;
  const hit = !digits && s.strength >= 1 && s.base === 'x' ? String(s.strength) : s.base + (digits && s.strength >= 0 && 'xXof'.includes(s.base) ? String(s.strength) : '');
  let out = s.roll > 1 ? `r${s.roll}${s.rollStep ? (s.rollStep > 0 ? `+${s.rollStep}` : String(s.rollStep)) : ''}` : hit;
  if (s.nudge) out += (s.nudge < 0 ? '<' : '>').repeat(Math.abs(s.nudge));
  if (s.chance > 0) out += `?${s.chance === 50 ? '' : `${s.chance}%`}`;
  return out + '_'.repeat(s.extra);
}
export const writeSteps = (steps, version = CURRENT_VERSION) => steps.map((x) => writeStep(x, version)).join('');

function reader(text) {
  let i = 0, depth = 0;
  const space = () => { while (i < text.length && /\s/.test(text[i])) i++; };
  const eat = (s) => {
    space();
    if (text.slice(i, i + s.length) !== s) return false;
    if (/[A-Za-z]/.test(s[0]) && i + s.length < text.length && /[A-Za-z0-9_-]/.test(text[i + s.length])) return false;
    i += s.length;
    return true;
  };
  const word = () => { space(); const m = /^[A-Za-z][A-Za-z0-9_-]*/.exec(text.slice(i)); if (!m) return null; i += m[0].length; return m[0]; };
  const peek = (c) => { space(); return text[i] === c; };
  const number = () => {
    const start = i;
    if (text[i] === '-') i++;
    while (i < text.length && /[0-9.]/.test(text[i])) i++;
    const raw = text.slice(start, i), v = Number(raw);
    return raw !== '' && raw !== '-' && Number.isFinite(v) && Math.abs(v) < 1e15 ? v : fail(`"${raw}" is not a number`);
  };
  const str = () => {
    const at = i++;
    // quotes-ok: a voice line of a drums block has no escape: a text ends at the next quote
    const close = text.indexOf('"', i);
    if (close < 0) fail('a text in quotes is not closed');
    const value = text.slice(i, close);
    i = close + 1;
    return { k: 'str', at, value };
  };
  const value = () => {
    space();
    const at = i;
    if (eat('every')) { space(); if (/[0-9]/.test(text[i] || '')) return { k: 'everyN', at, n: Math.max(1, Math.trunc(number())) }; i = at; }
    if (/[0-9.-]/.test(text[i] || '')) {
      const n = number();
      space();
      if (text[i] === '/') {
        i++; space();
        const d = number();
        if (n !== Math.floor(n) || d !== Math.floor(d) || n < 1 || d < 1 || d > 1024) fail('a note value is a fraction of whole numbers, like 1/8');
        return { k: 'frac', at, num: n, den: d };
      }
      if (text[i] === '%') { i++; return { k: 'num', at, value: n, unit: null, percent: true }; }
      const mark = i, unit = word();
      if (['step', 'steps', 'beat', 'beats', 'bar', 'bars'].includes(unit)) return { k: 'num', at, value: n, unit, percent: false };
      i = mark;
      return { k: 'num', at, value: n, unit: null, percent: false };
    }
    return expr();
  };
  const call = (at, name, withArgs) => {
    const args = [], named = new Map();
    if (withArgs && eat('(')) {
      if (!eat(')')) {
        do {
          space();
          const mark = i, key = word();
          if (key !== null && eat('=')) { if (named.has(key)) fail(`"${key}" is given twice`); named.set(key, value()); continue; }
          i = mark;
          args.push(value());
        } while (eat(','));
        if (!eat(')')) fail(`a ) is missing at ${i + 1}`);
      }
    }
    return { k: 'call', at, name: name.toLowerCase(), args, named };
  };
  const atom = () => {
    space();
    const at = i;
    if (eat('(')) { const inner = expr(); return eat(')') ? inner : fail(`a ) is missing at ${i + 1}`); }
    if (text[i] === '"') return str();
    const name = word();
    if (name === null) fail(i < text.length ? `unexpected "${text[i]}" at ${i + 1}` : 'the expression ends too early');
    return peek('(') ? call(at, name, true) : { k: 'name', at, name };
  };
  const chain = () => {
    let left = atom();
    while (eat('|')) {
      space();
      const at = i, name = word();
      if (name === null) fail(`a helper is expected after | at ${at + 1}`);
      left = { k: 'pipe', at, left, step: call(at, name, peek('(')) };
    }
    return left;
  };
  const expr = () => {
    if (++depth > MAX_DEPTH) fail(`the expression is nested more than ${MAX_DEPTH} deep`);
    let left = chain();
    for (;;) {
      const at = i;
      if (eat('+')) left = { k: 'bin', at, op: '+', left, right: chain() };
      else if (eat('then')) left = { k: 'bin', at, op: 'then', left, right: chain() };
      else break;
    }
    depth--;
    return left;
  };
  return () => { const n = expr(); space(); return i < text.length ? fail(`unexpected "${text[i]}" at ${i + 1}`) : n; };
}

const gcd = (a, b) => (b === 0 ? a : gcd(b, a % b));
const whole = (v) => v === Math.floor(v);

function evaluator(stepsPerBar, beatsPerBar, written, lines, doubled = new Map(), version = CURRENT_VERSION) {
  const done = new Map(), busy = new Set();
  const has = (name) => Object.hasOwn(written, name);   // own voices only: "constructor" is not a voice
  let fuel = MAX_FUEL;
  const bar = Math.max(1, Math.min(256, stepsPerBar));
  const spend = (n) => { fuel -= Math.max(1, n); if (fuel < 0) fail('the drum helpers of this block do too much work (a fuel limit)'); };
  const check = (p) => (p.steps.length === 0 ? fail('the pattern has no steps') : p.steps.length > MAX_STEPS ? fail(`the pattern has more than ${MAX_STEPS} steps`) : p);
  const int = (node, what, min, max) => (node?.k === 'num' && node.unit === null && !node.percent && whole(node.value) && node.value >= min && node.value <= max
    ? node.value : fail(`${what} must be a whole number from ${min} to ${max}`));
  const args = (c, min, max, ...named) => {
    if (c.args.length < min || c.args.length > max) fail(`${c.name} takes ${min === max ? min : `${min} to ${max}`} argument${max === 1 ? '' : 's'}`);
    for (const key of c.named.keys()) if (!named.includes(key)) fail(`${c.name} has no argument "${key}"`);
  };
  const perBeat = () => { const p = bar / beatsPerBar; return p < 1 || !whole(p) ? fail('the steps of a bar do not divide into beats') : p; };
  const length = (node, allowNegative = false) => {
    let steps;
    if (node?.k === 'frac') {
      if ((4 * perBeat() * node.num) % node.den !== 0) fail('this note value is not a whole number of steps');
      steps = 4 * perBeat() * node.num / node.den;
    } else if (node?.k === 'num' && !node.percent && whole(node.value)) {
      const u = node.unit;
      steps = u === null || u === 'step' || u === 'steps' ? node.value : u === 'beat' || u === 'beats' ? node.value * perBeat() : node.value * bar;
    } else fail('a length is expected (steps, beats, bars or a note value like 1/8)');
    if (Math.abs(steps) > MAX_STEPS || (!allowNegative && steps < 1)) fail('the length must be at least one step');
    return steps;
  };
  const rollCount = (node) => {
    if (node?.k === 'frac') {
      const perWhole = 4 * perBeat() * node.num;
      if (node.den % perWhole !== 0 || node.den / perWhole < 2 || node.den / perWhole > MAX_ROLL)
        fail(`roll takes a note value that divides a step into 2 to ${MAX_ROLL} hits, like roll(snare, 1/32)`);
      return node.den / perWhole;
    }
    return int(node, 'hits', 2, MAX_ROLL);
  };
  const seed = (c, what) => {
    const n = c.named.get('seed');
    if (n?.k !== 'num' || n.unit !== null || n.percent || !whole(n.value) || Math.abs(n.value) > 1e15) fail(`${what} needs a whole-number seed, like seed=7: the result must be the same every time`);
    return explicitKey(BigInt(n.value));
  };
  const chance = (node) => {
    if (node?.k === 'num' && node.unit === null && node.value >= 0 && (node.percent ? node.value <= 100 : node.value <= 1)) {
      const percent = node.percent ? node.value : node.value * 100;
      if (Math.abs(percent * 100 - Math.round(percent * 100)) < 1e-9) return [Math.round(percent * 100), 10000];
    }
    return fail('a chance is from 0 to 1 or 0% to 100% (to a hundredth of a percent)');
  };
  const strong = (x, v) => ({ ...x, base: isDigit(x.base) ? 'x' : x.base, strength: v });
  const mutate = (s, num, den, key, purpose) => {
    const list = [...s];
    for (let i = 0; i < list.length; i++) {
      if (isRest(list[i]) || !chanceHit(key, purpose, `step:${i}`, num, den)) continue;
      let to = drawBits(key, `${purpose}.side`, `step:${i}`) % 2n === 0n ? i - 1 : i + 1;
      to = ((to % list.length) + list.length) % list.length;
      if (!isRest(list[to])) continue;
      list[to] = list[i];
      list[i] = REST;
    }
    return list;
  };
  const pick = (s, c, change, named = null) => {
    const where = c.args.length > 0 ? c.args[0] : named !== null && c.named.has(named) ? c.named.get(named) : null;
    const bad = () => fail(`${c.name} takes where the change goes: a number (every n-th hit) or a pattern like "x."`);
    if (c.args.length > 1 || [...c.named.keys()].some((k) => k !== named)) bad();
    const list = [...s];
    let rank = 0;
    for (let i = 0; i < list.length; i++) {
      if (isRest(list[i])) continue;
      let picked;
      if (where === null) picked = true;
      else if (where.k === 'everyN') picked = rank % where.n === 0;
      else if (where.k === 'num' && where.unit === null && !where.percent && whole(where.value) && where.value >= 1) picked = rank % where.value === 0;
      else if (where.k === 'str' && where.value.length > 0 && /^[xX.]+$/.test(where.value)) picked = 'xX'.includes(where.value[rank % where.value.length]);
      else bad();
      if (picked) list[i] = change(list[i]);
      rank++;
    }
    return list;
  };
  const wrongPlace = (c, making) => fail(NAMES.includes(c.name)
    ? (making ? `${c.name}(...) changes a pattern: put it after one with |, like kick | ${c.name}(...)` : `${c.name}(...) makes a pattern: start a line with it, not after |`)
    : `there is no drum helper "${c.name}" (helpers: ${NAMES.join(', ')})`);

  const voice = (name, depth) => {
    if (done.has(name)) return done.get(name);
    // a line that names its own voice (snare = snare | swing(20%)) means the written grid of that voice
    const line = busy.has(name) && has(name) ? null : lines.find((l) => l.voice === name);
    if (!line) {
      if (!has(name)) fail(`there is no voice "${name}" to follow`);
      if (doubled.has(name)) fail(`the pattern writes the voice "${name}" ${doubled.get(name)} times: a line cannot follow it`);
      const r = parseGrid(written[name], version);
      if (r.error) fail(`the grid of ${name} cannot be read: ${r.error}`);
      const p = { steps: r.steps, swing: -1 };
      if (!busy.has(name)) done.set(name, p);
      return p;
    }
    if (busy.has(name)) fail(`the voice lines follow each other in a circle (${name})`);
    busy.add(name);
    if (line.expression.length > MAX_TEXT) fail(`the expression is longer than ${MAX_TEXT} characters`);
    const result = grid(reader(line.expression)(), depth + 1);
    busy.delete(name);
    done.set(name, result);
    return result;
  };

  const grid = (node, depth) => {
    if (depth > MAX_DEPTH) fail(`the expression is nested more than ${MAX_DEPTH} deep`);
    if (node.k === 'name') return voice(node.name.toLowerCase(), depth);
    if (node.k === 'str') { const r = parseGrid(node.value, version); if (r.error) fail(`"${node.value}" is not a grid: ${r.error}`); return check({ steps: r.steps, swing: -1 }); }
    if (node.k === 'bin') {
      const l = grid(node.left, depth + 1), r = grid(node.right, depth + 1);
      const swing = l.swing >= 0 ? l.swing : r.swing;
      if (node.op === 'then') return check({ steps: [...l.steps, ...r.steps], swing });
      const len = l.steps.length / gcd(l.steps.length, r.steps.length) * r.steps.length;
      if (len > MAX_STEPS) fail(`the layered patterns would be longer than ${MAX_STEPS} steps`);
      spend(len);
      const sum = [];
      for (let i = 0; i < len; i++) { const a = l.steps[i % l.steps.length]; sum.push(isRest(a) ? r.steps[i % r.steps.length] : a); }
      return check({ steps: sum, swing });
    }
    if (node.k === 'pipe') return step(grid(node.left, depth + 1), node.step, depth);
    if (node.k === 'call') return make(node, depth);
    return fail('a pattern is expected here (a helper like euclid(5, 16), a grid("x...") or a voice)');
  };

  const make = (c, depth) => {
    switch (c.name) {
      case 'grid':
        args(c, 1, 1);
        if (c.args[0].k !== 'str') fail('grid takes a text in quotes, like grid("x...x...")');
        return grid(c.args[0], depth);
      case 'euclid': {
        args(c, 2, 2, 'rotate');
        const hits = int(c.args[0], 'hits', 0, 256), steps = int(c.args[1], 'steps', 1, 256);
        if (hits > steps) fail('hits cannot be more than steps');
        const rotate = c.named.has('rotate') ? int(c.named.get('rotate'), 'rotate', -256, 256) : 0;
        spend(steps);
        return { steps: Array.from({ length: steps }, (_, i) => { const j = (((i + rotate) % steps) + steps) % steps; return (j * hits) % steps < hits ? HIT : REST; }), swing: -1 };
      }
      case 'every': {
        args(c, 1, 1);
        const len = length(c.args[0]);
        spend(bar);
        return { steps: Array.from({ length: bar }, (_, i) => (i % len === 0 ? HIT : REST)), swing: -1 };
      }
      case 'on': {
        if (c.args.length === 0) fail('on takes the beats, like on(1, 3)');
        const pb = perBeat(), beats = new Set(c.args.map((a) => int(a, 'beat', 1, 64)));
        spend(bar);
        return { steps: Array.from({ length: bar }, (_, i) => (i % pb === 0 && beats.has(Math.floor(i / pb) + 1) ? HIT : REST)), swing: -1 };
      }
      case 'off': {
        args(c, 0, 0);
        const pb = perBeat();
        if (pb % 2 !== 0) fail('off-beats need an even number of steps per beat');
        spend(bar);
        return { steps: Array.from({ length: bar }, (_, i) => (i % pb === pb / 2 ? HIT : REST)), swing: -1 };
      }
      case 'roll': {
        args(c, 2, 2);
        const source = grid(c.args[0], depth + 1), count = rollCount(c.args[1]);
        spend(source.steps.length);
        return { steps: source.steps.map((s) => (isRest(s) ? s : { ...s, base: 'x', strength: -1, roll: count })), swing: source.swing };
      }
      case 'choose': {
        if (c.args.length < 1) fail('choose takes the patterns to choose from and a seed, like choose(a, b, seed=3)');
        const key = seed(c, 'choose');
        return grid(c.args[Number(drawBits(key, 'drums.choose', 'pick') % BigInt(c.args.length))], depth + 1);
      }
      default:
        return wrongPlace(c, true);
    }
  };

  const step = (p, c, depth) => {
    const s = p.steps, n = s.length, swing = p.swing;
    spend(n);
    switch (c.name) {
      case 'rotate': { args(c, 1, 1); const by = int(c.args[0], 'steps', -MAX_STEPS, MAX_STEPS); return { steps: s.map((_, i) => s[(((i - by) % n) + n) % n]), swing }; }
      case 'shift': { args(c, 1, 1); const by = length(c.args[0], true); return { steps: s.map((_, i) => s[(((i - by) % n) + n) % n]), swing }; }
      case 'reverse': args(c, 0, 0); return { steps: [...s].reverse(), swing };
      case 'invert': args(c, 0, 0); return { steps: s.map((x) => (isRest(x) ? HIT : REST)), swing };
      case 'density': {
        args(c, 1, 1, 'seed');
        const [num, den] = chance(c.args[0]), key = seed(c, 'density');
        return { steps: s.map((x, i) => (isRest(x) || chanceHit(key, 'drums.density', `step:${i}`, num, den) ? x : REST)), swing };
      }
      case 'mutate': { args(c, 1, 1, 'seed'); const [num, den] = chance(c.args[0]); return { steps: mutate(s, num, den, seed(c, 'mutate'), 'drums.mutate'), swing }; }
      case 'humanize': {
        args(c, 1, 1, 'seed');
        const [num, den] = chance(c.args[0]), key = seed(c, 'humanize');
        return {
          steps: s.map((x, i) => (isRest(x) || x.nudge !== 0 || !chanceHit(key, 'drums.humanize', `step:${i}`, num, den)
            ? x : { ...x, nudge: drawBits(key, 'drums.humanize.side', `step:${i}`) % 2n === 0n ? -1 : 1 })),
          swing,
        };
      }
      case 'accent': return { steps: pick(s, c, (x) => ({ ...x, base: x.roll > 1 ? 'r' : x.base === 'f' ? 'f' : 'X', strength: -1 })), swing };
      case 'flam': return { steps: pick(s, c, (x) => ({ ...x, base: 'f', roll: 0, strength: isDigit(x.base) ? Number(x.base) : x.strength })), swing };
      case 'ratchet': {
        if (c.args.length < 1) fail('ratchet takes the hits of a roll, like ratchet(3)');
        const count = int(c.args[0], 'n', 2, MAX_ROLL), velocity = c.named.has('velocity') ? int(c.named.get('velocity'), 'velocity', -100, 100) : 0;
        const named = new Map([...c.named].filter(([k]) => k !== 'velocity'));
        return { steps: pick(s, { ...c, args: c.args.slice(1), named }, (x) => ({ ...x, base: 'r', strength: -1, roll: count, rollStep: velocity }), 'where'), swing };
      }
      case 'strength': { args(c, 1, 1); const v = int(c.args[0], 'strength', 0, 9); return { steps: s.map((x) => (isRest(x) || x.roll > 1 ? x : strong(x, v))), swing }; }
      case 'crescendo': case 'decrescendo': {
        args(c, 0, 0);
        const hits = s.map((x, i) => (isRest(x) ? -1 : i)).filter((i) => i >= 0), list = [...s];
        hits.forEach((at, k) => {
          const rise = hits.length === 1 ? 9 : 3 + Math.trunc(6 * k / (hits.length - 1)), v = c.name === 'crescendo' ? rise : 12 - rise;
          if (list[at].roll <= 1) list[at] = strong(list[at], v);
        });
        return { steps: list, swing };
      }
      case 'swing': {
        args(c, 1, 1);
        const a = c.args[0];
        if (a.k !== 'num' || !(a.value >= 0 && a.value <= 60) || !whole(a.value)) fail('swing takes a whole percent from 0 to 60, like swing(30%)');
        return { steps: s, swing: a.value };
      }
      case 'chance': {
        args(c, 1, 1);
        const a = c.args[0];
        if (a.k !== 'num' || !a.percent || !whole(a.value) || a.value < 1 || a.value > 100) fail('chance takes a whole percent from 1 to 100, like chance(85%); the block\'s seed decides, as for x?');
        // two chances multiply (50 % then 50 % is 25 %), as for notes; a hit that would drop below 1 % keeps 1 % (twin of DrumHelpers.Chained)
        return { steps: s.map((x) => (isRest(x) ? x : { ...x, chance: clampChance(Math.floor(((x.chance === 0 ? 100 : x.chance) * a.value + 50) / 100)) })), swing };
      }
      case 'every': {
        args(c, 2, 2);
        const b = c.args[0];
        if (b.k !== 'num' || (b.unit !== 'bar' && b.unit !== 'bars') || !whole(b.value) || b.value < 1 || b.value > 64) fail('every takes a number of bars and a fill, like every(4 bars, fill)');
        const fill = grid(c.args[1], depth + 1), list = [];
        for (let i = 0; i < (b.value - 1) * bar; i++) list.push(s[i % n]);
        for (let i = 0; i < bar; i++) list.push(fill.steps[i % fill.steps.length]);
        spend(list.length);
        return check({ steps: list, swing });
      }
      case 'variation': {
        args(c, 1, 1, 'seed');
        const count = int(c.args[0], 'n', 1, 64), key = seed(c, 'variation');
        const one = Array.from({ length: Math.max(n, bar) }, (_, i) => s[i % n]), list = [...one];
        for (let k = 1; k < count; k++) list.push(...mutate(one, 15, 100, forkKey(key, `#${k}`), 'drums.variation'));
        spend(list.length);
        return check({ steps: list, swing });
      }
      default:
        return wrongPlace(c, false);
    }
  };

  return (name) => {
    try { return { result: voice(name, 0), error: null }; } catch (e) { if (e instanceof Failure) return { result: null, error: e.message }; throw e; }
  };
}

/** Evaluates one expression on its own: { grid, swing, error } (twin of DrumHelpers.Evaluate); version is the song's AMPLE version. */
export function evaluateDrumLine(expression, stepsPerBar, beatsPerBar, voices = {}, version = CURRENT_VERSION) {
  const line = evaluator(stepsPerBar, beatsPerBar, voices, [{ voice: '_', expression }], new Map(), version)('_');
  return line.result ? { grid: writeSteps(line.result.steps, version), swing: line.result.swing, error: null } : { grid: null, swing: -1, error: line.error };
}

/** The voice lines of a block's parameters ([{ name, value }]): [{ voice, expression }]. */
export const linesOf = (params) => params.filter((p) => isVoiceLine(p.value)).map((p) => ({ voice: p.name.toLowerCase(), expression: p.value.trimStart().slice(1).trim() }));

// the lanes of a pattern text (a named pattern is its grid): [{ voice, steps, options }] in order; a voice may come more than once
function writtenVoices(pattern) {
  let text = String(pattern ?? '').trim().replace(/^"|"$/g, '');
  if (Object.hasOwn(NAMED, text)) text = NAMED[text];
  const voices = [];
  for (const part of text.split(/[ |;]+/).filter(Boolean)) {
    const colon = part.indexOf(':');
    if (colon <= 0) continue;
    const rest = part.slice(colon + 1), at = rest.indexOf('@');
    voices.push({ voice: part.slice(0, colon).toLowerCase(), steps: at < 0 ? rest : rest.slice(0, at), options: at < 0 ? '' : rest.slice(at + 1) });
  }
  return voices;
}

// the evaluator over the written lanes: a voice written once can be followed; one written more than once cannot (it has no single grid)
function over(voices, lines, stepsPerBar, beatsPerBar, version = CURRENT_VERSION) {
  const written = {}, lanes = new Map();
  for (const v of voices) {
    if (!Object.hasOwn(written, v.voice)) written[v.voice] = v.steps;
    lanes.set(v.voice, (lanes.get(v.voice) ?? 0) + 1);
  }
  return evaluator(stepsPerBar, beatsPerBar, written, lines, new Map([...lanes].filter(([, n]) => n > 1)), version);
}

/**
 * What each voice line makes, in the order of the lines, evaluated together as the build does (twin of DrumHelpers.EvaluateLines): a line may follow the
 * written voices and the voices other lines make. [{ voice, grid, swing, error }]. The step editors show these.
 */
export function evaluateLines(pattern, lines, stepsPerBar, beatsPerBar, version = CURRENT_VERSION) {
  if (!lines.length) return [];
  const run = over(writtenVoices(pattern), lines, stepsPerBar, beatsPerBar, version);
  return lines.map(({ voice }) => {
    const r = run(voice);
    return r.result ? { voice, grid: writeSteps(r.result.steps, version), swing: r.result.swing, error: null } : { voice, grid: null, swing: -1, error: r.error };
  });
}

/**
 * The pattern the build plays (twin of DrumHelpers.Effective): the written pattern with every voice line evaluated into a grid; a line replaces the voice of the
 * same name, a new voice is added at the end. A voice the pattern writes more than once is replaced as a whole: the grid takes the place and the options of its
 * first lane and the other lanes go; a line cannot follow such a voice. { pattern, errors: [{ voice, error }] }. "Bake to grid" writes this pattern and removes
 * the lines.
 */
export function effectivePattern(pattern, lines, stepsPerBar, beatsPerBar, version = CURRENT_VERSION) {
  const errors = [];
  if (!lines.length) return { pattern, errors };
  const voices = writtenVoices(pattern);
  const run = over(voices, lines, stepsPerBar, beatsPerBar, version), made = new Map();
  for (const { voice } of lines) {
    if (made.has(voice)) continue;
    const r = run(voice);
    if (!r.result) { errors.push({ voice, error: r.error }); continue; }
    made.set(voice, { grid: writeSteps(r.result.steps, version), swing: r.result.swing });
  }
  const withSwing = (options, swing) => (swing < 0 ? options : [...options.split(',').filter((o) => o && !o.startsWith('s')), `s${swing}`].join(','));
  const part = (voice, steps, options) => `${voice}:${steps}${options ? `@${options}` : ''}`;
  const parts = [], replaced = new Set();
  for (const v of voices) {
    if (replaced.has(v.voice)) continue;   // a later lane of a voice that a line replaced
    const line = made.get(v.voice);
    if (line) { made.delete(v.voice); replaced.add(v.voice); parts.push(part(v.voice, line.grid, withSwing(v.options, line.swing))); } else parts.push(part(v.voice, v.steps, v.options));
  }
  for (const { voice } of lines) {
    const line = made.get(voice);
    if (line) { made.delete(voice); parts.push(part(voice, line.grid, withSwing('', line.swing))); }
  }
  return { pattern: parts.join(' '), errors };
}
