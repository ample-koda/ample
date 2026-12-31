// GUI flow 4: one mixer for the whole song, as the "Mixer" tab of the bottom panel: a strip for every mixer, bus and master block of the song (faders and pans written into the
// song like the Advanced panel does), and the level of the song that is playing on the right. Everything it shows is read from the song again whenever the song changes.
// Nothing here is state of the screen only: gain, pan, mute and solo are the `gains`, `pan`, `mutes` and `solos` of the mixer block, the master fader is the `limiter` of the master.
import { FoldState, folds as foldsAt, many, onMany, parts as partsOf, shows } from '../lib/many-lines.mjs';
import { frame as phoneFrame } from './phone-frame.js';
import { el, showMenu, toast, wireThingMenu } from './ui.js';
import { liveMenu } from './menu-options.js';
import { keepFocus } from './keep-focus.js';
import { openBlock, openBlockEditor, showBlockSource } from './open-block.js';
import { wireControlMenu } from './control-menu.js';
import { keptValue } from './automation-actions.js';
import { openEffectPicker } from './effect-picker.js';
import { curveHeld, curveValue, heldValue, knobHeld, knobMoved } from './knob-tape.js';
import { behaviour } from './workflow.js';
import { channelSteered, channelText, firstCurveValue, isChannelCurve } from '../lib/mix-channels.mjs';
import { blockColour, setBlockColour } from './block-colour.js';
import { tintColour, tintOf, tintWritten } from '../lib/tint.mjs';
import { QUICK, fitsStrip } from '../lib/effect-list.mjs';
import { S, edit, flat, readOnly, songEdits, subscribe } from './store.js';
import { laneCount, laneOf, sendOf } from '../lib/mixer-lanes.mjs';
import { playerState, playerLoudness, resetPlayerLoudness } from './player.js';
import { outputLevels } from './playback-volume.js';
import { blockLevels } from './play-fx.js';
import { chainActive, chainLoudness, chainLevels, chainPreview, chainState, onChain, startChain, stopChain } from './live-chain.js';
import { knob } from './studio/knob.js';
import { MAX_DB, MIN_DB, SCALE_MAX_DB, aboveScale, clampLevel, faderAt, levelOfFader, spokenLevel, stepLevel, typedLevel } from '../lib/mixer-level.mjs';

const STRIP_TYPES = ['mixer', 'bus', 'master', 'volume'];
const parts = (value, fallback) => String(value || fallback).replace(/^"|"$/g, '').trim().split(/\s+/);
const dbOf = (level) => (level > 0.00001 ? Math.max(-60, 20 * Math.log10(level)) : -60);
/**
 * A mixer on the page: { host, shown(): whether it is on the screen, bars, stripMeters: [{ meter, id, master }] of every bus, volume and master strip, foldMeters: [{ meter, sources }] of every group, chanMeters: [{ meter, src }] of every input }.
 * The tab at the bottom is one; mountMixer makes more (the layout of the workspace gives them a place).
 */
const views = new Set();
let view = null;   // the one that is drawn now
let chosen = null;   // the strip the mouse or the keys used last: 'mixer:input' or the block; F2 renames it
let frame = 0;
const extraOpen = new Set();   // strips that show their sends and effects in place of the fader (phone only; a view choice)
const showEmpty = new Set();   // mixer ids whose trailing empty inputs are shown (a view choice only; lost on reload)

const SCOPE_KEY = 'ample.mix.scope';
const scopeGet = () => { try { return localStorage.getItem(SCOPE_KEY) || ''; } catch { return ''; } };
const scopeSet = (v) => { try { localStorage.setItem(SCOPE_KEY, v); } catch { /* none */ } };

// A small glyph per kind of source block (a text symbol, so it follows the theme colours).
const GLYPH = { drums: '◉', bass: '≋', piano: '♫', synth: '∿', gm: '♪', sampler: '▦', 'import-audio': '▤', 'ai-voice': '◖', choir: '◖', 'ace-music': '✦', mixer: '⊞', bus: '⊞', volume: '▮' };
const glyphOf = (tpl) => GLYPH[tpl] || '♪';
const fill = (list, n, dflt) => Array.from({ length: n }, (_, i) => list[i] ?? dflt);
const panNumber = (p) => { const v = String(p || 'c').toLowerCase(); return v === 'l' ? -32 : v === 'r' ? 32 : v === 'c' ? 0 : Number(v) || 0; };
const panText = (n) => (n <= -32 ? 'l' : n >= 32 ? 'r' : n === 0 ? 'c' : String(n));
const panLabel = (n) => (n === 0 ? 'C' : n < 0 ? `L${-n}` : `R${n}`);
const DB_TICKS = [12, 0, -12, -24, -36, -60];

/** A meter of two bars (left, right) with a peak-hold line over each: the line stays at the highest level for a moment and then falls. Click it to clear the hold. */
function makeMeter(cls) {
  const bars2 = [el('b'), el('b')], peaks = [el('s', { className: 'mixpk' }), el('s', { className: 'mixpk' })];
  const root = el('i', { className: cls, 'aria-hidden': 'true', title: 'Level; the line is the peak (click to clear it)' }, [...bars2, ...peaks]);
  const state = { bars: bars2, peaks, hold: [-60, -60], since: [0, 0] };
  root.onclick = () => { state.hold = [-60, -60]; peaks.forEach((p) => { p.style.bottom = '0%'; }); };
  return { root, state };
}
function paintMeter(m, left, right, now, peaks = null) {
  [left, right].forEach((level, k) => {
    const lvl = dbOf(level), db = peaks ? Math.max(lvl, dbOf(peaks[k])) : lvl;
    m.bars[k].style.height = `${Math.round((lvl + 60) / 60 * 100)}%`;
    if (db >= m.hold[k]) { m.hold[k] = db; m.since[k] = now; } else if (now - m.since[k] > 1200) m.hold[k] = Math.max(db, m.hold[k] - 0.6);
    m.peaks[k].style.bottom = `${Math.round((m.hold[k] + 60) / 60 * 100)}%`;
    m.peaks[k].classList.toggle('hot', m.hold[k] > -1);
  });
}
const faderScale = (lo, hi) => el('div', { className: 'mixticks', 'aria-hidden': 'true' }, DB_TICKS.filter((d) => d >= lo && d <= hi).map((d) => el('span', { textContent: String(d), style: `bottom:${((d - lo) / (hi - lo) * 100).toFixed(1)}%` })));
// one input writes its item of the list, or its own parameter (gain2, pan2) when the song has that: the one that counts (mix-channels.mjs)
const writeChannel = (node, kind, i, items, text) => {
  const own = `${kind}${i + 1}`, write = node.params?.[own] !== undefined ? { name: own, value: text } : { name: kind === 'gain' ? 'gains' : 'pan', value: `"${items.join(' ')}"` };
  if (kind === 'pan') chainPreview(node.id, write.name, write.value);
  return edit([{ type: 'setParameter', block: node.id, ...write }]);
};
const writeFlags = (node, name, flags) => { chainPreview(node.id, name, `"${flags.join(' ')}"`); return edit([{ type: 'setParameter', block: node.id, name, value: `"${flags.join(' ')}"` }]); };

// The effects between a source and its mixer input, shown as chips under the fader. The server makes the change (chain.*, docs/song-edits.md): one step of Undo.
// what the + and "Add effect" offer: the four quick ones, and the list of all of them
const effectItems = (add, x, y, back) => [
  ...QUICK.filter(([id]) => S.tpl[id]).map(([id, label]) => ({ label, fn: () => add(id) })), '-',
  { label: 'All effects…', fn: () => openEffectPicker(x, y, { choose: add, back }) },
];
/** The menu of an effect chip (plan mixer-effect): the lines of its buttons. `first` and `last` say where it stands in its chain. */
function wireEffectMenu(chip, fx, { off, first, last, toggle, move, remove }) {
  wireThingMenu(chip, 'mixer-effect', () => chip, () => [
    { label: 'Open', fn: () => openBlockEditor(fx.id) },
    ...(hasEnabled(fx.tpl) ? [{ label: off ? 'Switch on' : 'Bypass', edits: true, fn: toggle }] : []),
    { label: 'Earlier', edits: true, disabled: first, reason: first ? 'It is the first effect of the chain' : '', fn: () => move(-1) },
    { label: 'Later', edits: true, disabled: last, reason: last ? 'It is the last effect of the chain' : '', fn: () => move(1) },
    { label: 'Go to its line in Source', fn: () => showBlockSource(fx.id) },
    { label: 'Remove', danger: true, edits: true, fn: remove },
  ], liveMenu({ label: `Actions of ${fx.title || fx.id}` }));
}
const hasEnabled = (tpl) => (S.tpl[tpl]?.parameters || []).some((p) => p.name === 'enabled');
function fxBox(lane, mixerId, i) {
  const box = el('div', { className: 'mixfx', role: 'group', 'aria-label': `${mixerId} input ${i + 1} effects` });
  const chain = (type, effect, more) => songEdits([{ type, mixer: mixerId, lane: i, effect, ...more }]);
  const button = (textContent, label, title, onclick, more) => el('button', { type: 'button', textContent, 'aria-label': label, title, onclick, ...more });
  for (const [k, fx] of lane.chain.entries()) {
    const off = String(fx.params.enabled ?? 'on').replace(/"/g, '') === 'off';
    const row = [];
    if (hasEnabled(fx.tpl)) {
      row.push(button('', `${fx.id} ${off ? 'switch on' : 'bypass'}`, off ? 'Bypassed: click to switch the effect on' : 'On: click to bypass it (enabled off)',
        () => songEdits([{ type: 'chain.enable', block: fx.id, on: off }]), { className: `mixfxbyp${off ? '' : ' on'}`, 'aria-pressed': String(!off), 'data-focus-name': `bypass ${fx.id}` }));
    }
    row.push(el('button', { type: 'button', className: 'mixfxname', textContent: fx.title || fx.id, title: `${fx.tpl}: open its controls`, onclick: () => openBlockEditor(fx.id) }));
    const tools = el('span', { className: 'mixfxtools' }, [
      button('‹', `${fx.id} earlier`, 'Move earlier in the chain', () => chain('chain.move', fx.id, { by: -1 }), { disabled: k === 0 }),
      button('›', `${fx.id} later`, 'Move later in the chain', () => chain('chain.move', fx.id, { by: 1 }), { disabled: k === lane.chain.length - 1 }),
      button('×', `${fx.id} remove`, 'Remove this effect from the chain', () => chain('chain.remove', fx.id))]);
    const chip = el('div', { className: `mixfxchip${off ? ' off' : ''}`, 'data-fx': fx.id }, [el('div', { className: 'mixfxrow' }, row), tools]);
    wireEffectMenu(chip, fx, { off, first: k === 0, last: k === lane.chain.length - 1, toggle: () => songEdits([{ type: 'chain.enable', block: fx.id, on: off }]),
      move: (by) => chain('chain.move', fx.id, { by }), remove: () => chain('chain.remove', fx.id) });
    box.append(chip);
  }
  const add = button('+', `${mixerId} input ${i + 1} add effect`, 'Add an effect between the source and the mixer', (ev) => {
    ev.stopPropagation();
    const r = add.getBoundingClientRect();
    showMenu(r.left, r.bottom, effectItems((id) => chain('chain.add', id), r.right + 4, r.top, add));
  }, { className: 'mixfxadd', disabled: readOnly() });
  box.append(add);
  return box;
}

// The sends of an input to the shared reverb and delay: all of it is written in the song (send.level, docs/song-edits.md), nothing here is state of the screen.
const SEND_KINDS = [['reverb', 'Rev', 'Reverb'], ['delay', 'Dly', 'Delay']];
const OFF_DB = -60;
function sendKnobs(node, i, lane, graph) {
  const row = el('div', { className: 'mixsends', role: 'group', 'aria-label': `${node.id} input ${i + 1} sends` });
  for (const [kind, short, long] of SEND_KINDS) {
    // the send of this input has the input at its first place
    const existing = sendOf(graph, lane, kind), target = existing && { block: existing.send.id, name: 'level1' }, steered = Boolean(existing)
      && channelSteered(existing.send.params, graph.links, existing.send.id, 'level1');
    const write = (level) => songEdits([{ type: 'send.level', mixer: node.id, lane: i, kind, level }]);
    const k = knob({
      label: short, value: existing?.level ?? OFF_DB, min: OFF_DB, max: 0, step: 1, size: 28, unit: 'dB', defaultValue: OFF_DB, block: existing?.send.id ?? node.id,
        menuLabel: `${long} send of input ${i + 1}`,
      learn: target, disabled: steered, noCurve: 'This input has no send yet: turn the knob up first.', format: (v) => (steered ? 'control' : existing?.curve
        && curveValue(target) === null ? 'curve' : v <= OFF_DB ? 'off' : `${v}`), onCommit: write,
      onPreview: (v) => { if (target) chainPreview(target.block, 'level1', `${v} dB`); },
    });
    k.classList.add('mixsend');
    k.title = `${long} send: how much of this input goes to the shared ${long.toLowerCase()} bus (drag, arrows, wheel; double-click: off)`;
    k.querySelector('svg').setAttribute('aria-label', `${node.id} input ${i + 1} ${kind} send`);
    k.addEventListener('dblclick', (e) => {
      e.stopPropagation();
      if (existing && !existing.curve && !steered) write(OFF_DB);
    }, true);
    row.append(k);
  }
  return row;
}

/** The right click of a fader (an input of the type range): the menu every control has. */
// A browser range cannot hold a value above its max, so a level above +12 dB is kept in `realLevel` while the thumb stands at the top (lib/mixer-level.mjs).
const levelNow = (range) => levelOfFader(range.realLevel, Number(range.value));
/** Puts the thumb, the mark above the scale and the spoken value of a fader at a level; the song is not written. */
function showLevel(range, db) {
  range.realLevel = db; range.value = String(faderAt(db));
  range.classList.toggle('above', aboveScale(db));
  range.setAttribute('aria-valuetext', spokenLevel(db));
  return db;
}
/** Sets a level as a person would: heard while it moves and written once (the input and change events of the fader). */
function setLevel(range, db) { showLevel(range, db); range.dispatchEvent(new Event('input')); range.dispatchEvent(new Event('change')); }
const LEVEL_KEYS = { ArrowUp: 1, ArrowRight: 1, ArrowDown: -1, ArrowLeft: -1, PageUp: 6, PageDown: -6 };
/** A key step on a fader at +12 or above goes from the real level; the range itself would start from the top of its scale and drop a level of +21 to +11.9. */
function levelKeys(range) {
  range.addEventListener('keydown', (e) => {
    const by = LEVEL_KEYS[e.key], real = levelNow(range);
    if (by === undefined || range.disabled || e.altKey || e.ctrlKey || e.metaKey || !(aboveScale(real) || (real === SCALE_MAX_DB && by > 0))) return;
    e.preventDefault();
    setLevel(range, stepLevel(real, e.shiftKey && Math.abs(by) === 1 ? by * 6 : by));
  });
}
/** A click on the number of a strip types the level there: Enter keeps it, Esc cancels, a number outside the range stays open with the reason. */
function levelTyping(readout, range, lo = MIN_DB, hi = MAX_DB) {
  readout.title = `Click to type a level from ${lo} to ${hi} dB`;
  readout.addEventListener('click', () => {
    if (range.disabled || readOnly() || readout.querySelector('input')) return;
    const old = readout.textContent, label = `${range.getAttribute('aria-label')} in dB`;
    const field = el('input', { type: 'text', inputMode: 'decimal', className: 'mixlevelin', value: String(levelNow(range)), 'aria-label': label });
    let open = true;
    const close = () => { if (open) { open = false; field.remove(); readout.textContent = old; } };
    field.addEventListener('keydown', (e) => {
      e.stopPropagation();
      if (e.key === 'Escape') { e.preventDefault(); close(); return; }
      if (e.key !== 'Enter') return;
      e.preventDefault();
      const next = typedLevel(field.value);
      if (next === null || next < lo || next > hi) { toast(`"${field.value.trim()}" is no level from ${lo} to ${hi} dB: nothing changed.`); field.select(); return; }
      close();
      setLevel(range, next);
    });
    field.addEventListener('blur', close);
    readout.textContent = ''; readout.append(field); field.focus(); field.select();
  });
}

function faderMenu(range, { neutral, typeMin = MIN_DB, typeMax = MAX_DB, ...control }) {
  const set = (value) => setLevel(range, value);
  const type = async () => {
    const { ask } = await import('./ui.js'), field = el('input', { type: 'text', inputMode: 'decimal', value: String(levelNow(range)), 'aria-label': `${control.label} in dB` });
    if (!(await ask(control.label, `A number from ${typeMin} to ${typeMax} dB.`, [{ label: 'Cancel', value: false }, { label: 'Apply', value: true, primary: true }], [field]))) return;
    const next = typedLevel(field.value);
    if (next === null || next < typeMin || next > typeMax) {
      toast(`"${field.value.trim()}" is no level from ${typeMin} to ${typeMax} dB: nothing changed.`); return; }
    set(next);
  };
  // Shift with the right button is MIDI Learn; the rest opens the menu of the control, also from the keyboard and by a long press
  // a fader is an input: `text` keeps it from being taken for a field
  wireControlMenu(range, () => ({
    unit: 'dB', element: range.parentElement, disabled: range.disabled, value: () => levelNow(range), set, type, defaultValue: neutral, ...control,
  }), () => [], { text: true });
}

// ---- the menu of a strip, its name and which one is chosen (issue 77) ----
const NAME = /^[A-Za-z][A-Za-z0-9_-]{0,59}$/;
/** Lets the person write another name of a block in the place of the name on its strip; Enter keeps it, Esc puts the old one back, a name that cannot be used stays open with the reason. */
function renameIn(holder, block) {
  if (readOnly() || holder.querySelector('input')) return;
  const others = flat().nodes, old = holder.textContent, fed = others.length && flat().links.filter((l) => l.from === block && l.type === 'audio').length;
  const input = el('input', { type: 'text', value: block, className: 'mixrename', 'aria-label': `New name of ${block}`, title: fed > 1
    ? `${block} plays into ${fed} inputs: they all get the new name` : 'Enter keeps the name, Esc puts the old one back' });
  let done = false;
  const finish = async (keep) => {
    if (done) return;
    const next = input.value.trim();
    if (keep && next !== block) {
      const why = !NAME.test(next) ? 'A name starts with a letter and has letters, digits, - and _ (60 at most).' : others.some((n) => n.id === next) ? `There is a block ${next} already.` : null;
      if (why) { input.setAttribute('aria-invalid', 'true'); input.title = why; toast(why); return; }
      done = true;
      if (chosen === block) chosen = next;
      if (!(await edit([{ type: 'rename', block, newName: next }]))) renderMixerView(true);
      return;
    }
    done = true; holder.textContent = old;
  };
  input.onkeydown = (event) => { event.stopPropagation(); if (event.key === 'Enter') { event.preventDefault(); finish(true); } else if (event.key === 'Escape') {
    event.preventDefault(); finish(false); } };
  input.onblur = () => finish(false);
  for (const type of ['pointerdown', 'click', 'dblclick', 'contextmenu']) input.addEventListener(type, (event) => event.stopPropagation());
  holder.replaceChildren(input); input.focus(); input.select();
}
/** The colour row of a strip: the tint of its block, a picker, and the way back to the colour of its kind. */
const colourOf = (block) => {
  const now = tintOf(flat().nodes.find((n) => n.id === block)?.params);
  return { colour: { now: now ? tintColour(now) : null, own: Boolean(now),
    set: (hex) => edit(hex ? [{ type: 'setParameter', block, name: 'tint', value: tintWritten(hex) }] : [{ type: 'removeParameter', block, name: 'tint' }]) }, edits: true };
};
/** Makes an element of a strip choose it, open its menu and rename its block; items(x, y) gives the lines in the middle of the menu. */
function stripGestures(root, { key, block, nameHolder, items }) {
  root.dataset.strip = key;
  root.classList.toggle('chosen', chosen === key);
  root.tabIndex = -1;
  root.addEventListener('pointerdown', () => { chosen = key; for (const one of document.querySelectorAll('[data-strip]')) one.classList.toggle('chosen', one.dataset.strip === key); }, true);
  // the plan (mixer-strip in ThingMenus.txt) gives the order and the rows of buttons; `items(x, y)` gives the lines of the strip where it sits (x, y: where a list may open)
  wireThingMenu(root, 'mixer-strip', () => root, () => { const r = root.getBoundingClientRect(); return [
    ...(block ? [{ label: 'Rename…', hint: 'F2', edits: true, fn: () => renameIn(nameHolder, block) }, colourOf(block)] : []),
    ...items(r.left + 8, r.top + 24),
    ...(block ? [{ label: 'Open the block', fn: () => openBlock(block) }, { label: 'Go to its line in Source', fn: () => showBlockSource(block) }] : []),
  ]; }, liveMenu({ label: 'Actions of this strip' }));
  if (block) nameHolder.addEventListener('dblclick', (event) => { event.preventDefault(); event.stopPropagation(); renameIn(nameHolder, block); });
  root.renameStrip = () => block && renameIn(nameHolder, block);
}

function laneStrip(node, i, ctx) {
  const { gains, pans, graph, n } = ctx;
  const lane = laneOf(graph, node.id, i);
  const src = lane?.source;
  const name = src ? (src.title || src.id) : '';
  // a level or a pan that follows a curve shows its first value and says "curve"; a turn is heard and not written, and a recording draws over it
  const levelText = channelText(node.params, 'gain', i + 1), panText1 = channelText(node.params, 'pan', i + 1), levelTarget = {
    block: node.id, name: `gain${i + 1}` }, panTarget = { block: node.id, name: `pan${i + 1}` };
  const levelMoves = isChannelCurve(levelText), panMoves = isChannelCurve(panText1);
  // a control moves it (an expression, or a cable into gain2): nobody turns it here
  const levelSteered = channelSteered(node.params, graph.links, node.id, levelTarget.name), panSteered = channelSteered(node.params, graph.links, node.id, panTarget.name);
  // the lists stay as they are written: only the input that is turned changes its item
  const level = clampLevel(Number(heldValue(levelTarget) ?? curveValue(levelTarget) ?? Number.parseFloat(levelMoves ? firstCurveValue(levelText) : levelText)) || 0),
    place = panMoves ? firstCurveValue(panText1) : panText1;
  const levelShown = (db) => (levelSteered ? 'control' : levelMoves && curveValue(levelTarget) === null ? 'curve' : `${db} dB`);
  const readout = el('output', { textContent: levelShown(level), className: aboveScale(level) ? 'above' : '' });
  const range = el('input', {
    type: 'range', className: 'mixfader', min: String(MIN_DB), max: String(SCALE_MAX_DB), step: '0.1', value: String(faderAt(level)),
    'aria-label': `${node.id} input ${i + 1} gain${name ? ` (${name})` : ''}`,
    disabled: levelSteered, title: levelSteered ? 'A control moves this level' : 'Gain in dB (double-click: 0 dB)' });
  showLevel(range, level); levelKeys(range); if (!levelSteered && !levelMoves) levelTyping(readout, range);
  let written = level;
  // while the fader moves it is heard at once when the Fuse chain of this mixer plays; the song is written on release (change)
  range.oninput = () => { const now = showLevel(range, levelNow(range)); readout.textContent = `${now} dB`; readout.classList.toggle('above', aboveScale(now)); const live = [...gains];
    live[i] = String(now); if (!levelMoves) chainPreview(node.id, 'gains', `"${live.join(' ')}"`); knobMoved(levelTarget, now); };
  // a level that was not moved (a press on the thumb at the top of a level above the scale) is not written: it would be the same level
  range.onchange = () => { const now = levelNow(range); if (now === written || knobHeld(levelTarget, now) || curveHeld(levelTarget, now)) return; written = now; gains[i] = String(now);
    writeChannel(node, 'gain', i, gains, `${now} dB`); };
  faderMenu(range, { label: `Volume of ${name || `input ${i + 1}`}`, block: node.id, target: levelTarget, learnTarget: { block: node.id, name: `gain ${i + 1}` },
    text: () => `${levelNow(range)} dB`, neutral: 0 });
  range.ondblclick = () => { if (levelSteered) return;
    const kept = keptValue(levelTarget, `Volume of ${name || `input ${i + 1}`}`); if (kept) { toast(kept); return; }
    showLevel(range, 0); range.dispatchEvent(new Event('change')); readout.textContent = '0 dB'; readout.classList.remove('above'); };
  const panKnob = knob({ label: `${node.id} input ${i + 1} pan`, value: panNumber(place), min: -32, max: 32, step: 1, size: 34, defaultValue: 0,
    disabled: panSteered, format: (v) => (panSteered ? 'control' : panLabel(v)), block: node.id, learn: panTarget, menuLabel: `Pan of ${name || `input ${i + 1}`}`,
    onCommit: (v) => { pans[i] = panText(v); writeChannel(node, 'pan', i, pans, pans[i]); } });
  panKnob.classList.add('mixpan'); panKnob.title = panSteered ? 'A control moves this pan' : 'Pan: drag, arrow keys or wheel; double-click: centre';
  // capture: before the knob opens its typing field
  panKnob.addEventListener('dblclick', (e) => { e.stopPropagation(); const kept = keptValue(panTarget, `Pan of ${name || `input ${i + 1}`}`);
    if (kept) toast(kept); if (kept || panMoves || panSteered) return; pans[i] = 'c'; writeChannel(node, 'pan', i, pans, 'c'); }, true);
  // mute and solo are the `mutes` and `solos` of the block (one on/off per input): the same words the server and the live mix read; a solo silences every input without one, a mute wins
  const muted = ctx.mutes[i] === 'on', soloed = ctx.solos[i] === 'on', heard = !muted && (!ctx.anySolo || soloed);
  const mute = el('button', { type: 'button', className: `mixmute${muted ? ' on' : ''}`, textContent: 'M', title: muted ? 'Unmute this input' : 'Mute this input (its gain stays as it is)', 'aria-pressed': String(muted), 'aria-label': `${node.id} input ${i + 1} mute` });
  mute.onclick = () => { const next = [...ctx.mutes]; next[i] = muted ? 'off' : 'on'; writeFlags(node, 'mutes', next); };
  const solo = el('button', { type: 'button', className: `mixsolo${soloed ? ' on' : ''}`, textContent: 'S', title: soloed ? 'End the solo of this input' : 'Solo: with a solo on, only the inputs with solo on are heard', 'aria-pressed': String(soloed), 'aria-label': `${node.id} input ${i + 1} solo` });
  solo.onclick = () => { const next = [...ctx.solos]; next[i] = soloed ? 'off' : 'on'; writeFlags(node, 'solos', next); };
  const meter = makeMeter('mixchm');   // wide: one bar for the left side, one for the right
  view.chanMeters.push({ meter: meter.state, src: lane?.link.from });
  const head = el('div', { className: 'mixhead', title: src ? `${name} (${src.tpl}) feeds input ${i + 1}` : `input ${i + 1}: nothing connected` }, [
    el('span', { className: 'mixicon', textContent: src ? glyphOf(src.tpl) : '·', 'aria-hidden': 'true' }),
    el('span', { className: 'mixsrc', textContent: src ? name : '—' })]);
  const attrs = { className: `mixchan${heard ? '' : ' muted'}${src ? '' : ' empty'}`, 'data-input': String(i), 'data-source': src?.id || '' };
  const colour = src && blockColour(src.id, src.params);
  if (colour) attrs.style = `--mc:${colour}`;
  const sendable = lane && node.tpl === 'mixer' && src && src.tpl !== 'bus';
  // right click on M: this strip alone, and again to end it, where the person works that way (mixer.mute-right); else the menu of the strip
  mute.addEventListener('contextmenu', (event) => {
    if (behaviour('mixer.mute-right') !== 'solo') return;
    event.preventDefault(); event.stopPropagation();
    const alone = soloed && ctx.solos.filter((x) => x === 'on').length === 1;
    writeFlags(node, 'solos', ctx.solos.map((_, k) => (!alone && k === i ? 'on' : 'off')));
  });
  const strip = el('div', attrs, [
    head, panKnob, el('div', { className: 'mixfw' }, [faderScale(-60, 12), range, meter.root]), readout, el('div', { className: 'mixms' }, [mute, solo]),
    ...(sendable ? [sendKnobs(node, i, lane, graph)] : []), ...(lane ? [fxBox(lane, node.id, i)] : [])]);
  if (sendable || lane) panKnob.after(extraToggle(strip, `${node.id}:${i}`, src?.title || src?.id || `input ${i + 1}`));
  stripGestures(strip, { key: `${node.id}:${i}`, block: src?.id ?? null, nameHolder: head.querySelector('.mixsrc'), items: (x, y) => [
    ...(lane ? [{ label: 'Add effect', edits: true, children: effectItems((id) => songEdits([{ type: 'chain.add', mixer: node.id, lane: i, effect: id }]), x, y, strip) }] : []),
    { label: muted ? 'Unmute' : 'Mute', edits: true, fn: () => mute.onclick() }, { label: soloed ? 'End solo' : 'Solo', edits: true, fn: () => solo.onclick() },
    { label: 'Fader back to 0 dB', edits: true, disabled: level === 0, reason: level === 0 ? 'It is at 0 dB already' : '', fn: () => range.ondblclick() },
  ] });
  return strip;
}

// The effects between the last mixer and the master (issue 34): the line of effects that ends in the master. The limiter that somebody adds stands right in front of it.
function masterChain(graph, master) {
  const into = (id) => graph.links.find((l) => l.to === id && l.type === 'audio' && !l.disabled && l.inName !== 'key'), effects = [], seen = new Set();
  let link = into(master.id);
  for (;;) {
    const node = link && graph.nodes.find((n) => n.id === link.from);
    if (!node || seen.has(node.id) || !fitsStrip(S.tpl[node.tpl]) || graph.links.filter((l) => l.from === node.id && !l.disabled).length > 1) return { from: node?.id ?? null, effects };
    seen.add(node.id); effects.unshift(node); link = into(node.id);
  }
}
function masterFx(master, graph) {
  const { from, effects } = masterChain(graph, master), last = effects.at(-1)?.id ?? from, off = readOnly(), names = effects.map((fx) => fx.id);
  const box = el('div', { className: 'mixfx mixmasterfx', role: 'group', 'aria-label': `${master.id} effects` });
  const button = (textContent, label, title, onclick, more) => el('button', { type: 'button', textContent, 'aria-label': label, title, onclick, disabled: off, ...more });
  effects.forEach((fx, k) => {
    const isOff = String(fx.params.enabled ?? 'on').replace(/"/g, '') === 'off', move = (by) => songEdits([{ type: 'line.move-effect', chain: [from, ...names].filter(Boolean), block: fx.id, by }]);
    const chip = el('div', { className: `mixfxchip${isOff ? ' off' : ''}`, 'data-fx': fx.id }, [
      el('div', { className: 'mixfxrow' }, [
        ...(hasEnabled(fx.tpl) ? [button('', `${fx.id} ${isOff ? 'switch on' : 'bypass'}`, isOff ? 'Bypassed: click to switch the effect on'
          : 'On: click to bypass it (enabled off)', () => songEdits([{ type: 'chain.enable', block: fx.id, on: isOff }]),
          { className: `mixfxbyp${isOff ? '' : ' on'}`, 'aria-pressed': String(!isOff), 'data-focus-name': `bypass ${fx.id}` })] : []),
        el('button', { type: 'button', className: 'mixfxname', textContent: fx.title || fx.id, title: `${fx.tpl}: open its controls`, onclick: () => openBlockEditor(fx.id) })]),
      el('span', { className: 'mixfxtools' }, [button('‹', `${fx.id} earlier`, 'Move earlier in the chain', () => move(-1), { disabled: off || k === 0 }),
        button('›', `${fx.id} later`, 'Move later in the chain', () => move(1), { disabled: off || k === effects.length - 1 }),
        button('×', `${fx.id} remove`, 'Remove this effect from the chain', () => songEdits([{ type: 'line.remove-effect', block: fx.id }]))])]);
    wireEffectMenu(chip, fx, { off: isOff, first: k === 0, last: k === effects.length - 1, toggle: () => songEdits([{ type: 'chain.enable', block: fx.id, on: isOff }]), move,
      remove: () => songEdits([{ type: 'line.remove-effect', block: fx.id }]) });
    box.append(chip);
  });
  const add = button('+', `${master.id} add effect`, last ? 'Add an effect on the whole song, right in front of the master' : 'Nothing plays into the master yet', (event) => {
    event.stopPropagation();
    const r = add.getBoundingClientRect();
    showMenu(r.left, r.bottom, effectItems((id) => songEdits([{ type: 'chain.append', block: last, effect: id }]), r.right + 4, r.top, add));
  }, { className: 'mixfxadd', disabled: off || !last });
  box.append(add);
  return box;
}

// ---- a mixer with many inputs (web/lib/many-lines.mjs): one closed strip for each group, and one for every 16 inputs without a group ----

const foldsOf = new Map();   // mixer id -> which of its groups are open, and the sources it had
const groupTitle = (block) => { const g = Object.values(S.groups || {}).find((x) => x.members.includes(block)); return g ? g.title || g.id : null; };

function laneStrips(node, count, ctx) {
  const own = foldsOf.get(node.id) ?? { state: new FoldState(), known: new Set() };
  foldsOf.set(node.id, own);
  const sources = Array.from({ length: count }, (_, i) => laneOf(ctx.graph, node.id, i)?.source?.id ?? null);
  const kept = (i) => ctx.solos[i] === 'on' || chosen === `${node.id}:${i}`;
  own.state.folds = view.folds;
  const added = sources.filter((s) => s && !own.known.has(s)), fresh = own.known.size === 0 || added.length === sources.filter(Boolean).length;
  own.known = new Set(sources.filter(Boolean));
  if (many.choice === 'sounding' && many.sounding) return sources.flatMap((s, i) => (kept(i) || many.sounding.has(s) ? [laneStrip(node, i, ctx)] : []));
  if (!view.folds) return sources.map((_, i) => laneStrip(node, i, ctx));
  return partsOf(sources.map((s, i) => ({ group: s ? groupTitle(s) : null, number: i + 1 }))).flatMap((part) => {
    if (!fresh && part.lines.some((i) => added.includes(sources[i]))) own.state.set(part.title, true);   // a new sound opens its group
    const open = own.state.isOpen(part.title);
    return [foldStrip(node, part, open, sources, ctx, own.state), ...part.lines.filter((i) => shows(true, open, kept(i))).map((i) => laneStrip(node, i, ctx))];
  });
}

function foldStrip(node, part, open, sources, ctx, state) {
  const inputs = `${part.lines.length} input${part.lines.length === 1 ? '' : 's'}`;
  const toggle = el('button', { type: 'button', className: 'mixfold', textContent: `${open ? '▾' : '▸'} ${part.title}`, title: part.title, 'aria-expanded': String(open), 'aria-label': `${node.id} ${part.title}, ${inputs}: ${open ? 'close' : 'open'}`,
    onclick: () => { state.set(part.title, !open); renderMixerView(true); } });
  toggle.dataset.focusName = `fold ${node.id} ${part.title}`;
  const flag = (name, label, list, cls) => {
    const on = part.lines.every((i) => list[i] === 'on');
    const b = el('button', { type: 'button', className: `${cls}${on ? ' on' : ''}`, textContent: label, title: name === 'mutes' ? 'Mute all inputs of the group' : 'Solo all inputs of the group',
      disabled: readOnly(), 'aria-pressed': String(on), 'aria-label': `${node.id} ${part.title} ${name === 'mutes' ? 'mute' : 'solo'} all` });
    b.onclick = () => writeFlags(node, name, list.map((x, i) => (part.lines.includes(i) ? (on ? 'off' : 'on') : x)));   // one write, so one step of Undo
    return b;
  };
  const meter = makeMeter('mixchm');
  view.foldMeters.push({ meter: meter.state, sources: part.lines.map((i) => sources[i]).filter(Boolean) });
  return el('div', { className: `mixchan mixfoldstrip${open ? ' open' : ''}`, role: 'group', 'aria-label': `${part.title}, ${inputs}` }, [
    toggle, el('span', { className: 'note', textContent: inputs }), el('div', { className: 'mixfw' }, [meter.root]),
    el('div', { className: 'mixms' }, [flag('mutes', 'M', ctx.mutes, 'mixmute'), flag('solos', 'S', ctx.solos, 'mixsolo')])]);
}

/** A phone has no height for a fader and the sends and effects under it: this button shows one or the other (hidden elsewhere by CSS). */
function extraToggle(strip, key, name) {
  const button = el('button', { type: 'button', className: 'mixextra', textContent: 'FX', title: 'Sends and effects, in place of the fader',
    'aria-label': `${name}: sends and effects`, 'data-focus-name': `extra ${key}` });
  const paint = () => { strip.classList.toggle('extra', extraOpen.has(key)); button.setAttribute('aria-pressed', String(extraOpen.has(key))); };
  button.onclick = () => { if (!extraOpen.delete(key)) extraOpen.add(key); paint(); };
  paint();
  return button;
}

function stripFor(node, graph) {
  const links = graph.links;
  const out = links.find((l) => l.from === node.id);
  const strip = el('div', { className: `mixstrip mixstrip-${node.tpl}`, 'data-block': node.id }, [
    el('strong', { className: 'mixname', textContent: node.title || node.id }),
    el('span', { className: 'note', textContent: out ? `${node.tpl} → ${out.to}` : node.tpl })]);
  setBlockColour(strip, blockColour(node.id, node.params));
  if (node.tpl === 'mixer' || node.tpl === 'bus') {
    const n = laneCount(node);
    const ctx = { gains: fill(parts(node.params.gains, '0 0 0 0'), n, '0'), pans: fill(parts(node.params.pan, 'c c c c'), n, 'c'), graph, n, mutes: fill(parts(node.params.mutes, 'off'), n, 'off').map((x) => x.toLowerCase()), solos: fill(parts(node.params.solos, 'off'), n, 'off').map((x) => x.toLowerCase()) };
    ctx.anySolo = ctx.solos.includes('on');
    const faders = el('div', { className: 'mixfaders' });
    // trailing inputs with nothing connected (and no mute or solo) are not drawn: a small toggle shows them
    let shown = n;
    while (shown > 1 && !laneOf(graph, node.id, shown - 1) && ctx.mutes[shown - 1] !== 'on' && ctx.solos[shown - 1] !== 'on') shown--;
    const hidden = n - shown, open = showEmpty.has(node.id);
    faders.append(...laneStrips(node, open ? n : shown, ctx));
    const empties = hidden === 0 ? null : el('button', { type: 'button', className: 'mixempties',
        textContent: open ? '- hide empty' : `+ ${hidden} empty input${hidden === 1 ? '' : 's'}`,
        'aria-expanded': String(open), 'data-focus-name': `empty inputs ${node.id}`,
        'aria-label': `${node.id} ${open ? 'hide' : 'show'} ${hidden} empty inputs`,
        title: open ? 'Hide the empty inputs at the end' : 'Show the inputs at the end that have nothing connected' });
    if (empties) empties.onclick = () => { if (open) showEmpty.delete(node.id); else showEmpty.add(node.id); renderMixerView(true); };
    const clear = el('button', { type: 'button', className: 'mixclear', textContent: 'Clear solo', disabled: !ctx.anySolo, title: 'End every solo of this mixer', 'aria-label': `${node.id} clear solos` });
    clear.onclick = () => writeFlags(node, 'solos', ctx.solos.map(() => 'off'));
    const live = chainActive() && chainState().target === node.id;
    const liveButton = (el('button', { type: 'button', className: `mixlive${live ? ' on' : ''}`, textContent: live ? '■ Stop live' : '▶ Hear live', 'aria-pressed': String(live), 'aria-label': `Hear ${node.id} live`,
      title: live ? 'Stop the live mix' : 'Loop the built sounds of the inputs through this mixer in the browser: faders, pans, mutes and solos are heard while you move them (approximate, the build is the truth)',
      onclick: () => (live ? stopChain() : startChain(node.id)) }));
    strip.append(el('div', { className: 'mixtools' }, [clear, liveButton, ...busFlags(node), ...(empties ? [empties] : [])]), faders);
  } else {
    // bus, volume and master: its own fader (the gain of the block, written into the song like the inputs) and a meter of what the block gives
    // a master block has no gain: its level is the ceiling of its limiter (-12..0 dB, the default is -1); the other strips have a gain
    const isMaster = node.tpl === 'master', pname = isMaster ? 'limiter' : 'gain', lo = isMaster ? -12 : -60, hi = isMaster ? 0 : 12;
    const parsed = Number.parseFloat(String(node.params[pname] ?? (isMaster ? '-1' : '0')).replace(/"/g, '')) || 0, gain = isMaster ? parsed : clampLevel(parsed);
    const readout = el('output', { textContent: `${gain} dB`, className: aboveScale(gain) ? 'above' : '' });
    const range = el('input', {
      type: 'range', className: 'mixfader mixstripfader', min: String(lo), max: String(hi), step: '0.1',
      value: String(faderAt(gain)), 'aria-label': isMaster ? `${node.id} limiter ceiling` : `${node.id} gain`,
      title: isMaster ? 'Level of the master: the ceiling of its limiter in dB (double-click: -1 dB)' : 'Gain in dB (double-click: 0 dB)' });
    const learn = isMaster ? null : { block: node.id, name: pname };
    showLevel(range, gain); levelKeys(range); levelTyping(readout, range, lo, isMaster ? hi : MAX_DB);
    let written = gain;
    range.oninput = () => { const now = showLevel(range, levelNow(range)); readout.textContent = `${now} dB`; readout.classList.toggle('above', aboveScale(now));
      if (learn) { chainPreview(node.id, pname, String(now)); knobMoved(learn, now); } };
    // a level that was not moved (a press on the thumb at the top of a level above the scale) is not written
    range.onchange = () => { const now = levelNow(range); if (now === written || (learn && (knobHeld(learn, now) || curveHeld(learn, now)))) return; written = now;
      edit([{ type: 'setParameter', block: node.id, name: pname, value: isMaster ? `"${now} dB"` : String(now) }]); };
    faderMenu(range, { label: isMaster ? `Level of ${node.title || node.id}` : `Volume of ${node.title || node.id}`, block: node.id,
      target: { block: node.id, name: pname }, text: () => `${levelNow(range)} dB`, neutral: isMaster ? -1 : 0, typeMin: lo, typeMax: isMaster ? hi : MAX_DB });
    range.ondblclick = () => {
      const kept = keptValue({ block: node.id, name: pname }, `Volume of ${node.title || node.id}`); if (kept) { toast(kept); return; }
      showLevel(range, isMaster ? -1 : 0); range.dispatchEvent(new Event('change')); readout.textContent = `${range.value} dB`; readout.classList.remove('above'); };
    const meter = makeMeter('mixchm mixstripm');
    const entry = { meter: meter.state, id: node.id, master: node.tpl === 'master' };
    view.stripMeters.push(entry);
    const body = el('div', { className: 'mixmasterbody' }, [el('div', { className: 'mixchan mixsingle' }, [el('div', { className: 'mixfw' }, [faderScale(lo, hi), range, meter.root]), readout])]);
    strip.append(body);
    if (isMaster) {
      const target = Number.parseFloat(String(node.params.target ?? '-14 LUFS').replace(/"/g, ''));
      const val = (cls, label) => { const o = el('output', { className: cls, textContent: '—' }); return [o, el('span', { textContent: label })]; };
      const [sOut, sLab] = val('mixlufs-s', 'short-term'), [iOut, iLab] = val('mixlufs-i', 'integrated'), [pOut, pLab] = val('mixpeakval', 'peak');
      const reset = el('button', { type: 'button', className: 'mixlufs-reset', textContent: 'Reset', title: 'Start the integrated loudness and the peak over', 'aria-label': 'Reset loudness and peak', onclick: () => { resetPlayerLoudness(); meter.root.click(); } });
      entry.lufs = { s: sOut, i: iOut, p: pOut, target: Number.isFinite(target) ? target : null };
      body.append(el('div', { className: 'mixlufs', role: 'group', 'aria-label': 'Loudness of the master' }, [el('div', {}, [sOut, sLab]), el('div', {}, [iOut, iLab]), el('div', {}, [pOut, pLab]), ...(entry.lufs.target === null ? [] : [el('span', { className: 'note', textContent: `target ${entry.lufs.target} LUFS` })]), reset]));
    }
    if (isMaster) body.append(masterFx(node, graph));
    const open = el('button', { type: 'button', textContent: 'Controls', title: 'Open the advanced controls of this block' });
    open.onclick = () => import('./canvas.js').then((m) => m.openAdvancedFor(node));
    strip.append(open);
  }
  stripGestures(strip, { key: node.id, block: node.id, nameHolder: strip.querySelector('.mixname'), items: () => [] });
  return strip;
}

// a bus has its own mute and solo (the `mute` and `solo` of the block, written into the song): M and S on its strip
function busFlags(node) {
  if (node.tpl !== 'bus') return [];
  const flag = (name, label, onTip, offTip) => {
    const on = String(node.params[name] ?? 'off').replace(/"/g, '') === 'on';
    const b = el('button', {
      type: 'button', className: `mix${name}${on ? ' on' : ''} mixbusflag`, textContent: label, title: on ? onTip : offTip,
      'aria-pressed': String(on), 'aria-label': `${node.id} bus ${name}`,
    });
    b.onclick = () => edit([{ type: 'setParameter', block: node.id, name, value: on ? 'off' : 'on' }]);
    return b;
  };
  return [
    flag('mute', 'M', 'Unmute this bus', 'Mute this bus (its output stays connected)'),
    flag('solo', 'S', 'End the solo of this bus', 'Solo this bus: every other bus of the song is muted'),
  ];
}

/** The level of the song that is playing (the player reads it from the output): two bars that follow it. */
function outputMeter() {
  const left = el('i', { className: 'mixbar' }), right = el('i', { className: 'mixbar' });
  view.bars = { left, right };
  return el('div', { className: 'mixstrip mixmeter' }, [el('strong', { className: 'mixname', textContent: 'Output' }), el('span', { className: 'note', textContent: 'what you hear' }), el('div', { className: 'mixmeterbody' }, [el('div', { className: 'mixscale', 'aria-hidden': 'true' }, ['0', '-12', '-24', '-36', '-60'].map((t) => el('span', { textContent: t }))), el('div', { className: 'mixbars', role: 'img', 'aria-label': 'Level of the song that is playing' }, [left, right])])]);
}

function animate() {
  cancelAnimationFrame(frame);
  const tick = () => {
    const on = [...views].filter((v) => v.bars && v.shown());
    if (!on.length) return;
    const now = performance.now();
    const state = playerState();
    const out = state.playing ? outputLevels() : { left: 0, right: 0 };   // the shared output: what is audible, whichever player makes it (take, loop, Hear it)
    const set = (bar, level) => { bar.style.height = `${Math.round((dbOf(level) + 60) / 60 * 100)}%`; };
    const left = out.left, right = out.right;
    for (const v of on) { set(v.bars.left, left); set(v.bars.right, right); }
    const levels = state.playing ? blockLevels() : null;
    for (const m of on.flatMap((v) => v.chanMeters)) {
      const own = chainActive() && m.src ? chainLevels(m.src) : null;   // the Fuse chain taps every input itself, left and right
      if (own) { paintMeter(m.meter, own.left, own.right, now); continue; }
      const level = levels && m.src ? levels.get(m.src) || 0 : 0;
      paintMeter(m.meter, level, level, now);
    }
    for (const m of on.flatMap((v) => v.foldMeters)) {   // a closed group shows its loudest input
      let left = 0, right = 0;
      for (const src of m.sources) {
        const own = chainActive() ? chainLevels(src) : null, level = levels?.get(src) || 0;
        left = Math.max(left, own ? own.left : level); right = Math.max(right, own ? own.right : level);
      }
      paintMeter(m.meter, left, right, now);
    }
    for (const m of on.flatMap((v) => v.stripMeters)) {
      if (m.master) {
        paintMeter(m.meter, left, right, now, state.playing ? [state.leftPeak || 0, state.rightPeak || 0] : null);
        if (m.lufs) {
          const ld = state.playing ? playerLoudness() : (chainActive() ? chainLoudness(m.id) : null);
          const fmt = (x) => (Number.isFinite(x) ? x.toFixed(1) : '—');
          m.lufs.s.textContent = fmt(ld?.shortTerm); m.lufs.i.textContent = fmt(ld?.integrated);
          m.lufs.p.textContent = fmt(Math.max(...m.meter.hold) > -60 ? Math.max(...m.meter.hold) : NaN);
          const over = m.lufs.target !== null && Number.isFinite(ld?.shortTerm) ? ld.shortTerm - m.lufs.target : 0;
          m.lufs.s.classList.toggle('hot', over > 1); m.lufs.s.classList.toggle('ok', Number.isFinite(ld?.shortTerm) && Math.abs(over) <= 1);
        }
      }
      else { const live = chainActive() ? chainLevels(m.id) : null; if (live) paintMeter(m.meter, live.left, live.right, now); else { const own = levels?.get(m.id) || 0; paintMeter(m.meter, own, own, now); } }
    }
    frame = requestAnimationFrame(tick);
  };
  frame = requestAnimationFrame(tick);
}

/** Draws every mixer that is on the screen again. */
export function renderMixerView(force = false) { for (const one of views) if (one.shown()) renderView(one, force); }

function renderView(one, force) {
  const box = one.host;
  if (!force && box.querySelector('input:focus, select:focus')) return;   // never redraw under a fader that is being used
  view = one; one.chanMeters = []; one.stripMeters = []; one.foldMeters = [];
  const giveBack = keepFocus(box);   // a knob, fader or button that is used with the keys keeps them
  const keepLeft = box.querySelector('.mixview')?.scrollLeft || 0;   // a redraw must not throw the row back to the start
  const graph = flat();
  // the strips follow the song; the master comes last, next to the meter of the output
  const all = [...graph.nodes.filter((n) => STRIP_TYPES.includes(n.tpl) && n.tpl !== 'master'), ...graph.nodes.filter((n) => n.tpl === 'master')];
  let scope = scopeGet();
  if (!all.some((n) => n.id === scope)) scope = '';
  const nodes = scope ? all.filter((n) => n.id === scope) : all;
  one.folds = foldsAt(many.choice, graph.links.filter((l) => nodes.some((n) => n.id === l.to && (n.tpl === 'mixer' || n.tpl === 'bus'))).length, many.from);
  const picker = el('select', { className: 'mixscope', 'aria-label': 'Which mixer to show', title: 'All mixers, or one mixer block with its inputs and output' }, [el('option', { value: '', textContent: 'All mixers' }), ...all.filter((n) => n.tpl !== 'master').map((n) => el('option', { value: n.id, textContent: n.title || n.id, selected: n.id === scope }))]);
  picker.onchange = () => { scopeSet(picker.value); renderMixerView(true); };
  box.replaceChildren(...(all.length > 1 ? [el('div', { className: 'mixscopebar' }, [picker])] : []), el('div', { className: 'mixview' }, [
    ...nodes.map((n) => stripFor(n, graph)),
    ...(nodes.length ? [] : [el('p', { className: 'note', textContent: 'This song has no mixer, bus or master block yet.' })]),
    outputMeter(),
  ]));
  const row = box.querySelector('.mixview');
  if (row && keepLeft) row.scrollLeft = keepLeft;
  giveBack();
  animate();
  if (!phoneFrame()) requestAnimationFrame(() => levelFaders(box));
}

/** The faders of one card are equally long: the effects and sends under them take the same room on every strip, as much as the fullest one needs. */
function levelFaders(box) {
  for (const card of box.querySelectorAll('.mixfaders')) {
    for (const part of ['.mixsends', '.mixfx']) {
      const all = [...card.querySelectorAll(`:scope>.mixchan>${part}`)], high = Math.max(0, ...all.map((e) => e.offsetHeight));
      for (const e of all) e.style.minHeight = `${high}px`;
    }
  }
}

/**
 * Draws the mixer in a container of the page: { update(): draws it again, dispose(): takes it out }. The workspace gives it a place (CONTRACTS.md, Shared surfaces).
 * @param {HTMLElement} host
 */
export function mountMixer(host) {
  const one = { host, shown: () => host.isConnected && host.offsetParent !== null, bars: null, stripMeters: [], chanMeters: [], foldMeters: [] };
  views.add(one);
  host.classList.add('mix-host');
  renderView(one, true);
  return { update: () => renderView(one, true), dispose: () => { views.delete(one); host.classList.remove('mix-host'); host.replaceChildren(); } };
}

/** Shows the strip of a mixer, a bus or the master and chooses it. */
export function showStrip(block) {
  chosen = block;
  renderMixerView(true);
  document.querySelector(`[data-strip="${CSS.escape(block)}"]`)?.scrollIntoView({ block: 'nearest', inline: 'center' });
}

export function initMixerView() {
  const tab = document.querySelector('#b-mixer');
  if (tab) {
    const own = { host: tab, shown: () => tab.classList.contains('on'), bars: null, stripMeters: [], chanMeters: [], foldMeters: [] };
    views.add(own);
    // this click comes before the one that shows the tab, so the view is drawn whether it shows yet or not
    document.querySelector('#btabs button[data-t="mixer"]')?.addEventListener('click', () => renderView(own, true));
  }
  subscribe(() => renderMixerView());
  onMany(() => renderMixerView());
  onChain(() => renderMixerView(true));   // the Hear live button and the meters follow the chain
  // F2 renames the strip that was used last, while the mixer has the focus or the last click was in it
  let inside = false;
  document.addEventListener('pointerdown', (event) => { inside = Boolean(event.target.closest?.('#b-mixer, .mix-host')); }, true);
  document.addEventListener('keydown', (event) => {
    if (event.key !== 'F2' || event.defaultPrevented || !chosen || !(inside || event.target.closest?.('#b-mixer, .mix-host'))) return;
    const strip = [...views].filter((v) => v.shown()).map((v) => v.host.querySelector(`[data-strip="${CSS.escape(chosen)}"]`)).find(Boolean);
    if (strip?.renameStrip) { event.preventDefault(); event.stopPropagation(); strip.renameStrip(); }
  }, true);
}
