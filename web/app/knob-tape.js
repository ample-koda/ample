// The knobs while a take is recorded (issue 68; plan/nectar/handover/knob-curves.md): it hears what every knob on the page shows and holds back what a knob would write. It is no recorder: the take
// of the keyboard opens it when it records with the song and keeps what it heard with its notes. What a controller sends before it has taken a knob over never comes here, because the knob does
// not move then. A mapped knob whose panel is closed does not move on the web, so it is not recorded either. The Studio has the same in KnobTape.cs.
import { S, edit, flat, notify, tplOf } from './store.js';
import { paramsWith } from './section-values.js';
import { toast } from './ui.js';
import { isAutomation, valueNow } from '../lib/automation-model.mjs';
import { channelOf, channelText, heardNames, knobWrite } from '../lib/mix-channels.mjs';
import { PlayedKnobs } from '../lib/played-knobs.mjs';
import { chainRevert } from './live-chain.js';
import { onPlayer, playerState } from './player.js';
import { SongPlaces } from '../lib/song-places.mjs';
import { knobEdits } from '../lib/knob-take-writer.mjs';
import { LateWrites } from '../lib/late-writes.mjs';

const listeners = new Set(), tell = () => { for (const listener of [...listeners]) listener(); };
const keyOf = (target) => `${target.block}.${target.name}`;
let tape = null;   // { path, turns: [{ block, name, ms, value, movement }], held: Map(key -> { movement, value, open }) }
const late = new LateWrites();
let movements = 0;

let wanted = () => true;
/** Gives what says whether the person wants knob moves recorded ("Record knob moves" of M25); asked once, when a take begins. */
export function recordKnobsWhen(rule) { wanted = rule; }
/** Starts hearing: called when a take records with the song. With the switch off nothing is heard and a knob writes as always. */
export function openTape() { late.clear(); if (!wanted()) return; tape = { path: knobPlace(), turns: [], held: new Map() }; tell(); }
// the page draws the knobs again with what the song has; a knob that is still dragged would lose its pointer, so that waits until it is let go
const drawAgain = () => { if (document.body.classList.contains('studio-dragging')) window.addEventListener('pointerup', () => setTimeout(notify), { once: true }); else notify(); };
/** Stops hearing; gives everything that was turned: [{ block, name, ms (performance.now), value }]. The song still has the old values: they are heard and shown again. */
export function closeTape() {
  const done = tape;
  tape = null;
  if (!done) return [];
  late.ended([...done.held].filter(([, one]) => one.open).map(([key, one]) => [key, one.value]));
  for (const key of done.held.keys()) {
    const { block, name } = done.turns.find((t) => keyOf(t) === key) ?? {};
    // the mixer previews its list, a send its own parameter
    if (block) for (const heard of heardNames(name)) chainRevert(block, heard);
  }
  tell();
  if (done.held.size) drawAgain();
  return done.turns.map(({ block, name, ms, value }) => ({ block, name, ms, value }));
}
export const tapeOpen = () => tape !== null;
/** The value a knob keeps while a take holds it back, or null: the song still has the old one. */
export const heldValue = (target) => tape?.held.get(keyOf(target ?? {}))?.value ?? null;
/** Runs listener when the tape opens or closes and when a knob is turned for the first time; gives back what ends it. */
export function onTape(listener) { listeners.add(listener); return () => listeners.delete(listener); }

// ---- while nothing is recorded: what Capture can keep ----

const past = new PlayedKnobs();
/** What the knobs belong to: a song, or a module that is open in it. */
export const knobPlace = () => [S.path, ...S.moduleStack.map((one) => one.path)].join(' > ');
// what the song has for a knob, or null when it follows a curve
function stood({ block, name }) {
  const node = flat().nodes.find((n) => n.id === block), channel = channelOf(name);
  if (!node) return null;
  const text = channel?.kind === 'pan' ? channelText(node.params, 'pan', channel.input).toLowerCase() : '';
  return text === 'l' ? -32 : text === 'r' ? 32 : valueNow(tplOf(node), paramsWith(node, name), name);
}
/** What was turned in this song in the last two minutes without a recording: [{ block, name, ms, value, from }]; nothing when "Record knob moves" is off. */
export const playedKnobs = () => (wanted() ? past.played(knobPlace(), performance.now(), stood) : []);
let loose = () => {};
/** Gives what is told that a knob moved while no tape listens: a take without the song says once that the knob is written as a value. */
export function whenLoose(listener) { loose = listener; }

/** The unit a knob is written with. */
export function knobUnit(node, name) {
  const channel = channelOf(name);
  return channel ? (channel.kind === 'pan' ? '' : 'dB') : tplOf(node)?.parameters?.find((p) => p.name === name)?.unit ?? '';
}
/** Writes the last value of knobs that were turned while a take listened, but not in its bars: plain values, as without a take. A curve is left alone. The twin of KnobValues.Beside. */
export function writeBeside(knobs) {
  const nodes = new Map(flat().nodes.map((node) => [node.id, { ...node, params: { ...node.params } }])), edits = [];
  for (const { block, name, value } of knobs) {
    const node = nodes.get(block);
    if (!node) continue;
    const params = paramsWith(node, name), made = knobWrite(params, name, value, knobUnit(node, name));
    if (isAutomation(params[made.name])) continue;
    node.params[made.name] = made.value;   // the next input of the same list goes on from here
    edits.push({ type: 'setParameter', block, ...made });
  }
  if (edits.length) edit(edits);
}

function hear(target, value, open) {
  if (!tape || !target?.block || !target.name || tape.path !== knobPlace() || !Number.isFinite(value)) return false;
  const key = keyOf(target), known = tape.held.get(key), movement = known?.open ? known.movement : ++movements;
  tape.held.set(key, { movement, value, open });
  tape.turns.push({ block: target.block, name: target.name, ms: performance.now(), value, movement });
  if (!known) tell();
  return true;
}
/** A knob ({ block, name }) moved and shows a value. */
export function knobMoved(target, value) {
  if (tape) return hear(target, value, true);
  if (!target?.block || !target.name) return false;
  loose();
  late.moved(keyOf(target));   // a new turn after the take: it is written
  past.moved(knobPlace(), target, value, performance.now(), () => stood(target));
  return false;
}
/** A knob is about to write its value; true: a take holds it (or the take that just ended did), and nothing is written. */
export function knobHeld(target, value) {
  if (tape) return hear(target, value, false);
  if (!target?.block || !target.name) return false;
  if (late.drops(keyOf(target), value)) return true;   // the take kept it already
  past.letGo(knobPlace(), target, value, performance.now(), () => stood(target));
  return false;
}
// A knob on a parameter that follows a curve, turned outside a recording: heard, not written, because a number would throw the curve away (agreed with M25). The value holds until the song
// stops, jumps or starts again; then the curve is followed again. Said once per knob per playing. The Studio: CurveTurns.cs.
const turned = new Map(), told = new Set();
/** A knob is let go on a parameter with a curve; true: it is held at this value, and nothing is written. */
export function curveHeld(target, value) {
  const params = target?.block ? paramsWith(flat().nodes.find((n) => n.id === target.block), target.name) : null;
  if (!params || !isAutomation(params[target.name])) return false;
  const key = keyOf(target);
  turned.set(key, { ...target, value });
  if (!told.has(key)) {
    told.add(key);
    toast(`${target.name} of ${target.block} follows a curve. Record to change it.`, { label: 'Record', run: () => import('./transport-bar.js').then((m) => m.armRecord()) });
  }
  tell();
  return true;
}
/** The value a knob on a curve is held at, or null when the curve is followed. */
export const curveValue = (target) => turned.get(keyOf(target ?? {}))?.value ?? null;
/** The song stopped, jumped or starts: the curves are followed again. */
export function releaseCurves() {
  const done = [...turned.values()];
  turned.clear(); told.clear();
  for (const { block, name } of done) chainRevert(block, name);
  if (done.length) tell();
}
// another take or none is a stop or a start; a place that is not where the sound would be is a jump, unless a loop came round. A pause keeps what was turned
let last = { take: null, time: 0 };
onPlayer((state = playerState()) => {
  const jumped = state.time > last.time + 1 || (state.time < last.time - 0.05 && !state.loop);
  if (turned.size + told.size && (state.take !== last.take || jumped)) releaseCurves();
  last = { take: state.take, time: state.time };
});

/** The movement that goes on was taken back (Esc, a lost pointer): it does not count. */
export function knobCancelled(target) {
  if (!target?.block) return;
  const key = keyOf(target), now = tape?.held.get(key);
  late.moved(key);
  if (!tape) past.takenBack(target);
  if (!now?.open) return;
  tape.turns = tape.turns.filter((t) => t.movement !== now.movement);
  const last = tape.turns.findLast((t) => keyOf(t) === key);
  if (last) tape.held.set(key, { movement: last.movement, value: last.value, open: false }); else tape.held.delete(key);
}

/** The edits that write the knobs of a take into the open song (knobEdits), for the one list its notes are written with. */
export function knobTakeEdits(lanes, had = []) {
  const graph = flat(), places = new SongPlaces(S.doc?.project);
  // an option inside a section stands under its path beside the parameters
  const nodes = graph.nodes.map((node) => [...lanes, ...had].filter((one) => one.block === node.id).reduce((made, one) =>
    ({ ...made, params: { ...made.params, ...paramsWith(node, one.name) } }), node));
  return knobEdits(lanes, { nodes, links: graph.links, blocks: S.doc?.blocks ?? [], template: tplOf, barsOfQuarters: (beats) => places.barsOfQuarters(beats) }, had);
}
