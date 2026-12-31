// The edits of the Playlist. The edits of lines and clips are the shared ones of both Studios (songEdits); the others are the commands the other views use (setParts,
// removeFlag, ...), and several of them go to the server as one list (editAll). Every edit is one undo step. Nothing here changes seeds, plans or render inputs by itself.
// Plan: plan/playlist-view/ (PV04, PV05, PV06, PV10). @ample:playlist-actions
import { ask, toast } from './ui.js';
import { S, activeDoc, editAll, edit, flat, notify, pushFileStep, readOnly, select, songEdits, viewEdits } from './store.js';
import { commitParts, writeClips, writeParts } from './arrangement.js';
import { makeGroup, removeGroups, renameGroup as renameGroupIn } from './view-edits.js';
import { textEdits } from './text-edits.js';
import { formatSong } from '../lib/pattern-model.mjs';
import { blockRanges } from '../lib/template-model.mjs';
import { headOf, ownBlocks } from '../lib/playlist-edits.mjs';
import { blockLines } from '../lib/sequencer-lanes.mjs';
import { clipWish, movePart, movePartsBy, removePart, repeatPart, resizePart, splitPart } from '../lib/part-editing.mjs';
import { clipLayout, cut, listOf, moved, needsSpots, placedClips, barOfSpot, saidSpot, sized, spotsProblem, without } from '../lib/clip-spots.mjs';
import { blocksAfter } from '../lib/jam-lane-model.mjs';
import { beginsAgainIn, flowsOver } from '../lib/clip-places.mjs';
import { songOf } from '../lib/playlist-model.mjs';
import { api } from './api.js';
import { behaviour } from './workflow.js';
import { placeSoundFile, undoAction } from './new-sound.js';

const nodeOf = (id) => flat().nodes.find((n) => n.id === id);
const textOfBlock = (n) => (n ? blockLines(activeDoc().text, n.line).join('\n') : '');
const flows = (id) => { const node = nodeOf(id); return !!node && flowsOver(node.tpl, node.params); };   // its clips may overlap
const take = (result) => { if (result.problem) { toast(result.problem); return null; } return result.parts; };

/** The parts of a block as the Arrangement sees them: its own, or one that spans `bars` or the song when it has none. */
export function partsOf(block, songBars) {
  const n = nodeOf(block);
  if (!n) return [];
  if (n.parts.length) return n.parts.map((p) => ({ at: p.at, length: Number(p.length) > 0 ? Number(p.length) : songBars, name: p.name || '' }));
  const bars = Number(n.params.bars);
  return [{ at: 1, length: bars > 0 ? bars : songBars, name: '' }];
}

const refuse = ({ error }) => { toast(error); return false; };
const guard = () => { if (readOnly()) { toast('The song has errors (or an old state is being looked at): it cannot be edited now.'); return false; } return true; };

// the edits of lines and clips that both Studios make (docs/song-edits.md)
const made = async (ops) => !!(await songEdits(ops));
// the same, with what the edit has to say (a clip that nobody hears, notes that could not stay)
const told = async (ops) => {
  const edit = await songEdits(ops);
  if (edit?.summary) toast(edit.summary, undoAction());
  return !!edit;
};
const madeAndChosen = async (ops) => {
  const edit = await songEdits(ops);
  if (edit?.summary) toast(edit.summary);
  if (edit) { select(edit.selection.names[0]); notify(); }
  return !!edit;
};

// ------------------------------------------------------------------------------------------------ clips

/** The clips of a block as the Playlist shows them: { fine, list } with `fine` when their places are not those of its header (a clip inside a bar). */
function clipsNow(block, songBars) {
  const doc = activeDoc(), song = songOf(doc), spots = placedClips(new Map((doc.blocks || []).map((b) => [b.name, b])), block, song);
  if (!spots) return { fine: false, list: listOf(partsOf(block, songBars).map((p, index) => ({ ...p, index }))) };
  return { fine: true, list: listOf(spots.clips.map((c, index) => ({ index, at: barOfSpot(c, song.beatsPerBar), length: c.beats / song.beatsPerBar }))) };
}

/** Where a clip of the song is now, in words: the same words mean that it is still that clip. */
export function placeOfClip(block, index) {
  if (!nodeOf(block)) return '';
  const clip = clipsNow(block, 0).list.find((c) => c.clip === index);
  return clip ? `${block}@${clip.at}+${clip.length}` : '';
}

/** Whether a clip may begin inside a bar: where a placed clip plays its pattern again (clip.place), in a song whose bars are all as long. */
export const finePlaces = () => placesRepeat() && songOf(activeDoc()).even;

/**
 * Changes the clips of some blocks as places in the song (clip.layout), as one step of Undo; null when whole bars will do and the edit of the parts must be used.
 * @param {Map<string, (list: object[]) => object[] | null>} changes the new list of each block @param {string} [said] what the message says
 */
async function spotted(changes, songBars, said = '', always = false, done = null) {
  const next = [...changes].map(([block, change]) => { const now = clipsNow(block, songBars); return { block, fine: now.fine, list: change(now.list) }; });
  if (next.some((n) => !n.list)) return false;
  if (!always && !next.some((n) => n.fine || needsSpots(n.list))) return null;
  const problem = next.map((n) => spotsProblem(n.list)).find(Boolean);
  if (problem) { toast(problem); return false; }
  const { beatsPerBar } = songOf(activeDoc()), edit = await songEdits(next.map((n) => clipLayout(n.block, n.list, beatsPerBar)));
  if (edit) done?.(edit);
  if (edit && (edit.summary || said)) toast(edit.summary || said, undoAction());
  return !!edit;
}
// whether the notes of a block begin again at every clip (placements restart)
const beginsAgain = (block) => beginsAgainIn(activeDoc().blocks || [], block);
const one = (block, change) => new Map([[block, change]]);
// where the menu of a clip is, said once: in the Nectar scheme the right button deletes
function menuHint() {
  if (behaviour('mouse.scheme') !== 'nectar') return '';
  try { if (localStorage.getItem('ample.clip-menu-said')) return ''; localStorage.setItem('ample.clip-menu-said', '1'); } catch { return ''; }
  return ' The right button deletes; right-click the name of a clip, or hold Alt, for its menu.';
}
// the clips of a selection, by block
function byBlockOf(clips) {
  const blocks = new Map();
  for (const c of clips) (blocks.get(c.block) || blocks.set(c.block, []).get(c.block)).push(c.index);
  return blocks;
}

export async function moveClip(clip, at, songBars) {
  if (!guard()) return false;
  const fine = await spotted(one(clip.block, (list) => list.map((c) => (c.clip === clip.index ? { ...c, at } : c))), songBars);
  if (fine !== null) return fine;
  const parts = take(movePart(clipsOf(clip.block, songBars), clip.index, at, flows(clip.block)));
  return parts ? writeClips(nodeOf(clip.block), parts, false) : false;
}

// the parts of a block, each with its number: the edits of whole clips say which clip it is
const clipsOf = (block, songBars) => partsOf(block, songBars).map((p, clip) => ({ ...p, clip }));
// what plays the notes comes before the notes: the edit of the one can change the clips of the other, so each says which clips it was made from (`seen`)
const arranged = (all, songBars) => {
  const { nodes, links } = flat(), after = (block) => blocksAfter(block, nodes, links).length;
  return [...all].sort(([a], [b]) => after(a) - after(b)).map(([block, parts]) => {
    const seen = partsOf(block, songBars);
    return { type: 'clip.arrange', block, clips: parts.map((p) => clipWish(p, seen)), seen: seen.map((p) => ({ at: p.at, bars: Number(p.length) })) };
  });
};

/** Moves several clips by the same number of bars (each block's parts together; one refused part refuses everything). */
export async function moveClips(clips, delta, songBars) {
  if (!guard() || !delta) return false;
  const byBlock = byBlockOf(clips), fine = await spotted(new Map([...byBlock].map(([block, indexes]) => [block, (list) => moved(list, indexes, delta)])), songBars);
  if (fine !== null) return fine;
  const all = [];
  for (const [block, indexes] of byBlock) {
    const parts = take(movePartsBy(clipsOf(block, songBars), indexes, delta, flows(block)));
    if (!parts) return false;
    all.push([block, parts]);
  }
  return told(arranged(all, songBars));
}

export async function resizeClip(clip, length, songBars) {
  if (!guard()) return false;
  const fine = await spotted(one(clip.block, (list) => sized(list, clip.index, length)), songBars);
  if (fine !== null) return fine;
  const before = clipsOf(clip.block, songBars);
  const parts = take(resizePart(before, clip.index, length, flows(clip.block)));
  return parts ? commitParts(nodeOf(clip.block), parts, before[clip.index].length, length) : false;
}

/** Whether a clip that is placed plays the pattern again (clip.place), or goes on in the notes as a second part does in the text. */
export const placesRepeat = () => behaviour('clip.place') === 'repeat';
// a copy of a clip of a sound file always plays the file again: to go on in a file that is over is silence
const repeats = (block) => placesRepeat() || nodeOf(block)?.tpl === 'import-audio';

/**
 * Plays clips again on other bars, as one step of Undo: every copy sounds as the clip it is a copy of (clip.repeat). The message says whether a copy has notes of its own.
 * @param {{ block: string, index: number, length: number | null }[]} clips the clips
 * @param {(clip: object) => number} at the first bar of the copy of a clip
 */
export async function repeatClips(clips, at, done = null) {
  if (!guard() || !clips.length) return false;
  const places = new Map([...byBlockOf(clips).keys()].map((block) => [block, clips.filter((c) => c.block === block)]));
  const fine = await spotted(new Map([...places].map(([block, own]) => [block, (list) => own.reduce((all, c) => {
    const from = list.find((x) => x.clip === c.index), next = { ...(from ?? list[0]), at: at(c) };
    return [...all, c.length ? { ...next, length: c.length } : next];
  }, list)])), 0, '', false, done);
  if (fine !== null) return fine;
  const edit = await songEdits(clips.map((c) => ({ type: 'clip.repeat', restart: true, block: c.block, part: c.index, at: at(c), ...(c.length ? { bars: c.length } : {}) })));
  if (edit) done?.(edit);
  if (edit?.summary) toast(edit.summary, undoAction());
  return !!edit;
}

/** Gives a clip without notes the notes of the first clip of its block. */
export async function fillClip(clip) {
  if (!guard()) return false;
  const edit = await songEdits([{ type: 'clip.repeat', restart: true, block: clip.block, into: clip.index }]);
  if (edit?.summary) toast(edit.summary, undoAction());
  return !!edit;
}

/** A new clip on a line: another part of the block that holds the clips of the line. */
export async function newClip(line, at, length, songBars) {
  const block = line.clips[0]?.block;
  if (!block) { toast('This line has no source to place a clip of.'); return false; }
  return repeats(block) ? repeatClips([{ block, index: 0, length }], () => at) : told([{ type: 'clip.add', block, at, length, bars: songBars }]);
}

/** A sound file that is dropped on the Playlist: a clip on a line of its own, on that bar, connected to the mixer. On a line that plays the same file it is played there once more. */
export async function dropSound(path, at, line, { alone = false } = {}) {
  if (!guard()) return false;
  const same = line?.clips.find((c) => String(nodeOf(c.block)?.params.file ?? '').replace(/^"|"$/g, '') === path);
  if (same) return repeatClips([{ block: same.block, index: same.index, length: same.length }], () => at);
  const { freeBlockName } = await import('../lib/file-kinds.mjs');
  return !!(await placeSoundFile(path, { name: freeBlockName(path, flat().nodes.map((n) => n.id)), at, alone }));
}

export async function deleteClip(clip, line, songBars) {
  if (!guard()) return false;
  const now = clipsNow(clip.block, songBars);
  if (now.fine && now.list.length > 1) {
    return spotted(one(clip.block, (list) => without(list, [clip.index])), songBars, `Clip ${clip.block} deleted (${saidSpot(clip.at, songOf(activeDoc()).beatsPerBar)}).`);
  }
  const before = clipsOf(clip.block, songBars);
  const result = removePart(before, clip.index, flows(clip.block));
  if (result === null) {
    toast('This is the only clip of the block. Remove the line (or the block) to take it out of the song.', { label: 'Remove the line', run: () => removeLine(line) });
    return false;
  }
  const parts = take(result);
  const { at, length } = before[clip.index];
  return parts ? writeClips(nodeOf(clip.block), parts, false, { said: `Clip ${clip.block} deleted (bar ${at} to ${at + length - 1}).${menuHint()}` }) : false;
}

/** Takes several clips away in one step of Undo. A block keeps one clip at least: it would play the whole song without one. */
export async function deleteClips(clips, songBars) {
  if (!guard() || !clips.length) return false;
  const byBlock = new Map();
  for (const c of clips) (byBlock.get(c.block) || byBlock.set(c.block, new Set()).get(c.block)).add(c.index);
  const all = [], whole = [];
  let gone = 0;
  // the clips that have places inside a bar go in a step of their own kind; the others as parts
  const spots = [...byBlock].filter(([block]) => clipsNow(block, songBars).fine);
  if (spots.length) {
    const left = new Map([...byBlock].filter(([block, indexes]) => clipsNow(block, songBars).list.length > indexes.size)), only = [...byBlock.keys()].filter((block) => !left.has(block));
    const stays = only.length ? ` ${only.join(' and ')} would lose its only clip, so it stays: remove its line for that.` : '';
    if (!left.size) { toast(stays.trim()); return false; }
    const count = [...left.values()].reduce((sum, set) => sum + set.size, 0);
    return spotted(new Map([...left].map(([block, indexes]) => [block, (list) => without(list, [...indexes])])), songBars, `${count} clip${count === 1 ? '' : 's'} deleted.${stays}`);
  }
  for (const [block, indexes] of byBlock) {
    const left = clipsOf(block, songBars).filter((_, i) => !indexes.has(i));
    if (!left.length) { whole.push(block); continue; }
    gone += indexes.size;
    all.push([block, left]);
  }
  const kept = whole.length ? ` ${whole.join(' and ')} would lose its only clip, so it stays: remove its line for that.` : '';
  if (!all.length) { toast(kept.trim()); return false; }
  const edit = await songEdits(arranged(all, songBars));
  if (!edit) return false;
  toast(`${gone} clip${gone === 1 ? '' : 's'} deleted.${kept}${edit.summary ? ` ${edit.summary}` : ''}${menuHint()}`, undoAction());
  return true;
}

/** Splits a clip at a bar. A second part of a block plays the take again from its start (local time), so the sound can change: the message says so. */
export async function splitClip(clip, bar, songBars) {
  if (!guard()) return false;
  const fine = await spotted(one(clip.block, (list) => {
    const pieces = cut(list, clip.index, bar);
    if (!pieces) toast('Split inside the clip, not at its edge.');
    return pieces;
  }), songBars, 'Split in two clips. The second one goes on where the first one stops.', beginsAgain(clip.block));   // a second part of notes that begin again would not go on
  if (fine !== null) return fine;
  const parts = take(splitPart(partsOf(clip.block, songBars), clip.index, bar, flows(clip.block)));
  if (!parts) return false;
  const ok = await writeParts(nodeOf(clip.block), parts, false);
  if (ok) toast('Split in two parts. The second part plays the block from its start again; build and listen to check it.');
  return ok;
}

/** What a copy keeps of a clip: the song as it is now and which part it is, so that the content travels and not a number in a list (clip.paste). */
export function clipContent(clip) {
  const now = clipsNow(clip.block, 0);
  return { index: clip.index, at: now.list.find((c) => c.clip === clip.index)?.at ?? clip.at, text: activeDoc().text, fine: now.fine };
}

/**
 * Paste: the copied clip is put in at a bar (refused when it would overlap, end after bar 256, or play other notes there).
 * What was copied stays as it was: `last` is the clip of the last paste, which is taken only while it is there, so Undo of a paste goes back to the copy itself.
 */
export async function pasteClip(copied, bar, songBars) {
  if (!nodeOf(copied.block)) { toast('The block of the copied clip is not in the song any more.'); return false; }
  const text = activeDoc().text, now = clipsNow(copied.block, songBars);
  // clips with places inside a bar are not parts: they are found by their number, which holds only while the song is as it was at the copy, or as this paste left it
  if (copied.fine || now.fine) {
    const from = [copied.last, copied].find((c) => c?.text === text);
    if (!from) { toast('The song changed since the Copy, and a clip that begins inside a bar cannot be found again: copy it once more.'); return false; }
    // the clips are numbered in the order of their places, so one that landed in front moves the copied one up
    const next = { index: from.index + (bar < copied.at ? 1 : 0) };
    return repeatClips([{ block: copied.block, index: from.index, length: copied.length }], () => bar, (edit) => { copied.last = { ...next, text: edit.doc.text }; });
  }
  const there = (at) => now.list.some((c) => c.at === at && c.length === copied.length);
  const cut = Boolean(copied.cut) || !now.list.some((c) => c.at === copied.at);
  const from = copied.last && there(copied.last.at) ? copied.last : copied;
  const edit = await songEdits([{ type: 'clip.paste', block: copied.block, at: bar, copied: from.text, part: from.index, restart: placesRepeat(), cut }]);
  // a clip that was cut is in the song again now: the next paste is of that one
  if (edit && cut) copied.last = { text: edit.doc.text, index: now.list.filter((c) => c.at < bar).length, at: bar };
  if (edit?.summary) toast(edit.summary, undoAction());
  return !!edit;
}

/** One more part right after this one that goes on in the notes: what a second part means in the text. */
export async function continueClip(clip, songBars) {
  if (!guard()) return false;
  if (clipsNow(clip.block, songBars).fine) return repeatClips([clip], (c) => c.at + c.length);   // clips with places of their own each say what they play
  const parts = take(repeatPart(partsOf(clip.block, songBars), clip.index, flows(clip.block)));
  return parts ? writeParts(nodeOf(clip.block), parts, false) : false;
}

// the bus at the end of a line, or undefined when it has none
const busOf = (line) => line.chain.filter((b) => ['bus', 'mixer'].includes(nodeOf(b)?.tpl)).at(-1);

/** Gives a clip notes of its own, on a line of its own (clip.unique); a line with one clip gets a copy of its block. */
export async function makeUnique(clip, line) {
  if (!guard()) return false;
  if (clipsNow(clip.block, 0).list.length < 2) return copyClipAsBlock(clip, line);
  const edit = await songEdits([{ type: 'clip.unique', block: clip.block, part: clip.index }]);
  if (edit?.summary) toast(edit.summary, undoAction());
  return !!edit;
}
/** "Copy as a new block": the block that sounds, with its parameters, notes and inputs under a new name, put on the same bus as the clip's line. */
export async function copyClipAsBlock(clip, line) {
  const edit = await songEdits([{ type: 'clip.copy-block', block: clip.source || clip.block, bus: busOf(line) ?? null }]);
  if (edit?.summary) toast(edit.summary);
  return !!edit;
}

/** Moves a clip to another line: with its own sound to the bus of that line, or (a line without one) as a part of the block that holds the clips there. */
export async function moveClipToLine(clip, fromLine, toLine, songBars) {
  if (fromLine === toLine) return false;
  if (clip.fine) { toast('This clip has a place inside a bar. Put it on a whole bar first, or make it unique; then it can go to another line.'); return false; }
  const sources = fromLine.sources.filter((s) => s.block), source = clip.source || clip.block;
  const alone = sources.length === 1 && sources[0].block === source && !sources[0].pre.length;
  return told([{ type: 'clip.to-line', block: clip.block, part: clip.index, source, bus: busOf(toLine) ?? null, to: toLine.clips[0]?.block ?? null, alone, bars: songBars }]);
}

// ------------------------------------------------------------------------------------------------ lines

/** The sources the menu names first; the other ones are in a list of their own. */
export const FIRST_SOURCES = ['synth', 'drums', 'sampler', 'gm', 'bass', 'piano', 'guitar', 'import-audio'];

/** A new line: a source block (with a clip for its notes), a bus of its own, connected to the terminal bus of the song. The new source is the chosen block. */
export const newLine = (type, terminal, songBars) => madeAndChosen([{ type: 'line.add', source: type, bus: terminal ?? null, bars: songBars }]);

export async function removeLine(line) {
  if (!guard()) return false;
  const op = { type: 'line.remove', blocks: ownBlocks(line), ...cableOf(routeOf(line)) };
  // tried on a copy of the text first: the question says what goes and what stays
  let tried;
  try { tried = await textEdits(activeDoc().text, [op]); } catch (error) { return refuse({ error: error.message || String(error) }); }
  const left = new Set(blockRanges(tried.text).map((b) => b.name)), gone = op.blocks.filter((b) => !left.has(b));
  const ok = await ask(`Remove the line ${line.name}`,
    `${gone.length} block${gone.length === 1 ? '' : 's'} will be removed: ${gone.join(', ')}.${tried.summary ? ` ${tried.summary}` : ''}`,
    [{ label: 'Cancel', value: false }, { label: 'Remove', value: true, primary: true }]);
  return ok ? made([op]) : false;
}

/** The block a line is known by in the view block: the one nearest the bus. */
export const lineKey = (line) => headOf(line) || line.id;

export async function renameLine(line, name) {
  return !!(await viewEdits([{ type: 'view.line-name', block: lineKey(line), name: name && name !== line.name ? name : null }]));
}

export async function renameBlock(block, newName) {
  if (!guard()) return false;
  return edit([{ type: 'rename', block, newName }]);
}

/** Writes the order of the lines (a block of each line) into the view block. */
export async function orderLines(lines) {
  return !!(await viewEdits([{ type: 'view.line-order', blocks: lines.map(lineKey) }]));
}

export async function moveLine(lines, line, delta) {
  const i = lines.indexOf(line), j = i + delta;
  if (i < 0 || j < 0 || j >= lines.length) return false;
  const next = [...lines];
  [next[i], next[j]] = [next[j], next[i]];
  return orderLines(next);
}

/** Groups the blocks of these lines in one group of the view block (the same group Nodes shows). */
export async function groupLines(lines, title) {
  if (!guard()) return false;
  const ids = lines.flatMap((l) => [...l.chain, ...l.sources.map((s) => s.block), ...l.sources.flatMap((s) => s.pre)]).filter(Boolean);
  if (!(await makeGroup(ids, title))) return false;
  toast('Grouped. The group shows in Nodes too.');
  return true;
}

export const renameGroup = async (id, title) => !!(await renameGroupIn(id, title));
export const ungroup = async (id) => !!(await removeGroups([id]));

// ------------------------------------------------------------------------------------------------ chains

/** Puts an effect after a block of a line (everything that read the block reads the effect). */
export const insertEffect = (after, type) => madeAndChosen([{ type: 'line.add-effect', after, effect: type }]);

/** Takes an effect out of its chain (what read it reads what it read). A sidechain key into it goes too. */
export async function bypassEffect(block) {
  if (!guard()) return false;
  const n = (activeDoc().blocks || []).find((b) => b.name === block);
  const key = n?.froms.find((f) => f.input === 'key');
  if (key && !(await ask(`Take out ${block}`, `${block} has a sidechain key from ${key.block}; that connection goes with it.`, [{ label: 'Cancel', value: false }, { label: 'Take it out', value: true, primary: true }]))) return false;
  return made([{ type: 'line.remove-effect', block }]);
}

/** Moves an effect one step along the chain of its line: -1 towards the source, 1 towards the bus. */
export async function moveEffect(line, block, by) {
  return made([{ type: 'line.move-effect', chain: line.chain, block, by }]);
}

export async function setBlockDisabled(block, on) {
  if (!guard()) return false;
  return editAll([{ type: on ? 'addFlag' : 'removeFlag', block, flag: 'disabled' }]);
}

// ------------------------------------------------------------------------------------------------ routing

/** The connection that carries the line into its bus: { from, output, to, input }; of a line with sends the one it is a line for. */
export function routeOf(line) {
  const head = headOf(line);
  const own = (activeDoc().blocks || []).find((b) => b.name === line.terminal)?.froms.find((f) => f.block === head && f.input === line.input && !f.disabled);
  if (own) return { from: head, output: own.output, to: line.terminal, input: own.input };
  if (!head) return null;
  for (const b of activeDoc().blocks || []) for (const f of b.froms) if (f.block === head && !f.disabled && f.input !== 'key') return { from: head, output: f.output, to: b.name, input: f.input };
  return null;
}

/** Routes a line into another bus: the old connection (when there is one) goes and the new one comes, as one step; when the new one is refused, the old route stays. */
export async function rerouteLine(line, bus) {
  const route = routeOf(line);
  if (route?.to === bus) return false;
  return made([{ type: 'line.route', from: headOf(line), ...cableOf(route), to: bus }]);
}

/** A send: the line also feeds another bus or send block. */
export const addSend = (line, target) => made([{ type: 'line.send', from: headOf(line), ...cableOf(routeOf(line)), to: target }]);

// the input a line plays into, as an edit names it
const cableOf = (route) => (route ? { cable: { bus: route.to, input: route.input } } : {});

/** Sidechain: the output of a line feeds the key input of a compressor, or nothing does (null). */
export const setKey = (line, block) => songEdits([{ type: 'key.set', block, from: line ? headOf(line) : null }]);


// ------------------------------------------------------------------------------------------------ lanes: automation, drum patterns, sequencer playlist

/** Writes the automation text of a parameter ('' puts it back to the plain default). */
export async function setAutomation(block, name, text) {
  if (!guard()) return false;
  return edit([text === '' ? { type: 'removeParameter', block, name } : { type: 'setParameter', block, name, value: text }]);
}

/** Writes the song of a drums block (its sections in order). */
export async function setDrumSong(block, entries) {
  if (!guard()) return false;
  const value = formatSong(entries);
  return edit([value === '' ? { type: 'removeParameter', block, name: 'song' } : { type: 'setParameter', block, name: 'song', value }]);
}

const CLIP_EDITS = { set: 'kept.clip-set', remove: 'kept.clip-remove', add: 'kept.clip-add' };
// the same edits on the text of a sequence file
const FILE_EDITS = { set: 'seq.clip-set', remove: 'seq.clip-remove', add: 'seq.clip-add' };

/** The sequence file a block plays ('' when it keeps its sequence in the song, or has none). */
export const sequenceFile = (n) => String(n?.params.file ?? '').replace(/^"|"$/g, '');

/** Changes a clip in the file of a sequence. The file is read first and written over what was read, so a change of another window is never lost. It is a step of the Undo of the song. */
let fileEdits = Promise.resolve();   // one after the other: a quick second click is made on the text of the first
function editSequenceFile(path, ops) {
  const made = fileEdits.then(() => writeSequenceFile(path, ops));
  fileEdits = made.catch(() => {});
  return made;
}
async function writeSequenceFile(path, ops) {
  const read = await api.get(`/api/file?path=${encodeURIComponent(path)}`);
  const { text } = await textEdits(read.text, ops);
  if (text === read.text) return false;
  const written = await api.put('/api/file', { path, text, baseVersion: read.version });
  document.dispatchEvent(new CustomEvent('ample:sequence-file', { detail: { path, text, version: written.version } }));
  pushFileStep(path, read.text, text);   // the same Undo as the song
  toast(`${path} changed: every song that uses this file plays it.`, undoAction());
  return true;
}
/** The same for the rack: gives false when it was refused, and the person is told why. */
export const editSequenceText = (path, ops) => editSequenceFile(path, ops).catch((error) => refuse({ error: error.message || String(error) }));

/** Takes several clips of one sequencer away in one step of Undo, in the song or in its file. */
export async function removeSequencerClips(block, indexes) {
  if (!guard() || !indexes.length) return false;
  const n = nodeOf(block), path = sequenceFile(n), kept = /^[ \t]*sequence \{[ \t\r]*$/m.test(textOfBlock(n));
  const last = [...indexes].sort((a, b) => b - a);   // the last one first: the numbers before it stay
  if (path && !kept) return editSequenceText(path, last.map((index) => ({ type: FILE_EDITS.remove, index })));
  const made = !!(await songEdits(last.map((index) => ({ type: CLIP_EDITS.remove, block, index }))));
  if (made) toast(`${last.length} clip${last.length === 1 ? '' : 's'} deleted.`, undoAction());
  return made;
}

/**
 * Changes a clip of the sequence that a sequencer block keeps in the song, as one undo step: 'set' with { index, at, bars } or { index, pattern }, 'remove' with { index }, 'add' with
 * { pattern, track, at, bars }. The index is the place of the clip in the playlist of the block; `at` counts from bar 1 of the block.
 */
export async function editSequencerClip(block, what, clip) {
  if (!guard()) return false;
  const n = nodeOf(block), path = sequenceFile(n), kept = /^[ \t]*sequence \{[ \t\r]*$/m.test(textOfBlock(n));
  if (path && !kept) {
    try { return await editSequenceFile(path, [{ type: FILE_EDITS[what], ...clip }]); } catch (error) { return refuse({ error: error.message || String(error) }); }
  }
  return !!(await songEdits([{ type: CLIP_EDITS[what], block, ...clip }]));
}
