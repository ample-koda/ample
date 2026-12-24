// Plays the pattern of a block over and over (issues 13, 62), without a sequencer that is open: the drums of a Beat, a guitar, or the pattern the
// rack shows of a sequencer. Only that block is made, for
// the bars of the pattern; the song and its files stay as they are. A step that is changed while it loops is heard when the loop comes round. Which block: web/lib/pattern-choice.mjs.
import { api } from './api.js';
import { S, activeDoc, flat, subscribe } from './store.js';
import { toast } from './ui.js';
import { startLoopPlayer, state as loopState, stopLoopPlayer, swapTake, setLoopRange } from './loopplayer.js';
import { textEdits } from './text-edits.js';
import { originOf, songPlaces } from './song-time.js';
import { registerPlayer } from './transport-bar.js';
import { takeFromReport } from '../lib/build-report-take.mjs';
import { readEmbedded } from '../lib/embedded-seq.mjs';
import { parseSeq } from '../lib/seq-model.mjs';
import { patternBars, patternBlock, patternSong } from '../lib/pattern-choice.mjs';

const MODE = 'ample.sq.playMode';
let mode = (() => { try { return localStorage.getItem(MODE) === 'pattern' ? 'pattern' : 'song'; } catch { return 'song'; } })();
let last = null, playing = null, version = 0, preparing = false, waiting = 0;   // playing: { block, pattern, key, bars }

const nodeOf = (id) => flat().nodes.find((n) => n.id === id);
function current() {
  const id = patternBlock(flat().nodes, S.sel, last);
  if (id && id === S.sel) last = id;
  return id;
}

/** What has to be made for the pattern of a block: { block, override (the sequence with that pattern alone) or null, bars, key }. */
async function planOf(id) {
  const node = nodeOf(id);
  if (!node) throw new Error('That block is not in the song any more.');
  // the pattern that is open in the rack or the sequencer: { block, pattern, at, bars } of Nectar 2, or null
  const open = await import('./sequencer.js').then((m) => m.openPattern?.()).catch(() => null), shown = open?.block === id ? open : null;
  if (node.tpl !== 'sequencer') {
    const bars = Math.max(1, Math.ceil(shown?.bars ?? patternBars(node))), song = patternSong(node, shown?.pattern, bars);
    return { block: id, override: song === null ? null : { block: id, name: 'song', value: song }, bars, key: JSON.stringify([S.path, id, song, node.params]) };
  }
  const path = String(node.params.file ?? '').replace(/^"|"$/g, '');
  const text = readEmbedded(activeDoc().text, node.line) ?? (path ? (await api.get(`/api/file?path=${encodeURIComponent(path)}`)).text : '');
  const patterns = parseSeq(text).seq?.patterns ?? [];
  if (!patterns.length) throw new Error(`${id} has no pattern yet: make one in the rack.`);
  const pattern = patterns.find((p) => p.name === shown?.pattern) ?? patterns[0];
  const alone = await textEdits(text, [{ type: 'seq.pattern-alone', pattern: pattern.name }]);
  return { block: id, override: { block: id, name: 'sequence', value: alone.text }, bars: pattern.bars, key: JSON.stringify([S.path, id, alone.text, node.params]) };
}
async function makeTake(plan) {
  const report = await api.post('/api/build', { path: S.path, intent: 'preview', only: plan.block, ...(plan.override ? { override: plan.override } : {}) });
  const made = takeFromReport(report, plan.block);
  if (!made.ok) throw new Error(made.message);
  return made.take;
}
const loopOf = (id, bars) => { const places = songPlaces(), first = originOf(nodeOf(id)); return { start: 0, end: places.secondsAt(first + bars) - places.secondsAt(first) }; };

async function start() {
  const id = current(), mine = ++version;
  if (!id) { toast(player.whyNoPattern()); return; }
  preparing = true;
  try {
    const plan = await planOf(id), take = await makeTake(plan);
    if (mine !== version) return;   // stopped, or another one was asked for
    await startLoopPlayer(take, { from: 0, loop: loopOf(id, plan.bars), looping: true });
    if (mine !== version) { stopLoopPlayer(); return; }
    playing = plan;
  } finally { if (mine === version) preparing = false; }
}
function end() { version++; preparing = false; playing = null; clearTimeout(waiting); stopLoopPlayer(); }

// a change of the block while its pattern loops: made after a short rest, in at the next round
async function follow() {
  const mine = version, was = playing;
  if (!was || !loopState().playing) return;
  try {
    const plan = await planOf(was.block);
    if (mine !== version || plan.key === was.key) return;
    const take = await makeTake(plan);
    if (mine !== version) return;
    playing = plan;
    await swapTake(take);
    if (plan.bars !== was.bars) await setLoopRange(loopOf(plan.block, plan.bars), true);
  } catch (error) { if (mine === version) toast(error.message || String(error)); }   // the loop plays on with the sound before the change
}

const isPlaying = () => playing !== null && loopState().playing;
const player = {
  id: 'pattern', front: () => false, play: start, stop: end, playing: isPlaying, busy: () => preparing,
  bar: () => { if (!isPlaying()) return null; const places = songPlaces(), first = originOf(nodeOf(playing.block)); return places.barsAt(places.secondsAt(first) + loopState().position); },
  mode: () => mode, setMode: (next) => { mode = next; }, whyNoPattern: () => (current() ? null : 'There is no pattern in this song: add drums or a sequencer.'),
};

/** Called once when the page starts. */
export function initPatternPlayer() {
  registerPlayer(player);
  subscribe(() => { current(); if (!playing) return; if (!nodeOf(playing.block)) { end(); return; } clearTimeout(waiting); waiting = setTimeout(follow, 250); });
}
