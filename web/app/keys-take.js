// The take of the keyboard dock: press record, play, press record again, listen to it, choose the bars and the layer to keep, and write it into a MIDI clip of the song or throw it away. It
// listens to what is played (keys-play.js), so the keyboard, a MIDI input and the pitch wheel all count. How a take is recorded: web/lib/take-session.mjs; what is here ties it to the player of
// the page, the metronome and the song. @ample:virtual-keyboard
import { S, editWithSound, flat, notify, select } from './store.js';
import { createMetronome } from './click.js';
import { player, songInstruments } from './keys-play.js';
import { clipName, intoClip, keepTake, newClip } from '../lib/live-take.mjs';
import { createTakeSession } from '../lib/take-session.mjs';
import { clipFor, clipLine, followsAll, keepText, LAST_PLACED, offsetOf, planLine, playersOf, splitPads } from '../lib/take-place.mjs';
import { drumsTarget, voiceOfNote } from '../lib/live-drums-model.mjs';
import { isOwnOnly } from '../lib/pad-sounds.mjs';
import { kitNotesGain } from '../lib/heard-level.mjs';
import { api } from './api.js';
import { drums } from './keys-drums.js';
import { OWN_PACK, ownSound } from './keys-sound.js';
import { gmProgramName } from '../lib/gm-programs.mjs';
import { barBeats } from '../lib/meter.mjs';
import { audioLatencyInfo } from './live-play.js';
import { transport } from './midi-commands.js';
import { onPlayer, playerState } from './player.js';
import { chainPreview, chainRevert } from './live-chain.js';
import { closeTape, knobPlace, knobTakeEdits, knobUnit, openTape, playedKnobs, writeBeside } from './knob-tape.js';
import { automationRange } from '../lib/automation-model.mjs';
import { paramsWith } from './section-values.js';
import { curveWords, heardAs, keepCurves, keepKnobs } from '../lib/take-knobs.mjs';

export const TAKE_PPQ = 1_000_000;   // the resolution a clip without its own ppq has: its notes text then reads as beats with decimals
const tempo = () => Number(S.doc?.project?.tempo) || 120;

/** Where the song of the page is, in beats from its first bar (a build of a part of the song begins later), with the loop that plays. */
function songNow() {
  const st = playerState();
  if (!st.playing || !st.timed) return { playing: false };   // a loop without a place of its own (the sequencer) is not the song
  const perSecond = tempo() / 60, begins = ((S.build.master?.range?.firstBar ?? 1) - 1) * barBeats(), at = (part) => begins + part * st.duration * perSecond;
  const part = st.loopRegion ?? (st.loop ? [0, 1] : null);
  return { playing: true, beat: begins + st.time * perSecond, tempo: tempo(), song: st.take, loop: part && st.duration > 0 ? { from: at(part[0]), to: at(part[1]) } : null };
}

/** A take as the list keeps it, with the song its knobs were turned in. */
export const finishedTake = (take, turnedIn = knobPlace()) => ({ take, ...(take.knobs ? { turnedIn } : {}) });

/** The recorder of the page. settings: see take-session.mjs; onFinish gets { take } or null when nothing was played. */
export function createAdhocTake({ settings, onChange, onFinish }) {
  let turnedIn = '';   // the song or module the knobs of the tape belong to
  const knobs = { open() { turnedIn = knobPlace(); openTape(); }, close: closeTape, played: playedKnobs, beside(list) { if (turnedIn === knobPlace()) writeBeside(list); } };
  const session = createTakeSession({
    now: () => performance.now(), meter: () => ({ tempo: tempo(), beatsPerBar: barBeats() }), settings, song: songNow, playSong: () => transport.play(), metronome: createMetronome(),
    latency: () => { const { base, output } = audioLatencyInfo(); return base + output; },
    later: (fn, ms) => { const timer = setTimeout(fn, ms); return () => clearTimeout(timer); }, knobs, onChange, onFinish: (take) => onFinish(take && finishedTake(take, turnedIn)),
  });
  player.messages((message) => session.hear(message));
  onPlayer(() => session.follow());
  return session;
}

/** The notes of a take as rows { at, length, pitch, velocity, channel } in ticks of TAKE_PPQ; quantize: { grid (beats, 0 as played), strength (0 to 1), swing (percent), lap }. */
export function takeRows(take, quantize = {}) {
  return keepTake(take, quantize).flatMap((part) => part.notes.map((n) => ({
    at: Math.round(n.start * TAKE_PPQ), length: Math.max(1, Math.round(n.length * TAKE_PPQ)), pitch: n.pitch, velocity: n.velocity, ...(part.drums ? { channel: 9 } : {}),
  }))).sort((a, b) => a.at - b.at);
}

/** Plays rows of a take (ticks of TAKE_PPQ) on what the keyboard plays; returns the way to stop. */
export function previewRows(rows, bars, done) {
  const perTick = 60000 / tempo() / TAKE_PPQ, timers = [];
  const stops = new Set();
  for (const row of rows) {
    timers.push(setTimeout(async () => {
      if (row.channel === 9) { drums.hit(row.pitch, row.velocity); return; }
      const stop = await player.sound(row.pitch, row.velocity);
      if (!stop) return;
      stops.add(stop);
      timers.push(setTimeout(() => { stops.delete(stop); stop(); }, Math.max(60, row.length * perTick)));
    }, row.at * perTick));
  }
  timers.push(setTimeout(done, bars * barBeats() * TAKE_PPQ * perTick + 400));
  return () => { for (const timer of timers) clearTimeout(timer); for (const stop of stops) stop(); stops.clear(); };
}

// what sounded under the keys or the pads: the block, or null for a sound of the keyboard; and that sound as a gm block writes it
function heard({ drums: pads, own = false }) {
  const file = ownSound.state.file, pack = file === OWN_PACK;
  const kit = pads ? drumsTarget(flat().nodes, S.sel) : null;
  // beside the sound files of the pads the General MIDI kit was heard
  if (pads) return { block: isOwnOnly(kit) && !own ? null : kit?.id ?? null, font: { name: 'General MIDI kit', file: OWN_PACK, bank: 0, program: 0, drum: true } };
  const name = pack ? gmProgramName(ownSound.state.program) : file.split('/').pop();
  return { block: player.usesOwnSound() ? null : songInstruments().find((one) => one.current)?.id ?? null, font: { name, file, bank: ownSound.state.bank, program: ownSound.state.program } };
}

// the parts that are kept, each with the clip it goes into (null for a new one)
function planned({ take, place }, choice, { had = null, withSound = false } = {}) {
  const graph = flat(), taken = [];
  const kept = keepTake(take, choice);
  return (withSound ? splitPads(kept, drumsTarget(graph.nodes, S.sel)) : kept).map((kept) => {
    // a take of an older version of the page has its place apart
    const part = Number.isInteger(place) && take.inSong === undefined ? { ...kept, inSong: true, at: kept.at + place * take.beatsPerBar } : kept;
    const kind = part.own ? 'pads' : part.drums ? 'drums' : 'melody', sound = heard(part);
    const before = had?.[kind] ? graph.nodes.find((node) => node.id === had[kind].name && node.tpl === 'midi-clip') : null;
    const clip = before ?? clipFor(graph, part, { chosen: S.sel, sounded: sound.block, withSound, taken, beatsPerBar: barBeats() });
    if (clip) taken.push(clip.id);
    return { part, kind, clip, before: before ? had[kind] : null, sound };
  });
}
/** What Keep says for a take: the clips it goes into, or the curves when only knobs were turned. */
export function keepWords(finished, options) {
  const parts = planned(finished, {}, options), knobs = finished.take.knobs?.length ?? 0;
  return !parts.length && knobs ? keepCurves(knobs) : keepText(parts.map((one) => one.clip?.id ?? null));
}
// a take is kept in the project; its knobs only have a place in the song they were turned in
const knobsHere = (finished) => finished.turnedIn === knobPlace();
const knobName = ({ block, name }) => `${name} of ${block}`;
/** What Keep will do with the knobs, in the words of the Studio. */
function knobPlan(finished, choice) {
  const knobs = keepKnobs(finished.take, choice), names = (list) => list.map(knobName).join(', ');
  if (!knobs.length) return [];
  if (!knobsHere(finished)) return [`Not kept: ${names(knobs)}`];
  const nodes = flat().nodes, plain = knobs.filter((one) => {
    const node = nodes.find((n) => n.id === one.block);
    return node && !automationRange(node.tpl, one.name, paramsWith(node, one.name));
  });
  const turned = knobs.filter((one) => !plain.includes(one));
  return [...(turned.length ? [curveWords(turned.map(knobName))] : []), ...(plain.length ? [`Last value: ${names(plain)}`] : [])];
}

/** Plays the knobs of the chosen bars at their time where the blocks play live; nothing is written. Returns the way to stop, which gives the song its values back. */
export function previewKnobs(finished, choice) {
  if (!knobsHere(finished)) return () => {};
  const { take } = finished, begins = ((take.firstBar ?? 0) + (choice.fromBar ?? 0)) * take.beatsPerBar, timers = [], back = new Map(), turned = new Map();
  const turn = (block, name, value) => {
    const node = flat().nodes.find((n) => n.id === block);
    if (!node) return;
    if (!turned.has(block)) turned.set(block, new Map());
    turned.get(block).set(name, { value, unit: knobUnit(node, name) });
    const now = heardAs(node.params, turned.get(block), name);
    back.set(`${block}.${now.name}`, [block, now.name]);
    chainPreview(block, now.name, now.value);
  };
  for (const { block, name, points } of keepKnobs(take, choice)) {
    const lap = points.at(-1).lap;
    for (const { beat, value } of points.filter((p) => p.lap === lap)) timers.push(setTimeout(() => turn(block, name, value), (beat - begins) * 60000 / tempo()));
  }
  return () => { for (const timer of timers) clearTimeout(timer); for (const [block, name] of back.values()) chainRevert(block, name); };
}

// where a clip is in the song: { start (the beat its notes count from), at, placed, offset (the beat of the part in it), long (the bars of the part) }
function spotOf({ part, clip }) {
  const bar = barBeats(), start = clip ? offsetOf(clip, part, bar) ?? 0 : 0, long = Math.max(1, Math.ceil(part.to / bar - 1e-9));
  const first = part.inSong ? Math.floor(part.at / bar + 1e-9) + 1 : 1, placed = !clip && first > 1 && first + long - 1 <= LAST_PLACED;
  const at = clip?.parts?.length ? Math.min(...clip.parts.map((p) => p.at)) : placed ? first : 1;
  return { start, at, first, long, placed: placed || Boolean(clip?.parts?.length), offset: clip && part.inSong ? part.at - start : 0 };
}

// what the clip needs to get the sound that was heard and its way to the master (docs/song-edits.md, take.connect)
function connected({ part, sound }, { at, placed, offset }, bars) {
  const bar = barBeats(), kit = part.drums ? flat().nodes.find((node) => node.id === sound.block) : null;
  const hits = !kit ? [] : part.notes.flatMap((n) => {
    const beat = Math.max(0, n.start + offset), inBar = Math.floor(beat / bar + 1e-9), voice = voiceOfNote(kit, n.pitch);
    return voice ? [{ bar: inBar + 1, part: beat / bar - inBar, voice, velocity: n.velocity }] : [];
  });
  const kitGain = kit ? { kitGain: kitNotesGain(kit.params?.kit) } : {};
  return { drums: part.drums, ...(sound.block ? { block: sound.block } : {}), font: sound.font, at, bars, placed, curves: part.lanes.length > 0, ...kitGain, hits };
}
// the level the keys or pads were heard at, for a sound that the page plays itself; null when it is not known
async function levelOf({ part, sound }) {
  if (sound.block) return null;
  const beat = 60 / tempo(), notes = part.notes.map((n) => ({ at: n.start * beat, length: n.length * beat, pitch: n.pitch, velocity: n.velocity }));
  return (part.drums ? drums : ownSound).levelOf(notes);
}

/** What keeping a take will do, in the words of the Studio, before it is done: { line, differs }; nothing changes. Null when the server does not say it. */
export async function keepPlan(finished, choice, { had = null, withSound = false } = {}) {
  const parts = planned(finished, choice, { had, withSound }), clips = parts.map((one) => one.clip?.id ?? null), knobs = knobPlan(finished, choice);
  const and = (line) => [line, ...knobs].filter(Boolean).join('; ');
  if (!parts.length) return { line: and(''), differs: '' };
  if (!withSound) return { line: and(clipLine(clips)), differs: '' };
  const takes = parts.map((one, i) => { const spot = spotOf(one); return { ...(clips[i] ? { clip: clips[i] } : {}), ...connected(one, spot, spot.long) }; });
  try {
    const { plans } = await api.post('/api/text/take-plan', { text: S.moduleStack.length ? S.moduleDoc?.text : S.doc?.text, takes });
    return { line: and(planLine(plans.map((plan, i) => ({ ...plan, clip: clips[i] })))), differs: plans.map((plan) => plan.differs).filter(Boolean).join(' ') };
  } catch { return null; }
}

/**
 * Writes the chosen bars and layer of a take into MIDI clips of the song: the clip it wrote before (`had`, { melody, drums }: { name, keys, entries, made }), the chosen clip that plays the same
 * kind of sound, or a new one (played-notes, drums-notes). The pressure is on the notes; the wheel, the pedal and the controllers are curves. replace: the notes in those bars make room;
 * withSound: the clips play what the keys played. curves: what the take wrote before on knobs. One step of Undo. Returns { names, clips, curves, turned (the curves in words), remarks }, or null.
 */
export async function saveTakeAsClip(finished, choice, { had = null, curves = [], replace = false, withSound = false } = {}) {
  // what is kept where is decided now; measuring the level takes a moment, so the clips are read again after it
  const parts = planned(finished, choice, { had, withSound }), song = S.path;
  const gains = withSound ? await Promise.all(parts.map(levelOf)) : [];
  if (S.path !== song) throw new Error('another song is shown now');
  const graph = flat(), taken = new Set(graph.nodes.map((node) => node.id)), clips = {}, names = [], edits = [], sounds = [], remarks = [], bar = barBeats();
  for (const [i, one] of parts.entries()) {
    const { part, kind, before } = one;
    let clip = one.clip && (graph.nodes.find((node) => node.id === one.clip.id) ?? null), readers = clip ? playersOf(graph, clip.id) : [];
    if (!readers.length) readers = graph.nodes.filter((node) => node.id === one.sound.block);
    const options = { beatsPerBar: bar, bendRange: player.settings.bendRange, everything: part.drums || followsAll(readers) }, { start } = spotOf({ part, clip });
    // a take that was kept before the page wrote down its notes: the clip was its own
    const earlier = before && !before.entries ? String(clip.params?.notes ?? '').replace(/"/g, '').split(/\s+/) : before?.entries;
    let made = clip ? intoClip(part, clip.params ?? {}, { ...options, start, replace, earlier }) : newClip(part, options);
    if (made.error && clip) { remarks.push(`${clip.id}: ${made.error} The notes are in a new clip.`); clip = null; made = newClip(part, options); }
    if (made.error) { remarks.push(made.error); continue; }
    const name = clip?.id ?? clipName(part, taken), keys = made.values.map(([key]) => key), own = !clip || Boolean(before?.made ?? before);
    const entries = made.entries ?? made.values.find(([key]) => key === 'notes')[1].replace(/"/g, '').split(/\s+/);
    taken.add(name); names.push(name); clips[kind] = { name, keys, entries, made: own };
    if (made.pedal) remarks.push('The pedal is in the length of the notes.');
    if (made.left?.length) remarks.push(`${name} keeps its own ${made.left.join(' and ')}.`);
    const gone = before && own ? (before.keys ?? []).filter((key) => !keys.includes(key) && key !== 'bars' && clip?.params?.[key] !== undefined) : [];
    edits.push(...gone.map((key) => ({ type: 'removeParameter', block: name, name: key })));
    if (!clip) edits.push({ type: 'addBlock', blockType: 'midi-clip', name });
    edits.push(...made.values.map(([key, value]) => ({ type: 'setParameter', block: name, name: key, value })));
    const written = Number(made.values.find(([key]) => key === 'bars')?.[1] ?? 0), only = clip?.parts?.length === 1 ? clip.parts[0] : null;
    const spot = spotOf({ part, clip }), long = Math.max(written, spot.long);
    // the take goes on after the end of the clip: its place gets as long as its notes
    if (only && written > only.length && only.at + written - 1 <= LAST_PLACED) edits.push({ type: 'setParts', block: name, parts: [{ at: only.at, length: written, name: only.name || '' }] });
    if (!clip && spot.placed) edits.push({ type: 'setParts', block: name, parts: [{ at: spot.at, length: long, name: '' }] });
    const take = connected(one, spot, long), gain = gains[i] ?? null;
    if (withSound) sounds.push({ type: 'take.connect', clip: name, ...take, font: { ...take.font, ...(gain === null ? {} : { gain }) } });
  }
  // a part that is not in the chosen bars any more: the clip it was in goes
  const unused = Object.entries(had ?? {}).filter(([kind, old]) => old && !clips[kind] && (old.made ?? true) && taken.has(old.name));
  if (names.length) edits.push(...unused.map(([, old]) => ({ type: 'removeBlock', block: old.name })));
  const lanes = keepKnobs(finished.take, choice), here = knobsHere(finished), refused = (why) => ({ names: [], remarks: [...new Set(why)] });
  // nothing in these bars: what the take wrote before stays
  if (!names.length && (parts.length || !lanes.length)) return refused(remarks.length ? remarks : ['Nothing was played in those bars.']);
  const knobs = here && (lanes.length || curves.length) ? knobTakeEdits(lanes, curves) : { edits: [], curves, kept: [], remarks: [] };
  if (!here && lanes.length) remarks.push(`Not kept: ${lanes.map(knobName).join(', ')}.`);
  edits.push(...knobs.edits); remarks.push(...knobs.remarks);
  const ok = names.length + (knobs.curves.length && knobs.edits.length) > 0 && await editWithSound(edits, sounds);
  if (ok) { if (names.length) select(names[0]); notify(); }
  // only curves were written: the clip of an earlier Keep is still there, and the next Keep has to know it
  return ok ? { names, clips: names.length ? clips : had ?? {}, curves: knobs.curves, turned: knobs.kept, remarks: [...new Set(remarks)] } : remarks.length ? refused(remarks) : null;
}
