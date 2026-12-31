// The knobs of a take as edits of the song (issue 68; plan/nectar/handover/knob-curves.md). The twin of src/Ample.Serendipity/KnobTakeWriter.cs, which works on the text; here the edits go in the
// one list the notes of the take are written with, so a take is one step of Undo. Pure.
import { CURVE_DECIMALS, automationRange, isAutomation, parseAuto, rounded, valueNow } from './automation-model.mjs';
import { curveText, movement, spliced } from './knob-curve.mjs';
import { blockLate, blockOrigin, isArranged } from './range-take.mjs';
import { evenBeats } from './meter.mjs';
import { hiddenBars } from './clip-window.mjs';

/**
 * What a tape heard ([{ block, name, ms, value }]) as the knobs of a take: [{ block, name, points: [{ beat, value, lap }] }]. beatOf(ms): the beat of a moment, growing over the laps, as the notes
 * of the take get it. first, last: the beats that count (the take, or its punch); loopFrom, loopTo: the loop, none when it does not end after its start.
 * A turn with a `from` (Capture) says what the knob showed before it: the song has the new value
 * already, so the lane carries it.
 */
export function knobLanes(turns, beatOf, { first = 0, last = Infinity, loopFrom = 0, loopTo = 0 } = {}) {
  const lanes = new Map(), length = loopTo - loopFrom;
  for (const { block, name, ms, value, from = null } of turns) {
    const beat = beatOf(ms);
    if (beat < first || beat >= last) continue;
    const lap = length > 0 && beat >= loopTo ? Math.floor((beat - loopFrom) / length + 1e-9) : 0, key = `${block}.${name}`;
    if (!lanes.has(key)) lanes.set(key, { block, name, points: [], ...(from === null ? {} : { from }) });
    lanes.get(key).points.push({ beat: beat - lap * Math.max(0, length), value, lap });
  }
  return [...lanes.values()];
}

/**
 * The edits that write knobs into a song: { edits, curves: [{ block, name, before, written }] (for the next time this take is kept), kept, remarks (texts for the person) }.
 * song: { nodes, blocks (of the document), links, template(node), barsOfQuarters(beats) }; had: the curves this take wrote before, which are put back first.
 */
export function knobEdits(lanes, song, had = []) {
  const edits = [], curves = [], kept = [], remarks = [], left = new Set(), backs = new Map(), of = (one) => `${one.name} of ${one.block}`;
  const nodeOf = (id) => song.nodes.find((n) => n.id === id);
  for (const old of had) {
    const node = nodeOf(old.block), key = `${old.block}.${old.name}`;
    if (!node) continue;
    if (String(node.params?.[old.name] ?? '') !== old.written) { left.add(key); curves.push(old); remarks.push(`${of(old)} was changed after this take: it stays as it is.`); continue; }
    backs.set(key, old);
  }
  const back = (old) => (old.before === null ? { type: 'removeParameter', block: old.block, name: old.name } : { type: 'setParameter', block: old.block, name: old.name, value: old.before });
  for (const lane of lanes) {
    const key = `${lane.block}.${lane.name}`, node = nodeOf(lane.block);
    if (!lane.points.length || left.has(key)) continue;
    if (!node) { remarks.push(`This song has no ${lane.block}: the moves of ${lane.name} are not in it.`); continue; }
    const params = { ...node.params }, old = backs.get(key);
    if (old) { if (old.before === null) delete params[lane.name]; else params[lane.name] = old.before; }
    const before = params[lane.name] ?? null, made = value({ ...node, params }, lane, song);
    if (made.remark) remarks.push(made.remark);
    if (made.value === null) continue;
    backs.delete(key);
    edits.push({ type: 'setParameter', block: lane.block, name: lane.name, value: made.value });
    curves.push({ block: lane.block, name: lane.name, before: before === null ? null : String(before), written: made.value });
    if (made.points) kept.push(`${of(lane)} (${made.points} ${made.points === 1 ? 'point' : 'points'})`);
  }
  edits.unshift(...[...backs.values()].map(back));
  return { edits, curves, kept, remarks };
}

// the value a knob leaves: a curve, or its last value with the reason; null when it must not be touched
function value(node, lane, song) {
  const range = automationRange(node.tpl, lane.name, node.params), of = `${lane.name} of ${lane.block}`, template = song.template(node);
  const unit = template?.parameters?.find((p) => p.name === lane.name)?.unit ?? (lane.name.includes('.') ? range?.unit : ''),
    last = `${Number(lane.points.at(-1).value.toFixed(4))}${unit ? ` ${unit}` : ''}`, had = node.params?.[lane.name];
  if (!range) return { value: last, remark: `${lane.name} cannot follow a curve: its last value was kept.`, points: 0 };
  const points = parseAuto(had, range.decimals ?? CURVE_DECIMALS);
  if (points === null && isAutomation(had)) return { value: null, remark: `${of} follows a shape that is written in the source: its moves were not kept.`, points: 0 };
  if (song.links.some((l) => l.to === node.id && l.inName === lane.name && l.type === 'control' && !l.disabled)) return {
    value: last, remark: `${of} is steered by another block: its last value was kept.`, points: 0 };
  // a curve counts bars from the start of its block; what was turned after a placed block has ended is not heard. More laps: the last one the knob was turned in counts
  // a clip that the Playlist laid inside its bar is heard later than its own time (blockLate): the move is written where it was heard
  const origin = (isArranged(song.blocks, node.id) ? 1 : blockOrigin(song.blocks, node.id)) + blockLate(song.blocks, node.id, evenBeats()), lap = lane.points.at(-1).lap;
  const hidden = node.tpl === 'midi-clip' ? hiddenBars(node.params) : 0;
  const heard = node.parts?.length ? Math.max(...node.parts.map((p) => p.at + p.length)) - Math.min(...node.parts.map((p) => p.at)) + 1 + hidden : Infinity;
  // the clock of a take can go back by a hair; a step back would read as another lap, so a move is never before the one ahead of it
  let reached = -Infinity;
  const moves = lane.points.filter((p) => p.lap === lap).map((p) => ({ bar: reached = Math.max(reached, song.barsOfQuarters(p.beat) - origin + 1), value: p.value })).filter((m) => m.bar <= heard);
  if (!moves.length) return { value: null, remark: `${lane.block} does not play there: the moves of ${lane.name} were not kept.`, points: 0 };
  const moved = movement(moves, range), all = [...spliced(points, moved, range)];
  // the song has the last value already: what was heard before the first turn is written in front of it
  if (points === null && Number.isFinite(lane.from) && all[0].bar > 1) all.unshift({ bar: 1, value: rounded(lane.from, range), shape: 'hold' });
  return { value: curveText(all, valueNow(template, node.params, lane.name), range), remark: null, points: moved.length };
}
