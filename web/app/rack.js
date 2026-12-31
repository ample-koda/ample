// The channel rack of the whole song (issues 9 and 23): every instrument under each other, drums and drum channels with their steps, the rest with a small picture of their notes, each with
// its light, pan, level and mixer strip. It is another way to write the same song: every change is an edit of the text, one drag is one step of Undo. Only the rows in view are drawn.
// mountRack draws it in any container; the window of F6 is one of them. @ample:rack
import { hiddenBars } from '../lib/clip-window.mjs';
import { api } from './api.js';
import { blockColour, setBlockColour } from './block-colour.js';
import { ask, el, showMenu, toast, wireThingMenu } from './ui.js';
import { S, activeDoc, build, edit, flat, notify, readOnly, select, songEdits, subscribe, tplOf, viewOf, blockById as nodeOf } from './store.js';
import { barBeats, stepsPerBar } from '../lib/meter.mjs';
import { beatsOfBlock } from './song-time.js';
import { derivePlaylist, kindOf } from '../lib/playlist-model.mjs';
import { sourceTypes } from '../lib/playlist-edits.mjs';
import { laneWords, stripCount } from '../lib/mixer-strips.mjs';
import { MOST_INPUTS } from '../lib/mix-channels.mjs';
import { drumPattern, patternPlace, rackRows, rowHeightIn, visibleByTop, withLength, withoutClip, withSteps } from '../lib/rack-model.mjs';
import { blockVersion, songVersion } from '../lib/drum-grid.mjs';
import { beatOf, formatDrums, gridWidth, parseDrums, stepsOfBlock } from '../lib/stepseq-model.js';
import { MAIN, NAME, addPattern, formatPatterns, parsePatterns, parseSong, setGrid, uniqueName } from '../lib/pattern-model.mjs';
import { choosePattern, chosenPattern } from './stepseq.js';
import { parseSeq } from '../lib/seq-model.mjs';
import { readEmbedded } from '../lib/embedded-seq.mjs';
import { isSound, trackOf } from '../lib/route-targets.mjs';
import { thumbRects } from '../lib/seq-notes.mjs';
import * as keymap from './keymap.js';
import { knob } from './studio/knob.js';
import { follow, wireSteps } from './sequencer-gestures.js';
import { preview, toggle as togglePreview } from './playlist-preview.js';
import { addSound, connectsNew, undoAction } from './new-sound.js';
import { wireRackDrop } from './rack-drop.js';
import * as act from './playlist-actions.js';
import { openVoiceSound } from './sound-box.js';
import { behaviour } from './workflow.js';
import { frame } from './phone-frame.js';

const touch = () => matchMedia('(pointer: coarse)').matches;
// a finger has no right button: what it does there is said
const footWords = () => (touch() ? 'Tap a step to change it. Long press a name for its menu.'
  : 'Click a step to set it, right-click to clear it. Right-click a name for its menu.');
// on a phone the help under the rack takes a row of its own: it goes away once a step was tapped
const HINT_KEY = 'ample.rack-hint.seen';
const hintSeen = () => { try { return localStorage.getItem(HINT_KEY) === '1'; } catch { return false; } };
const keepHint = () => { try { localStorage.setItem(HINT_KEY, '1'); } catch { /* storage may be blocked: the help then stays */ } };
const say = (error) => toast(error.message || String(error));
const patterns = new Map();   // the pattern of a block that the rack shows
const files = new Map();   // the text of a sequence file
const notes = new Map();   // what a clip of chords or a melody plays, by its text
const racks = new Set();
document.addEventListener('ample:sequence-file', ({ detail }) => { files.set(detail.path, detail.text); racks.forEach((rack) => rack.update()); });

/** The text of the sequence of a block, and where it is: { text, path } with path '' for one that is kept in the song. */
function sequenceOf(n) {
  const kept = readEmbedded(activeDoc().text, n.line);
  if (kept !== null) return { text: kept, path: '' };
  const path = act.sequenceFile(n);
  if (!path) return { text: '', path: '' };
  if (!files.has(path)) {
    files.set(path, '');
    api.get(`/api/file?path=${encodeURIComponent(path)}`).then((read) => { files.set(path, read.text); racks.forEach((rack) => rack.update()); }).catch(() => { /* the row says it cannot be read */ });
  }
  return { text: files.get(path), path };
}

const patternOf = (id) => (nodeOf(id)?.tpl === 'drums' ? chosenPattern(id) : patterns.get(id)) ?? null;
const showPattern = (id, name) => { patterns.set(id, name); if (nodeOf(id)?.tpl === 'drums') choosePattern(id, name); };

/** The rows of the song that is open, and its model. */
function songRows() {
  const model = derivePlaylist(activeDoc(), S.tpl, { ...viewOf(), groups: S.groups }, { beatsPerBar: barBeats() });
  const rows = rackRows(model, {
    typeOf: (id) => nodeOf(id)?.tpl ?? null,
    paramsOf: (id) => nodeOf(id)?.params ?? {},
    isSound: (id) => isSound(S.tpl[nodeOf(id)?.tpl]),
    sequenceOf: (id) => parseSeq(sequenceOf(nodeOf(id)).text).seq ?? null,
    stepsOf: (id) => { const n = nodeOf(id); return n.tpl === 'drums' ? stepsOfBlock(n.params.steps, beatsOfBlock(n)) : stepsPerBar(); },
    versionOf: (id) => blockVersion(nodeOf(id), songVersion(S.doc?.project)),
    patternOf: patternOf,
    trackOf: (id) => { const { nodes, links } = flat(); return trackOf({ nodes, links, isEffect: (tpl) => kindOf(tpl, S.tpl[tpl]) === 'chain' }, id); },
  });
  return { model, rows };
}

/** An edit of the sequence of a block: in the song, or in its file. */
async function sequenceEdit(block, ops) {
  const n = nodeOf(block), { text, path } = sequenceOf(n);
  if (path) return act.editSequenceText(path, ops);
  const { textEdits } = await import('./text-edits.js');
  try {
    const made = await textEdits(`${text}\n`, ops);
    return !!(await songEdits([{ type: 'kept.write', block, sequence: made.text }], { madeFrom: activeDoc().text }));
  } catch (error) { say(error); return false; }
}

/** Changes the voices of the drum pattern that the rack shows, and writes them where that pattern is: in `pattern`, or under its name in `patterns`. */
function changeVoices(row, change, width = row.width) {
  const n = nodeOf(row.block), version = blockVersion(n, songVersion(S.doc?.project)), open = drumPattern(n.params, row.pattern);
  const next = change(parseDrums(open.grid, row.width, version).voices), grid = formatDrums(next, width, version);
  if (open.name === MAIN) return edit([{ type: 'setParameter', block: row.block, name: 'pattern', value: grid }]);
  return edit([{ type: 'setParameter', block: row.block, name: 'patterns', value: formatPatterns(setGrid(parsePatterns(wordOf(n, 'patterns')).patterns, open.name, grid)) }]);
}
const blockSwing = (n) => Math.max(0, Math.min(60, Math.round(Number(wordOf(n, 'swing').replace('%', '')) || 0)));
const wordOf = (n, name) => String(n?.params[name] ?? '').trim().replace(/^"|"$/g, '');
/** Writes other steps for one voice of a drums block. */
const writeVoice = (row, cells, value) => changeVoices(row, (voices) => withSteps(voices, row.index, cells, value));
const nextStep = (value) => { const order = ['.', 'x', 'X', 'o']; return order[(order.indexOf(value) + 1) % order.length] ?? '.'; };

/** The notes a clip plays as compact text: its own, or what its chords, melody or pipeline make (asked once for each text). */
function notesOf(clip) {
  const n = nodeOf(clip), own = String(n?.params.notes ?? '');
  if (/^\s*"?\s*\d+:/.test(own) && !hiddenBars(n?.params)) return own;
  const key = JSON.stringify([S.path, clip, n?.params.notes, n?.params.melody, n?.params.chords, n?.params.loop, n?.params.offset, n?.parts]);
  if (!notes.has(key)) {
    if (notes.size > 300) notes.clear();
    notes.set(key, '');
    api.post('/api/midi/clip-notes', { path: S.path, block: clip }).then((read) => { notes.set(key, read.text ?? ''); racks.forEach((rack) => rack.update());
      }).catch(() => { /* a clip with a mistake has no picture */ });
  }
  return notes.get(key);
}

const NS = 'http://www.w3.org/2000/svg';
function picture(text, bars) {
  const svg = document.createElementNS(NS, 'svg');
  svg.setAttribute('viewBox', '0 0 100 22'); svg.setAttribute('preserveAspectRatio', 'none'); svg.setAttribute('aria-hidden', 'true');
  for (const r of thumbRects(text, bars, barBeats()).slice(0, 600)) {
    const rect = document.createElementNS(NS, 'rect');
    rect.setAttribute('x', String(r.x * 100)); rect.setAttribute('y', String(1 + r.y * 17)); rect.setAttribute('width', String(Math.max(0.6, r.w * 100))); rect.setAttribute('height', '3');
    svg.append(rect);
  }
  return svg;
}

const panNumber = (p) => { const v = String(p || 'c').toLowerCase(); return v === 'l' ? -32 : v === 'r' ? 32 : v === 'c' ? 0 : Number(v) || 0; };
const panText = (n) => (n <= -32 ? 'l' : n >= 32 ? 'r' : n === 0 ? 'c' : String(Math.round(n)));
/** Writes one lane of a list of a mixer, the other lanes as they are. */
function writeLane(mixer, name, lane, value) {
  const node = nodeOf(mixer.id), words = laneWords(node.params[name], stripCount(node.params), name === 'pan' ? 'c' : '0');
  words[lane] = value;
  return edit([{ type: 'setParameter', block: mixer.id, name, value: `"${words.join(' ')}"` }]);
}

/**
 * Draws the rack in a container.
 * @param {HTMLElement} host the container
 * @returns {{ update(): void, dispose(): void, focus(): void }}
 */
export function mountRack(host) {
  const list = el('div', { className: 'rack-list', role: 'list', 'aria-label': 'Channel rack' }), space = el('div', { className: 'rack-space' });
  const add = el('button', { id: 'rack-add', className: 'primary', textContent: '+ Add instrument' });
  const foot = el('div', { className: 'rack-foot' }, [add, el('span', { className: 'note', textContent: footWords() })]);
  const head = el('div', { className: 'rack-head', 'aria-hidden': 'true' }, ['', 'PAN', 'VOL', 'MIX', ''].map((textContent) => el('span', { textContent })));
  const root = el('div', { className: 'rack' }, [head, list, foot]);
  const readHint = () => foot.classList.toggle('read', hintSeen());
  list.addEventListener('pointerup', (e) => { if (frame() && e.target.closest('.seqc')) { keepHint(); readHint(); } }, true);
  readHint();
  list.append(space);
  host.append(root);
  let rows = [], model = null, gone = false, held = false, waiting = false, drawn = '', tops = [], total = 0;
  const fingers = matchMedia('(pointer: coarse)');
  // a tablet has the desktop's layout and rows a finger can hit; where 16 steps of 40 px do not fit beside the name they get a line of their own
  const sized = () => frame() || (fingers.matches ? (list.clientWidth && list.clientWidth < 930 ? 'narrow' : 'touch') : '');
  const knobSize = () => (sized() ? 32 : 22);
  function place() {
    total = 0;
    tops = rows.map((row) => { const at = total; total += rowHeightIn(sized(), row); return at; });
  }

  function read() {
    if (!S.doc) { rows = []; model = null; return; }
    ({ rows, model } = songRows());
  }

  function rowEl(row, at) {
    const locked = readOnly() || S.moduleStack.length > 0 || !!nodeOf(row.block)?.flags.includes('lock');
    const node = el('div', { className: `rack-row ${row.kind}${row.block === S.sel ? ' on' : ''}${row.steps && sized() === 'narrow' ? ' two' : ''}`, role: 'listitem' });
    node.style.top = `${tops[at]}px`;
    if (sized()) node.style.height = `${rowHeightIn(sized(), row)}px`;
    node.dataset.block = row.block; node.dataset.row = `${row.block}/${row.name}`;
    setBlockColour(node, blockColour(row.block, nodeOf(row.block)?.params));
    const own = row.kind === 'voice' || row.kind === 'channel' || row.kind === 'closed';   // a row inside a block: the strip belongs to the head
    node.append(own ? voiceLight(row, locked) : lineLight(row), own ? swingKnob(row, locked) : strip(row, locked), nameOf(row, locked), body(row, locked));
    return node;
  }

  /** The light of a line is the mute of the Playlist: it is for listening and never changes the song. */
  function lineLight(row) {
    const muted = preview.muted.has(row.line), solo = preview.solo.has(row.line), off = muted || (preview.solo.size > 0 && !solo);
    const light = el('button', { className: `rack-light${off ? '' : ' on'}`, disabled: !row.line, 'aria-pressed': String(!off), 'aria-label': `${row.name} is heard`,
      title: 'Click to mute, right-click to hear only this one. This does not change the song.' });
    const change = (kind) => { togglePreview(kind, row.line); update(true); notify(); };
    light.onclick = () => change('muted');
    light.oncontextmenu = (event) => { event.preventDefault(); event.stopPropagation(); change('solo'); };
    return light;
  }
  /** The light of a voice or a channel is its mute in the song. */
  function voiceLight(row, locked) {
    if (row.kind === 'closed') return el('span', { className: 'rack-light none' });
    const light = el('button', { className: `rack-light${row.mute ? '' : ' on'}`, disabled: locked, 'aria-pressed': String(!row.mute), 'aria-label': `${row.name} is heard`,
      title: `${row.mute ? 'Unmute' : 'Mute'} ${row.name} in the song` });
    light.onclick = () => {
      if (row.kind === 'channel') { sequenceEdit(row.block, [{ type: 'seq.channel-set', channel: row.name, settings: { mute: row.mute ? null : 'on' } }]); return; }
      changeVoices(row, (voices) => voices.map((v, i) => (i === row.index ? { ...v, mute: !v.mute } : v)));
    };
    return light;
  }

  /** The swing of one voice or channel; without its own it has that of the block, and turning it back to that takes its own away. */
  function swingKnob(row, locked) {
    const pad = el('span', { className: 'rack-pad' });
    if (row.kind === 'closed' || row.swing === undefined) return pad;
    const block = blockSwing(nodeOf(row.block)), own = row.swing !== null;
    const k = knob({ label: `Swing of ${row.name}`, value: row.swing ?? block, min: 0, max: 60, step: 1, size: knobSize(), defaultValue: block, disabled: locked,
      format: (v) => `${Math.round(v)}%${Math.round(v) === block ? ' (of the block)' : ''}`,
      onCommit: (v) => {
        const value = Math.round(v) === block ? null : Math.round(v);
        if (row.kind === 'channel') sequenceEdit(row.block, [{ type: 'seq.channel-set', channel: row.name, settings: { swing: value === null ? null : String(value) } }]);
        else changeVoices(row, (voices) => voices.map((voice, i) => (i === row.index ? { ...voice, swing: value ?? -1 } : voice)));
      } });
    k.classList.add('rack-knob', 'rack-swing-knob');
    k.classList.toggle('own', own);
    pad.title = own ? `Swing of ${row.name}: its own` : `Swing of ${row.name}: that of ${row.block}`;
    pad.append(k);
    return pad;
  }

  /** Pan, level and the number of the mixer strip: they are the ones of the mixer input, not of the instrument. */
  function strip(row, locked) {
    if (!row.mixer) {
      const connect = el('button', { className: 'rack-connect', textContent: 'connect', disabled: locked,
        title: 'This sound has no strip in the mixer. Click to connect it if nothing plays it yet.' });
      connect.onclick = async () => { const made = await songEdits([{ type: 'route.auto', block: row.block }]); if (made?.summary) toast(made.summary, undoAction()); };
      return el('span', { className: 'rack-strip' }, [connect]);
    }
    const node = nodeOf(row.mixer.id), { lane } = row.mixer;
    const gain = laneWords(node.params.gains, stripCount(node.params), '0')[lane] ?? '0', pan = laneWords(node.params.pan, stripCount(node.params), 'c')[lane] ?? 'c';
    const make = (label, value, min, max, format, write) => {
      const k = knob({ label: `${label} of ${row.name}`, value, min, max, step: 1, size: knobSize(), defaultValue: 0, format, disabled: locked, onCommit: write });
      k.classList.add('rack-knob');
      return k;
    };
    const mix = el('button', { className: 'rack-mix', textContent: String(lane + 1), disabled: locked, 'aria-label': `Mixer strip of ${row.name}: ${lane + 1} of ${row.mixer.id}`,
      title: `Strip ${lane + 1} of ${row.mixer.id}. Drag up or down, or click, to change it. The strip there changes places with it.` });
    mix.onpointerdown = (event) => {
      if (event.button !== 0 || locked) return;
      const from = event.clientY;
      let to = lane;
      follow(event, {
        move: (e) => { to = Math.max(0, Math.min(15, lane + Math.round((from - e.clientY) / 12))); mix.textContent = String(to + 1); mix.classList.toggle('changed', to !== lane); },
        end: () => { if (to === lane) { stripMenu(mix, row); return; } moveStrip(row, to); },
        cancel: () => { mix.textContent = String(lane + 1); mix.classList.remove('changed'); },
      });
    };
    mix.onkeydown = (event) => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); stripMenu(mix, row); } };
    return el('span', { className: 'rack-strip' }, [
      make('Pan', panNumber(pan), -32, 32, (v) => (v === 0 ? 'C' : v < 0 ? `L${-v}` : `R${v}`), (v) => writeLane(row.mixer, 'pan', lane, panText(v))),
      make('Level', Number.parseFloat(gain) || 0, -60, 12, (v) => `${v} dB`, (v) => writeLane(row.mixer, 'gains', lane, String(v))),
      mix,
    ]);
  }
  const moveStrip = (row, to) => songEdits([{ type: 'route.input', mixer: row.mixer.id, lane: row.mixer.lane, to }]);
  /** The strips of the mixer a row can move to, as the items of a list (the strip button and the menu of the row both use it). */
  function stripItems(row) {
    const node = nodeOf(row.mixer.id), used = new Map();
    for (const l of flat().links) if (l.to === node.id) used.set(Number(/(\d+)$/.exec(l.inName ?? '')?.[1] ?? 0) - 1, l.from);
    const count = Math.min(MOST_INPUTS, stripCount(node.params) + 1);
    return Array.from({ length: count }, (_, i) => ({ label: `Strip ${i + 1}${i === row.mixer.lane ? ' (now)' : used.has(i) ? `: changes places with ${used.get(i)}` : ''}`,
      edits: true, fn: () => { if (i !== row.mixer.lane) moveStrip(row, i); } }));
  }
  function stripMenu(button, row) {
    const at = button.getBoundingClientRect();
    showMenu(at.left, at.bottom, [{ head: `${row.name} on ${row.mixer.id}` }, ...stripItems(row)]);
  }

  function nameOf(row, locked) {
    const about = row.kind === 'closed' ? row.why : `${row.noSound ?? `${row.name}.`} Click opens it, right click gives the menu.`;
    const name = el('button', { className: `rack-name${row.noSound ? ' nosound' : ''}`, textContent: row.name, title: about });
    name.onclick = () => openRow(row, name);
    wireThingMenu(name, 'rack-row', () => name, () => rowItems(row), { readOnly: locked, label: `Actions of ${row.name}` });
    name.onkeydown = (event) => {
      if (event.key === 'F2' && !locked) { event.preventDefault(); renameRow(row); }
      if (event.key === 'Delete' && !locked) { event.preventDefault(); removeRow(row); }
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') { event.preventDefault(); step(row, event.key === 'ArrowDown' ? 1 : -1); }
    };
    return name;
  }
  /** Scrolls the row with this number into view and says where it stands. */
  function show(at) {
    const y = tops[at], high = rowHeightIn(sized(), rows[at]);
    if (y < list.scrollTop) list.scrollTop = y; else if (y + high > list.scrollTop + list.clientHeight) list.scrollTop = y + high - list.clientHeight;
    draw(true);
    return y;
  }
  const reveal = ({ detail }) => { const at = rows.findIndex((r) => r.block === detail); if (at >= 0) show(at); };
  function step(row, by) {
    const at = rows.findIndex((r) => r.block === row.block && r.name === row.name && r.kind === row.kind) + by;
    if (at < 0 || at >= rows.length) return;
    const y = show(at);
    [...space.children].find((x) => x.dataset.row === `${rows[at].block}/${rows[at].name}` && x.style.top === `${y}px`)?.querySelector('.rack-name')?.focus({ preventScroll: true });
  }

  /** What a click on a name opens: the window of the instrument, the sequencer of a channel, the grid of a drum voice. */
  function openRow(row, by = null) {
    const under = by ?? [...space.children].find((x) => x.dataset.row === `${row.block}/${row.name}`)?.querySelector('.rack-name');
    const spot = under?.getBoundingClientRect();
    select(row.block); notify();
    if (row.type === 'sequencer' || row.kind === 'channel') { import('./sequencer.js').then((m) => m.openSequencer(row.block, { pattern: row.pattern })).catch(say); return; }
    // in the lanes a drum voice opens beside its name, so the person stays there; elsewhere its block opens in the view of its patterns
    if (row.kind === 'voice' && behaviour('layout') === 'nectar') { voiceSound(row, { getBoundingClientRect: () => spot ?? list.getBoundingClientRect() }); return; }
    if (row.type === 'drums' || row.kind === 'voice' || row.kind === 'closed') { import('./patternview.js').then((m) => m.openPatternView(row.block)).catch(say); return; }
    // the window of a block (open-block.js); where that is not there yet the block is chosen and its panel shows it
    import('./open-block.js').then((m) => m.openBlock(row.block)).catch(() => {});
  }
  function voiceSound(row, at) {
    const written = () => rows.find((r) => r.block === row.block && r.kind === 'voice' && r.name === row.name);
    openVoiceSound(at, {
      name: row.name, locked: readOnly() || S.moduleStack.length > 0 || !!nodeOf(row.block)?.flags.includes('lock'),
      params: () => nodeOf(row.block)?.params ?? {},
      voice: () => { const r = written(), n = nodeOf(row.block); return r && n
        ? parseDrums(drumPattern(n.params, r.pattern).grid, r.width, blockVersion(n, songVersion(S.doc?.project))).voices[r.index] : null; },
      change: async (patch) => { const r = written(); return !!r && changeVoices(r, (voices) => voices.map((v, i) => (i === r.index ? { ...v, ...patch } : v))); },
      async choose(path) {
        const { folderAndSample, withMapEntry } = await import('./patternview.js'), target = folderAndSample(path);
        if (!target) { toast('This file has no folder of its own: put it in a folder first.'); return false; }
        return edit([{ type: 'setParameter', block: row.block, name: 'map', value: withMapEntry(nodeOf(row.block).params.map, row.name, target) }]);
      },
      patterns: () => import('./patternview.js').then((m) => m.openPatternView(row.block)).catch(say),
    });
  }
  const openNotes = (clip) => import('./roll-views.js').then((m) => (m.openRollFor ?? m.openRoll)(clip)).catch(say);

  function body(row, locked) {
    if (row.kind === 'block') {
      const { names, now } = patternsOf(row.block), box = el('span', { className: 'rack-pattern' });
      const said = now ? `Pattern: ${sayPattern(row, now)}` : '';   // whole, also where a long name ends in dots
      const pick = el('select', { className: 'rack-pick', 'aria-label': `Pattern of ${row.block}`, title: said, disabled: !names.length },
        names.map((name) => el('option', { value: name, textContent: sayPattern(row, name), selected: name === now })));
      pick.onchange = () => { lastBlock = row.block; showPattern(row.block, pick.value); update(true); };
      const more = el('button', { className: 'rack-new-pattern', textContent: '+', disabled: locked, title: 'A new pattern, with empty steps', 'aria-label': `New pattern of ${row.block}` });
      more.onclick = () => newPattern(row.block).catch(say);
      box.append(pick, more);
      box.append(lengthOf(row, locked), swingOf(row, locked), loopOf(row), clearOf(row, locked));
      return box;
    }
    if (row.kind === 'closed') return el('button', { className: 'rack-why', textContent: row.why, onclick: () => openRow(row) });
    if (row.steps) {
      const box = el('span', { className: 'rack-steps' });
      const beats = barBeats();
      row.steps.forEach((cell, i) => {
        const own = typeof cell === 'string', value = own ? cell : cell.value, bar = own ? Math.floor(i / row.bar) : cell.bar, stepAt = own ? i % row.bar : cell.step;
        const b = el('button', { className: `seqc ${beatOf(stepAt, row.bar ?? row.width, beats)} v${value === '.' ? 'rest' : value}${stepAt === 0 && bar > 0 ? ' newbar' : ''}`,
          textContent: value === '.' ? '' : value, disabled: locked,
          title: `${row.name}, ${bar ? `bar ${bar + 1}, ` : ''}step ${stepAt + 1}`, 'aria-label': `${row.name} step ${i + 1}${value === '.' ? '' : ' on'}` });
        b.dataset.bar = String(bar); b.dataset.step = String(stepAt); b.dataset.value = value;
        box.append(b);
      });
      if (!locked) {
        const where = { pattern: row.pattern, channel: row.name, sixteenths: row.width };
        wireSteps(box, row.kind === 'channel' ? {
          step: (at, value) => sequenceEdit(row.block, [{ type: 'seq.step', ...where, ...at, ...(value === null ? {} : { value }) }]),
          paint: (steps, value) => sequenceEdit(row.block, [{ type: 'seq.row-paint', ...where, steps, value }]),
        } : {
          step: (at, value) => writeVoice(row, [at.bar * row.bar + at.step], value ?? nextStep(row.steps[at.bar * row.bar + at.step])),
          paint: (steps, value) => writeVoice(row, steps.map((s) => s.bar * row.bar + s.step), value),
        }, { draws: true });
      }
      return box;
    }
    const clip = row.clip, text = row.kind === 'channel' ? row.text : clip ? notesOf(clip) : '';
    if (row.kind === 'sound' && !clip) {
      const n = nodeOf(row.block), file = act.sequenceFile(n);
      return el('span', { className: 'rack-notes empty', textContent: file || withoutClip(n, tplOf(n), flat().links) });
    }
    const n = clip ? nodeOf(clip) : null;
    const bars = row.kind === 'channel' ? row.bars : Math.max(1, ...[...String(text).matchAll(/(?:^|\s|")(\d+):/g)].map((m) => Number(m[1])).slice(0, 4000));
    const label = row.kind === 'channel' ? `Open the notes of ${row.name}` : `Open the notes of ${clip} in the piano roll`;
    const box = el('button', { className: 'rack-notes', 'aria-label': label, title: label }, [picture(text, bars)]);
    const how = n?.params.chords ? 'chords' : n?.params.melody ? 'melody' : /^\s*"?[A-Za-z(]/.test(String(n?.params.notes ?? '')) ? 'formula' : '';
    // Serendipity's word on every screen; the tooltip says what it means
    if (how) box.prepend(el('span', { className: 'rack-how', textContent: how, title: 'Written in the song text; the picture shows what plays' }));
    box.onclick = () => { if (row.kind === 'channel') openRow(row); else openNotes(clip); };
    return box;
  }

  /** The patterns of a block and the one that is shown. */
  function patternsOf(block) {
    const n = nodeOf(block);
    if (n.tpl === 'drums') return { names: [MAIN, ...parsePatterns(wordOf(n, 'patterns')).patterns.map((p) => p.name)], now: drumPattern(n.params, patternOf(block)).name };
    const names = (parseSeq(sequenceOf(n).text).seq?.patterns ?? []).map((p) => p.name);
    return { names, now: names.includes(patterns.get(block)) ? patterns.get(block) : names[0] ?? null };
  }
  const sayPattern = (row, name) => (row.type === 'drums' && name === MAIN ? 'main pattern' : name);

  /** A new pattern of the block with the same voices or channels and no steps. The rack shows it at once; it is heard with Loop, and in the song where a clip or the order of the patterns names it. */
  async function newPattern(block) {
    const n = nodeOf(block), drums = n.tpl === 'drums', taken = patternsOf(block).names;
    const free = drums ? uniqueName('pattern', taken) : (() => { for (let i = taken.length + 1; ; i++) if (!taken.includes(`pattern-${i}`)) return `pattern-${i}`; })();
    const input = el('input', { value: free, 'aria-label': 'Name of the pattern' });
    if (!(await ask('New pattern', 'Letters, digits, - and _.', [{ label: 'Cancel', value: false }, { label: 'Make it', value: true, primary: true }], [input]))) return;
    const name = input.value.trim();
    if (!NAME.test(name) || taken.includes(name)) { toast(taken.includes(name) ? `There is a pattern ${name} already.` : 'A name has letters, digits, - and _.'); return; }
    let made;
    if (drums) {
      const version = blockVersion(n, songVersion(S.doc?.project)), bar = stepsOfBlock(n.params.steps, beatsOfBlock(n)), open = drumPattern(n.params, patternOf(block));
      const empty = parseDrums(open.grid, gridWidth(open.grid, bar, version), version).voices.map((v) => ({ ...v, steps: '.'.repeat(bar), length: bar, tokens: undefined, rest: '', mute: false }));
      const { patterns: next, name: unique } = addPattern(parsePatterns(wordOf(n, 'patterns')).patterns, [], name, formatDrums(empty, bar, version));
      made = await edit([{ type: 'setParameter', block, name: 'patterns', value: formatPatterns(next) }]) && unique;
    } else made = await sequenceEdit(block, [{ type: 'seq.pattern-add', name, bars: 1 }]) && name;
    if (!made) return;
    lastBlock = block;
    showPattern(block, made);
    toast(`Added the pattern ${made}. It has no steps yet.`, undoAction());
    update(true);
  }

  /** How many steps the pattern has: its bars times the steps of a bar. New steps are empty. */
  function lengthsOf(row) {
    const inside = rows.find((r) => r.block === row.block && (r.kind === 'voice' || r.kind === 'channel'));
    if (!inside) return null;
    const bar = inside.kind === 'voice' ? inside.bar : inside.width, bars = inside.kind === 'voice' ? inside.width / inside.bar : inside.bars;
    const set = async (to) => {
      if (inside.kind === 'channel') { await sequenceEdit(row.block, [{ type: 'seq.pattern-set', pattern: inside.pattern, bars: to }]); return; }
      let lost = 0;
      const made = await changeVoices(inside, (voices) => { const cut = withLength(voices, inside.width, to * bar); lost = cut.lost; return cut.voices; }, to * bar);
      if (made && lost) toast(`${lost} step${lost === 1 ? '' : 's'} behind the new end went.`, undoAction());
    };
    return { bar, bars, choices: [...new Set([1, 2, 3, 4, 6, 8, bars])].sort((a, b) => a - b), set };
  }
  function lengthOf(row, locked) {
    const all = lengthsOf(row);
    if (!all) return '';
    const { bar, bars, choices, set } = all;
    const pick = el('select', { className: 'rack-length', disabled: locked, 'aria-label': `Steps of the pattern of ${row.block}`, title: `The length of this pattern. A bar has ${bar} steps.` },
      choices.map((n) => el('option', { value: String(n), textContent: `${n * bar} steps`, selected: n === bars })));
    pick.onchange = () => set(Number(pick.value)).catch(say);
    return pick;
  }

  function setSwing(row, value) {
    if (value === blockSwing(nodeOf(row.block))) return;
    const which = { block: row.block, name: 'swing' };
    edit([value === 0 ? { type: 'removeParameter', ...which } : { type: 'setParameter', ...which, value: `${value}%` }]).catch(say);
  }

  /** The swing of the whole block, drums or sequencer. A voice or a channel can have its own, with the knob of its row. */
  function swingOf(row, locked) {
    const now = blockSwing(nodeOf(row.block));
    const box = el('input', { type: 'number', className: 'rack-swing', min: 0, max: 60, step: 5, value: String(now), disabled: locked, 'aria-label': `Swing of ${row.block} in percent`,
      title: 'How much later the steps between the beats come, 0 to 60 percent. It counts for every pattern of this block.' });
    box.onchange = () => {
      const value = Math.max(0, Math.min(60, Math.round(Number(box.value) || 0)));
      box.value = String(value);
      setSwing(row, value);
    };
    return el('label', { className: 'note rack-swing-label' }, ['swing ', box, ' %']);
  }

  /** Plays the pattern that is shown over and over: with the Pattern mode of the transport bar, or as the step grid does it. */
  function loopOf(row) {
    const button = el('button', { className: 'rack-loop', textContent: '▶ Loop', title: 'Repeats this pattern. Click again to stop.',
      'aria-label': `Loop the pattern of ${row.block}` });
    button.onclick = async () => {
      lastBlock = row.block;
      select(row.block); notify();
      const bar = await import('./transport-bar.js').catch(() => null);
      if (bar?.togglePatternSong && bar.playPause) { if (bar.playMode() !== 'pattern') bar.togglePatternSong(); await bar.playPause(); return; }
      const player = await import('./player.js');
      if (looped) { looped = false; player.setLoop(false); player.stop(); return; }
      await build(row.block);
      const take = S.build?.takes?.[row.block];
      if (!take) return;
      looped = true; player.setLoop(true);
      await player.play(take);
    };
    return button;
  }

  const stepRows = (row) => rows.filter((r) => r.block === row.block && (r.kind === 'voice' || r.kind === 'channel') && r.steps);
  async function clearPattern(row) {
    const inside = stepRows(row);
    if (!inside.length) return;
    const done = row.type === 'drums' ? await changeVoices(inside[0],
      (voices) => voices.map((v) => ({ ...v, steps: '.'.repeat(inside[0].width), length: inside[0].width, tokens: undefined, rest: '' })))
      : await sequenceEdit(row.block, inside.map((r) => ({ type: 'seq.row', pattern: r.pattern, channel: r.name, row: null })));
    if (done) toast('The pattern is empty.', undoAction());
  }
  function clearOf(row, locked) {
    const inside = stepRows(row);
    const button = el('button', { className: 'rack-clear', textContent: 'Clear', disabled: locked || !inside.length, title: 'Take every step out of this pattern',
      'aria-label': `Clear the pattern of ${row.block}` });
    button.onclick = () => clearPattern(row).catch(say);
    return button;
  }

  async function renameRow(row) {
    const input = el('input', { value: row.name, 'aria-label': 'Name' });
    if (row.kind === 'voice' || row.kind === 'closed') { openRow(row); return; }
    if (!(await ask('Rename', 'Letters, digits, - and _.', [{ label: 'Cancel', value: false }, { label: 'OK', value: true, primary: true }], [input]))) return;
    const to = input.value.trim();
    if (!to || to === row.name) return;
    if (row.kind === 'channel') await sequenceEdit(row.block, [{ type: 'seq.channel-rename', channel: row.name, to }]); else await act.renameBlock(row.block, to);
  }
  async function removeRow(row) {
    if (row.kind === 'channel') { await sequenceEdit(row.block, [{ type: 'seq.channel-remove', channel: row.name }]); return; }
    if (row.kind === 'voice') {
      if (rows.filter((r) => r.block === row.block && r.kind === 'voice').length < 2) { toast('A pattern keeps one voice at least. Delete the block to take the drums out.'); return; }
      await changeVoices(row, (voices) => voices.filter((_, i) => i !== row.index));
      return;
    }
    const line = model?.lines.find((l) => l.id === row.line);
    if (line && line.sources.length === 1) await act.removeLine(line);
    else toast(`${row.name} shares its line with other sounds: take it out on the board.`);
  }
  async function copyRow(row) {
    if (row.kind === 'channel') { await sequenceEdit(row.block, [{ type: 'seq.channel-copy', channel: row.name }]); return; }
    const made = await songEdits([{ type: 'clip.copy-block', block: row.block, bus: row.mixer?.id ?? null }]);
    if (made?.summary) toast(made.summary, undoAction());
  }
  /** The items of the menu of a row; the plan (rack-row in ThingMenus.txt) puts them in order and the shell greys the ones that change the song while it is locked. */
  function rowItems(row) {
    const steps = !!row.steps;
    const cells = (every) => (row.kind === 'voice' ? row.steps.map((_, i) => i) : []).filter((i) => i % every === 0);
    const fill = (every) => ({ label: `Every ${every} steps`, edits: true, fn: async () => {
      if (row.kind === 'channel') { await sequenceEdit(row.block, [{ type: 'seq.row-fill', pattern: row.pattern, channel: row.name, every, sixteenths: row.width }]); return; }
      await changeVoices(row, (voices) => withSteps(withSteps(voices, row.index, row.steps.map((_, i) => i), '.'), row.index, cells(every), 'x'));
    } });
    const long = row.kind === 'block' ? lengthsOf(row) : null;
    return [
      { label: 'Open', fn: () => openRow(row) },
      ...(row.clip ? [{ label: 'Piano roll', fn: () => openNotes(row.clip) }] : []),
      { label: 'Show in the text', fn: () => import('./panels.js').then((m) => m.gotoSource(nodeOf(row.block))).catch(say) },
      ...(steps ? [{ label: 'Fill steps', children: [2, 4, 8].map(fill) }] : []),
      ...(row.mixer && row.kind !== 'voice' && row.kind !== 'channel' && row.kind !== 'closed' ? [{ label: 'Strip of the mixer', children: stripItems(row) }] : []),
      // what the head has no room for in a narrow rack is here at every width
      ...(row.kind === 'block' ? [
        { label: 'New pattern...', edits: true, fn: () => newPattern(row.block).catch(say) },
        { label: `Swing: ${blockSwing(nodeOf(row.block))}%`, children: [0, 10, 20, 30, 40, 50, 60].map((v) => ({ label: `${v}%`, edits: true, fn: () => setSwing(row, v) })) },
        ...(long ? [{ label: `Length: ${long.bars * long.bar} steps`, children: long.choices.map((n) => ({ label: `${n * long.bar} steps`, edits: true, fn: () => long.set(n).catch(say) })) }] : []),
        { label: 'Clear the pattern', edits: true, fn: () => clearPattern(row).catch(say) },
      ] : []),
      ...(row.kind === 'voice' || row.kind === 'closed' ? [] : [{ label: 'Rename…', hint: 'F2', edits: true, fn: () => renameRow(row).catch(say) },
        { label: 'Duplicate', edits: true, fn: () => copyRow(row).catch(say) }]),
      { label: 'Delete', danger: true, edits: true, fn: () => removeRow(row).catch(say) },
    ];
  }

  let stepsShown = false;
  /** The steps of the drums are what is tapped most: the first time, the list scrolls to them when they would be out of sight. */
  function showSteps() {
    if (stepsShown || !frame() || !list.clientHeight || !rows.length) return;
    stepsShown = true;
    const at = rows.findIndex((r) => r.type === 'drums');
    if (at >= 0 && tops[at] + rowHeightIn(sized(), rows[at]) * 2 > list.clientHeight) list.scrollTop = tops[at];
  }

  /** Draws the rows that are in view. A drag over the steps holds the drawing until it is done. */
  function draw(force = false) {
    if (gone) return;
    if (held && !force) { waiting = true; return; }
    place();
    space.style.height = `${total}px`;
    // on a phone the button follows the last row instead of taking a row of the screen, and the list opens at the drums
    const home = frame() ? list : root;
    if (foot.parentElement !== home) home.append(foot);
    showSteps();
    // the rows lie over each other's place, so the longest one says how far the list scrolls to the side
    const longest = Math.max(0, ...rows.map((r) => r.steps?.length ?? 0));
    space.style.minWidth = longest > 16 && !frame()
      ? `${sized() === 'narrow' ? 40 + longest * 42 : Math.max(780, 250 + longest * (sized() ? 42 : 24.5))}px` : '';
    const { first, last } = visibleByTop(tops, total, list.scrollTop, list.clientHeight || 400);
    const state = `${first}-${last}-${sized()}`;   // the width can change the rows that are drawn
    if (!force && state === drawn) return;
    drawn = state;
    const active = document.activeElement, focus = space.contains(active)
      ? { row: active.closest('.rack-row')?.dataset.row, at: [...(active.closest('.rack-row')?.querySelectorAll('button,select,[tabindex]') ?? [])].indexOf(active) } : null;
    space.replaceChildren(...rows.slice(first, last).map((row, i) => rowEl(row, first + i)));
    if (!rows.length) space.append(el('p', { className: 'rack-empty', textContent: 'No instrument yet. Add your first one below.' }));
    add.textContent = rows.length ? '+ Add instrument' : 'Add your first instrument';
    add.disabled = readOnly() || S.moduleStack.length > 0;
    if (focus?.row) [...space.children].find((x) => x.dataset.row === focus.row)?.querySelectorAll('button,select,[tabindex]')[focus.at]?.focus({ preventScroll: true });
  }
  function update(force = true) { if (gone) return; try { read(); } catch (error) { console.error('rack', error); return; } draw(force && !held); if (held) waiting = true; }

  add.onclick = () => {
    const at = add.getBoundingClientRect(), types = sourceTypes(Object.values(S.tpl || {})), first = act.FIRST_SOURCES.filter((t) => types.includes(t));
    const item = (t) => ({ label: S.tpl[t]?.title ?? t, fn: () => addInstrument(t).catch(say) });
    showMenu(at.left, at.top, [{ head: 'Add an instrument' }, { label: 'Drum rack: kick, clap, hat and snare', fn: () => makeRack().catch(say) },
      ...first.filter((t) => t !== 'drums' && t !== 'import-audio').map(item),
      { label: 'More', children: types.filter((t) => !first.includes(t)).map(item) }]);
  };
  async function addInstrument(type) {
    const terminal = model?.terminals[0] ?? null;
    if (terminal && connectsNew()) { await act.newLine(type, terminal, Math.max(4, ...flat().nodes.flatMap((n) => (n.parts ?? []).map((p) => p.at + (Number(p.length) || 1) - 1)))); return; }
    await addSound({ type, name: freeName(type) });
  }
  wireRackDrop(root, {
    rows: () => rows,
    rowOf: (event) => { const at = event.target.closest?.('.rack-row')?.dataset.row; return at ? rows.find((r) => `${r.block}/${r.name}` === at) ?? null : null; },
    why: () => (readOnly() || S.moduleStack.length ? 'the song cannot be edited now' : ''),
    async replace(row, path) {
      if (row.kind === 'channel') return sequenceEdit(row.block, [{ type: 'seq.channel-set', channel: row.name, settings: { sample: path } }]);
      const { folderAndSample, withMapEntry } = await import('./patternview.js'), target = folderAndSample(path);
      if (!target) { toast('This file has no folder of its own: put it in a folder first.'); return false; }
      return edit([{ type: 'setParameter', block: row.block, name: 'map', value: withMapEntry(nodeOf(row.block).params.map, row.name, target) }]);
    },
    async add(block, sounds) {
      if (!block) return !!(await makeRack({ samples: sounds }));
      lastBlock = block;
      return sequenceEdit(block, sounds.map(({ name, file }) => ({ type: 'seq.channel-add', name, fromFile: true, kind: 'drum', settings: { sample: file } })));
    },
  });
  // the head of a block stays in view when the steps scroll to the side
  list.addEventListener('scroll', () => { space.style.setProperty('--rack-x', `${list.scrollLeft}px`); draw(); }, { passive: true });
  space.addEventListener('pointerdown', (event) => { held = true; lastBlock = event.target.closest('.rack-row')?.dataset.block ?? lastBlock; }, true);
  const release = () => { if (!held) return; setTimeout(() => { held = false; if (waiting) { waiting = false; update(true); } }, 0); };
  addEventListener('pointerup', release, true); addEventListener('pointercancel', release, true);
  const off = subscribe(() => update(true));
  const seen = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(() => draw());
  seen?.observe(list);
  // the rows are laid out for the screen they are on: turning the phone draws them again
  const turned = () => { foot.querySelector('.note').textContent = footWords(); update(true); };
  document.addEventListener('ample:frame', turned);
  document.addEventListener('ample:reveal', reveal);
  update(true);
  const rack = {
    update: () => update(true),
    has: (node) => root.contains(node),
    /** Ctrl+B in the Nectar keys: a second one of the row that has the keys. */
    duplicate() {
      const at = document.activeElement?.closest?.('.rack-row')?.dataset.row, row = rows.find((r) => `${r.block}/${r.name}` === at);
      if (!row) { toast('Choose a row first.'); return; }
      if (row.kind === 'voice' || row.kind === 'closed') { toast(`${row.name} is a sound of its kit: a pattern has it once.`); return; }
      copyRow(row).catch(say);
    },
    focus: () => { (space.querySelector('.rack-steps .seqc, .rack-name') ?? add).focus({ preventScroll: true }); },
    dispose() {
      gone = true; off(); seen?.disconnect(); document.removeEventListener('ample:frame', turned);
      document.removeEventListener('ample:reveal', reveal);
      removeEventListener('pointerup', release, true); removeEventListener('pointercancel', release, true);
      racks.delete(rack); root.remove();
    },
  };
  racks.add(rack);
  return rack;
}

const freeName = (base) => { const names = new Set(flat().nodes.map((n) => n.id)); let name = base; for (let i = 2; names.has(name); i++) name = `${base}-${i}`; return name; };

let lastBlock = null;   // the block of the row that was used last in a rack
let looped = false;   // the pattern of a block plays over and over
/**
 * The pattern that is open in the rack, for the Pattern button and L: { block, pattern, at, bars }, or null when the song has no block with patterns. The chosen block, else the one that was
 * used last in the rack, else the first. at is the first bar of the song that plays it, null when the song never does; pattern is `main` for the pattern line of a drums block.
 */
export function patternInRack() {
  const has = (n) => n && (n.tpl === 'drums' || n.tpl === 'sequencer') && !n.flags?.includes('disabled');
  const n = [nodeOf(S.sel), nodeOf(lastBlock), ...flat().nodes].find(has);
  if (!n) return null;
  const start = n.parts?.length ? Math.min(...n.parts.map((p) => p.at)) : 1;
  if (n.tpl === 'sequencer') {
    const seq = parseSeq(sequenceOf(n).text).seq, open = seq?.patterns.find((p) => p.name === patterns.get(n.id)) ?? seq?.patterns[0];
    return open ? { block: n.id, pattern: open.name, ...patternPlace({ type: n.tpl, start, pattern: open.name, seq, bars: open.bars }) } : null;
  }
  const open = drumPattern(n.params, patternOf(n.id)), pattern = open.name === MAIN ? 'main' : open.name;
  const bar = stepsOfBlock(n.params.steps, beatsOfBlock(n)), wide = gridWidth(open.grid, bar, blockVersion(n, songVersion(S.doc?.project)));
  return { block: n.id, pattern, ...patternPlace({ type: n.tpl, start, pattern, sections: parseSong(wordOf(n, 'song')).entries, bars: wide / bar }) };
}

/** Whether the song has a rack to show: a block with steps. */
export const hasRack = () => flat().nodes.some((n) => n.tpl === 'drums' || n.tpl === 'sequencer');

/**
 * Makes the first rack of the song: kick, clap, hat and snare with no steps yet, connected to the mixer, in one step of Undo. With samples it is a sequencer that plays those files.
 * @returns {Promise<string | null>} the block
 */
export async function makeRack({ samples = [] } = {}) {
  if (readOnly()) { toast('This song is read-only: a channel rack cannot be added now.'); return null; }
  const bars = Math.min(256, Math.max(4, ...flat().nodes.flatMap((n) => (n.parts ?? []).map((p) => p.at + (Number(p.length) || 1) - 1))));
  const made = await songEdits([{ type: 'kept.new-rack', bars, connect: connectsNew(), ...(samples.length ? { samples } : {}) }]);
  if (!made) return null;
  const [block] = made.selection?.names ?? [];
  select(block); notify();
  toast(`Added the channel rack ${block}.${made.summary ? ` ${made.summary}` : ''}`, undoAction());
  return block ?? null;
}

/** A sound as a new channel of the first sequencer of the song, or of a new one: the menu of a sound of a pack. */
export async function addToRack(path) {
  if (readOnly()) { toast('This song is read-only.'); return false; }
  const there = flat().nodes.find((n) => n.tpl === 'sequencer' && !n.flags?.includes('lock')), name = path.split('/').pop().replace(/\.[^.]+$/, '');
  if (!there) return !!(await makeRack({ samples: [{ name, file: path }] }));
  const made = await sequenceEdit(there.id, [{ type: 'seq.channel-add', name, fromFile: true, kind: 'drum', settings: { sample: path } }]);
  if (made) toast(`${name} is a new channel of ${there.id}. Set its steps in the channel rack.`, undoAction());
  return made;
}

let win = null;
export const rackWindowOpen = () => !!win;
/** The rack in a window of its own over the workspace. Asked for once more, it closes. */
export function toggleRackWindow() {
  if (win) { win.close(); return false; }
  const before = document.activeElement;
  const body = el('div', { className: 'rack-body' });
  const box = el('div', { id: 'rack-window', className: 'rack-window', role: 'dialog', 'aria-label': 'Channel rack' }, [
    el('div', { className: 'rack-bar' }, [el('strong', { textContent: 'Channel rack' }), el('span', { className: 'sp' }),
      el('button', { className: 'seqx', textContent: '✕', 'aria-label': 'Close the channel rack', title: 'Close (F6)' })]), body,
  ]);
  document.body.append(box);
  const rack = mountRack(body);
  win = { close() { rack.dispose(); box.remove(); win = null; before?.focus?.({ preventScroll: true }); } };
  box.querySelector('.rack-bar .seqx').onclick = () => win?.close();
  box.onkeydown = (event) => { if (event.key === 'Escape' && !event.defaultPrevented) { event.stopPropagation(); win?.close(); } };
  const bar = box.querySelector('.rack-bar');
  bar.onpointerdown = (event) => {
    if (event.button !== 0 || event.target.closest('button')) return;
    const at = box.getBoundingClientRect();
    const put = (x, y) => { box.style.left = `${Math.max(0, Math.min(innerWidth - 80, x))}px`; box.style.top = `${Math.max(0, Math.min(innerHeight - 40, y))}px`; box.style.transform = 'none'; };
    follow(event, { move: (e) => put(at.left + e.clientX - event.clientX, at.top + e.clientY - event.clientY), end: () => {}, cancel: () => put(at.left, at.top) });
  };
  rack.focus();
  return true;
}

// Duplicate and Deselect of the page (Ctrl+B and Ctrl+D in the Nectar keys) are these while a rack has the keys
const activeRack = () => [...racks].find((rack) => rack.has(document.activeElement));
setTimeout(() => keymap.commandsOf?.('rack', { active: () => !!activeRack(), duplicate: () => activeRack()?.duplicate(), deselect: () => { select(null); notify(); } }), 0);
