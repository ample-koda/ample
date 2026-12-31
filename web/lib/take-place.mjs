// The clip a kept take goes into (M25-W1): the rule of TakeWriter in the Studio (src/Ample.Serendipity/MidiLive/TakeWriter.cs). Pure. @ample:virtual-keyboard
import { hiddenBars } from './clip-window.mjs';
import { takesNotes } from './live-take.mjs';
import { evenBeats } from './meter.mjs';

import { isOwnOnly, padSounds } from './pad-sounds.mjs';

export const LAST_PLACED = 256;   // a block has no place after this bar
const PLAYS_ALL = new Set(['gm', 'midi-render']);   // the blocks that play every controller of a clip
const bare = (value) => String(value ?? '').replace(/"/g, '').trim();

/** The blocks that read a clip. */
export const playersOf = ({ nodes, links }, clip) => nodes.filter((node) => links.some((link) => !link.disabled && link.from === clip && link.to === node.id));
const isDrums = (node) => node.tpl === 'drums' || node.tpl === 'drum-voice' || (node.tpl === 'gm' && bare(node.params?.channel) === '9');
const isFree = (node) => !node.flags?.includes('lock') && takesNotes(node.params ?? {});

/** The beat of the song a clip starts at for a part of a take; null when the clip does not play there. */
export function offsetOf(clip, part, beatsPerBar) {
  const places = clip.parts ?? [], beat = (bar) => (bar - 1) * beatsPerBar;
  if (!part.inSong || !places.length) return 0;
  if (!places.some((p) => part.at >= beat(p.at) - 1e-9 && part.at < beat(p.at + p.length))) return null;
  return beat(Math.min(...places.map((p) => p.at)));   // the time of a block starts at its first part, also for the later ones
}

/**
 * The clip for a part, or null for a new one: the chosen clip when it plays the same kind of sound, or, for a take with its sound, the one clip of plain notes that only the block that sounded
 * plays. taken: the clips the other part of the take went into.
 */
export function clipFor(graph, part, { chosen = null, sounded = null, withSound = false, taken = [], beatsPerBar }) {
  if (part.own) return null;   // its hits are the pattern of a block of their own
  const clipOf = (id) => graph.nodes.find((node) => node.id === id && node.tpl === 'midi-clip') ?? null, found = clipOf(chosen), [plays] = found ? playersOf(graph, found.id) : [];
  // a chosen clip that another instrument plays would give the take another sound than it was heard with
  const picked = withSound && plays && plays.id !== sounded ? null : found;
  const fits = (clip) => !taken.includes(clip.id) && isFree(clip) && !(hiddenBars(clip.params) && !evenBeats()) && offsetOf(clip, part, beatsPerBar) !== null;   // as TakeWriter.Writable
  if (picked) return playersOf(graph, picked.id).some(isDrums) === part.drums && fits(picked) ? picked : null;
  const block = withSound && !part.lanes.length ? graph.nodes.find((node) => node.id === sounded) : null;
  if (!block || block.tpl === 'drums' || block.parts?.length) return null;
  const feed = graph.links.find((link) => !link.disabled && link.to === block.id && link.inName === 'notes'), clip = clipOf(feed?.from);
  if (!clip || (clip.parts?.length ?? 0) > 1 || clip.disabledBy || clip.flags?.includes('disabled')) return null;
  return playersOf(graph, clip.id).length === 1 && ['', 'off'].includes(bare(clip.params?.loop)) && fits(clip) ? clip : null;
}

/** Whether what plays the notes follows every controller of a clip: with nothing connected it is left as played. */
export const followsAll = (players) => !players.length || players.some((node) => PLAYS_ALL.has(node.tpl));

/** What keeping does, one line for all parts: [{ clip (null for a new one), way, words }], the way and the words as TakeHome gives them; the twin of TakeWords.WithSound. */
export const planLine = (plans) => plans.map(({ clip = null, way, words }) => {
  const into = clip === null ? 'New clip' : `Into ${clip}`;
  return way === 'plays' || way === 'merge' ? `Into ${words}` : `${into} ${way === 'connect' ? '>' : '+'} ${words}`;
}).join('; ');
/** The same for a take without its sound (TakeWords.ClipOnly). */
export const clipLine = (places) => places.map((clip) => (clip === null ? 'New clip, not connected' : `Into ${clip}`)).join('; ');

/**
 * The parts with the pads in two where two sounds were heard: a song without drums that has sound files on some pads plays those from a drums block and every other pad from the General MIDI
 * kit, and no one block of a song plays both. block: the drums block under the pads, or null. The twin of TakeWriter.Split.
 */
export const splitPads = (parts, block) => parts.flatMap((part) => {
  if (!part.drums || part.own || !isOwnOnly(block)) return [part];
  const files = new Set(padSounds(block).map((one) => one.pitch)), own = part.notes.filter((n) => files.has(n.pitch));
  const rest = part.notes.filter((n) => n.pitch <= 81);   // above it lie the sound files: a pad whose file is not there was silent
  return [...(own.length ? [{ ...part, notes: own, lanes: [], own: true }] : []), ...(rest.length ? [{ ...part, notes: rest }] : [])];
});

/** What Keep says: places holds the clip of every part, or null for a new one. */
export function keepText(places) {
  const clips = [...new Set(places.filter(Boolean))];
  return clips.length ? `Keep in ${clips.join(' and ')}${places.includes(null) ? ' and a new clip' : ''}` : places.length > 1 ? 'Keep as new clips' : 'Keep as new clip';
}
