import { buildTake, clipName, clipValue, intoClip, keepTake, newClip, onGrid, stepsOf, takeConnect } from '../../live-take.mjs';
import { createTakeClock } from '../../take-clock.mjs';
import { clipFor, clipLine, planLine, splitPads } from '../../take-place.mjs';
import { kitNotesGain } from '../../heard-level.mjs';

const round = (v) => Math.round(v * 1e6) / 1e6 || 0;
const clockOf = (samples) => { const made = createTakeClock(); for (const [ms, beat, tempo, from, to] of samples) made.sample(ms, beat, tempo, to === undefined ? null : { from, to }); return made; };
// steps: samples of the player and questions; the answer of each
function clock({ steps }) {
  const made = createTakeClock();
  return steps.map(([what, a, b, c, from, to]) => {
    if (what === 'sample') { made.sample(a, b, c, to === undefined ? null : { from, to }); return null; }
    if (what === 'break') { made.break(); return null; }
    return what === 'beat' ? round(made.beatAt(a)) : what === 'laps' ? round(made.lapsAt(a)) : what === 'covers' ? made.covers(a, b) : what === 'end' ? made.endOf(a) : made.stretch;
  });
}
const heard = (messages) => messages.map(([ms, kind, number, value, channel = 1, drums = false]) => ({ ms, kind, number, value, channel, drums }));
// a recording with a clock and a frame: its notes [start, length, pitch, lap] and the moves of its controllers
function take({ beatsPerBar, end, messages, samples, frame }) {
  const made = buildTake(heard(messages), { tempo: 120, beatsPerBar, end, clock: clockOf(samples), frame });
  const part = made.parts[0];
  return {
    firstBar: made.firstBar, bars: made.bars, laps: made.laps, notes: part.notes.map((n) => [round(n.start), round(n.length), n.pitch, n.lap]),
    lanes: part.lanes.map((l) => [l.number, l.initial, ...l.points.map(([beat, value, lap]) => [round(beat), value, lap])]),
  };
}
// the chosen bars and layer of a take in a clip that is there: its parameters after it
function into({ beatsPerBar, end, messages, samples, frame, choice, clip, at, replace }) {
  const [part] = keepTake(buildTake(heard(messages), { tempo: 120, beatsPerBar, end, clock: clockOf(samples), frame }), choice);
  const made = intoClip(part, clip, { beatsPerBar, replace, start: ((at ?? 1) - 1) * beatsPerBar });
  return Object.fromEntries(Object.entries({ ...clip, ...Object.fromEntries(made.values) }).map(([key, value]) => [key, String(value).replace(/^"|"$/g, '')]));
}

// messages: [ms, kind, number, value, channel, drums]; what is written into the new clips of the song
function clips({ tempo, beatsPerBar, end, messages, player, bendRange, choice }) {
  const played = messages.map(([ms, kind, number, value, channel = 1, drums = false]) => ({ ms, kind, number, value, channel, drums }));
  const taken = new Set(['lead']);
  return keepTake(buildTake(played, { tempo, beatsPerBar, end }), choice).map((part) => {
    const name = clipName(part, taken), made = newClip(part, { beatsPerBar, bendRange, everything: !player || player === 'gm' });
    taken.add(name);
    return { clip: name, ...Object.fromEntries(made.values.map(([key, value]) => [key, value.replace(/^"|"$/g, '')])) };
  });
}

const grid = ({ start, length, grid: step, strength = 100, swing = 0 }) => onGrid(start, length, { grid: step, strength: strength / 100, swing }).map((beats) => Math.round(beats * 1e9) / 1e9);
// the clip a part goes into, or null for a new one; blocks: { name, type, flags, parts: [[at, length]], params, from (the clip it reads) }
function place({ blocks, chosen, sounded, withSound, drums, beatsPerBar, at, inSong, controllers }) {
  const nodes = blocks.map((b) => ({ id: b.name, tpl: b.type, flags: b.flags ?? [], parts: (b.parts ?? []).map(([from, length]) => ({ at: from, length })), params: b.params ?? {} }));
  const links = blocks.filter((b) => b.from).map((b) => ({ from: b.from, to: b.name, inName: 'notes', disabled: false }));
  const part = { drums: Boolean(drums), inSong: Boolean(inSong), at: at ?? 0, lanes: controllers ? [{ number: 1, initial: 0, points: [[1, 64]] }] : [] };
  return clipFor({ nodes, links }, part, { chosen, sounded, withSound, beatsPerBar })?.id ?? null;
}

const plan = ({ plans }) => planLine(plans);
const only = ({ clips: places }) => clipLine(places);
// what was hit on the pads, as the parts that go into the song: [own, pitches]
function split({ kit, map, hits }) {
  const block = { tpl: 'drums', params: { kit, map: `"${map}"` } }, notes = hits.map((pitch, i) => ({ start: i, length: 0.5, pitch, velocity: 100 }));
  return splitPads([{ drums: true, notes, lanes: [], at: 0, to: 4, inSong: false }], block).map((part) => [part.own === true, part.notes.map((n) => n.pitch)]);
}
const kitgain = ({ kit }) => round(kitNotesGain(kit));

export default { clips, clock, connect: ({ setting, ...now }) => takeConnect(setting, now), grid, into, kitgain, only, place, plan, split, take, value: ({ value, unit }) => clipValue(value, unit) / stepsOf(unit) };
