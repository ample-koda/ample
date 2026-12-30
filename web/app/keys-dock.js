// The keyboard dock: a touch keyboard, a pitch wheel and a MIDI-in switch that float over the page. It has three sizes (like Koda): a small pill, the keyboard, and a maximized layout with more octaves, the
// scale lock, the knobs of what is played, and the tabs with the MIDI devices, pads, mappings and monitor.
// It plays the window that was used last (the Jam, the Delay Llama window: see keys-router.js) and,
// without one, the block
// that is selected. The record button makes a quick take of its own (keys-take.js) that can be saved as a new MIDI clip. Notes from the keyboard and from a MIDI input (a keyboard or a virtual cable) take
// the same road. A window that is open as a modal dialog makes the rest of the page inert, so the dock moves into it while it is open. @ample:virtual-keyboard
import { ask, el, showMenu, toast } from './ui.js';
import { edit, notify, notifySelection, select, subscribe, subscribeSelection, undo } from './store.js';
import { createBendStrip, createVirtualKeyboard } from './virtual-keyboard.js';
import { midiActive, midiAgain, midiCan, midiNames, onMidiNote, onMidiState, restoreMidi, toggleMidi } from './midi-hub.js';
import { whyNot } from '../lib/caps.mjs';
import { deviceLabel } from '../lib/midi-devices.mjs';
import { keysTarget, player, songInstruments } from './keys-play.js';
import { finishedTake, keepPlan, keepWords, previewKnobs, previewRows, saveTakeAsClip, TAKE_PPQ, takeRows } from './keys-take.js';
import { NOT_IN_SONG, onTakeEnd, recorder as take, takes, takeSettings } from './keys-takes.js';
import { createTakeReview } from './jam-take-review.js';
import { contentWords, curveWords, knobBars } from '../lib/take-knobs.mjs';
import { whenLoose } from './knob-tape.js';
import { tweakLlama } from './llama-live.js';
import { activeReceiver, onReceivers } from './keys-router.js';
import { knob } from './studio/knob.js';
import { ROOTS, SCALES, scaleSet } from '../lib/virtual-keys.mjs';
import { ownSound, OWN_PACK } from './keys-sound.js';
import { setOwnSound } from './display.js';
import { setCountIn, setRecording, setTakeReview } from './midi-commands.js';
import { drums } from './keys-drums.js';
import { EFFECT_CHOICES, keysEffects } from './keys-chain.js';
import { keysTabs } from './keys-tabs.js';
import { mappings } from './midi-learn.js';
import { UNDO_MS, inlineMessage } from './controls/inline-message.js';
import { unitField } from './controls/unit-field.js';
import { COUNT_INS } from '../lib/metronome.mjs';
import { takeConnect } from '../lib/live-take.mjs';
import { clickOfTake, onClick, setClick } from './song-click.js';
import { behaviour, onBehaviour, setBehaviour } from './workflow.js';
import { audioLatencyInfo } from './live-play.js';
import { DRUM_CHANNEL } from '../lib/midi-input.mjs';
import { barBeats } from '../lib/meter.mjs';
import { attachGmPicker } from './gm-picker.js';
import { openProjectFilePicker } from './filepicker.js';
import { gmProgramName } from '../lib/gm-programs.mjs';

const STORE = 'ample.keys.dock';
const SIZES = { min: { octaves: 2 }, normal: { octaves: 2 }, max: { octaves: 4 } };
const MIN_WIDTH = 412, MIN_KEYS = 80, MAX_KEYS = 300;   // below this the buttons of the head would not fit (on a narrow screen: the width of the screen)
const minWidth = () => Math.min(MIN_WIDTH, window.innerWidth - 8);
const SNAPS = [['1/4', 1], ['1/8', 0.5], ['1/16', 0.25], ['1/32', 0.125], ['Off', 0]];
const LOOPS = [[0, 'Off'], [1, '1 bar'], [2, '2 bars'], [4, '4 bars'], [8, '8 bars'], [16, '16 bars']];
const KEEP_WRITES = [['With its sound', 'auto'], ['Ask', 'ask'], ['Clip only', 'off']];
const PLAN_MS = 120;   // the bars are dragged: the plan is asked when they rest
const PRESSURES = [['Volume', 'volume'], ['Filter', 'filter'], ['Pitch', 'pitch'], ['Roll', 'roll'], ['None', 'none']];   // as the settings of the native Studio
let dock = null;

const remember = (patch) => { try { localStorage.setItem(STORE, JSON.stringify({ ...recall(), ...patch })); } catch { /* storage can be blocked */ } };
const recall = () => { try { return JSON.parse(localStorage.getItem(STORE) || '{}'); } catch { return {}; } };

/** The bars of the count-in that were chosen. */
const countInOf = (saved) => (COUNT_INS.some(([bars]) => bars === saved.countIn) ? saved.countIn : 0);
const countIns = new Set();
/** Runs listener when the count-in changes; gives back what ends it. */
export function onCountIn(listener) { countIns.add(listener); return () => countIns.delete(listener); }
/** Chooses the bars that are counted before a take; it is kept. */
export function setCountInBars(bars) { takeSettings.countIn = bars; remember({ countIn: bars }); for (const listener of [...countIns]) listener(); }
takeSettings.knobMoves = recall().knobMoves !== false;
/** Whether knobs that are turned during a take become curves; the dock and the Play menu switch it. */
export const knobMovesOn = () => takeSettings.knobMoves;
export function setKnobMoves(on) { takeSettings.knobMoves = on; remember({ knobMoves: on }); for (const listener of [...knobListeners]) listener(); }
const knobListeners = new Set();
/** Says it when "Record knob moves" is switched, wherever that was. Gives back what ends it. */
export function onKnobMoves(listener) { knobListeners.add(listener); return () => knobListeners.delete(listener); }
takeSettings.countIn = countInOf(recall());   // also before the dock opens

/** The knobs of what is played: the voice of a Delay Llama (live, and written into the song when let go). */
function llamaKnobs(node) {
  if (!node) return [];
  const read = (name, fallback) => { const v = Number.parseFloat(String(node.params?.[name] ?? '').replace(/[^\d.-]/g, '')); return Number.isFinite(v) ? v : fallback; };
  const make = (name, label, fallback, min, max, unit, write) => ({
    label, value: read(name, fallback), min, max, unit, size: 54, step: 1,
    onPreview: (next) => tweakLlama(node.id, { [name]: write(Math.round(next)) }),
    onCommit: (next) => { tweakLlama(node.id, { [name]: write(Math.round(next)) }); edit([{ type: 'setParameter', block: node.id, name, value: write(Math.round(next)) }]).catch(() => {}); },
  });
  return [
    make('voice', 'Voice', 50, 0, 100, '%', (v) => String(v)), make('glide', 'Glide', 60, 0, 600, 'ms', (v) => `${v} ms`), make('vibrato', 'Vibrato', 30, 0, 100, '%', (v) => `${v}%`),
    make('breath', 'Breath', 50, 0, 100, '%', (v) => `${v}%`), make('echo', 'Echo', 0, 0, 100, '%', (v) => `${v}%`), make('gain', 'Level', -6, -36, 6, 'dB', (v) => `${v} dB`),
  ];
}

const choice = (label, title, options, value, onchange) => {
  const select = el('select', { className: 'vkb-mode', title, 'aria-label': label }, options.map(([text, v]) => el('option', { value: String(v), textContent: text, selected: String(v) === String(value) })));
  select.onchange = () => onchange(select.value);
  return el('label', { className: 'keys-choice' }, [el('span', { textContent: label }), select]);
};

const checkbox = (label, title, checked, onchange) => {
  const box = el('input', { type: 'checkbox', checked, 'aria-label': label });
  box.onchange = () => onchange(box.checked);
  return el('label', { className: 'keys-choice', title }, [el('span', { textContent: label }), box]);
};

/** A percentage or a bar from the choices of before, held to its range. */
const percent = (value, most, without) => (Number.isFinite(value) ? Math.max(0, Math.min(most, Math.round(value))) : without);

function build() {
  const saved = recall();
  const isGrid = SNAPS.some(([, beats]) => String(beats) === String(saved.snap));
  const state = {
    size: ['min', 'normal', 'max'].includes(saved.size) ? saved.size : 'normal', root: Number(saved.root) || 0, scale: saved.scale || 'off', lock: Boolean(saved.lock),
    snap: isGrid ? String(saved.snap) : '0', click: clickOfTake(saved.click),
    countIn: countInOf(saved), strength: percent(saved.strength, 100, 100), swing: percent(saved.swing, 60, 0),
    playSong: saved.playSong === true, loopBars: LOOPS.some(([bars]) => bars === saved.loopBars) ? saved.loopBars : 0,
    punchIn: percent(saved.punchIn, 9999, 0), punchOut: percent(saved.punchOut, 9999, 0),
    replace: saved.replace === true, atOnce: saved.atOnce === true, connect: behaviour('take.connect'), chosen: null, lap: null,
  };
  if (state.punchOut && state.punchOut <= Math.max(1, state.punchIn)) state.punchOut = 0;
  player.settings.bendRange = Number(saved.bendRange) || 2;
  player.settings.plays = saved.plays === 'own' ? 'own' : 'auto';
  let lastTaken = 0;
  const label = el('output', { className: 'keys-target', 'aria-live': 'polite' });
  let keyboard = null;   // (the keyboard reports its keys while it is being made, before the name is set)
  keyboard = createVirtualKeyboard({ onNoteOn: (pitch, velocity) => player.on(pitch, velocity), onNoteOff: (pitch) => player.off(pitch), onTakenOver: ({ fingers }) => { const now = Date.now(); if (now - lastTaken > 4000) { lastTaken = now; toast(`The system took over a touch (${fingers} finger${fingers === 1 ? '' : 's'} were down). Windows gestures and edge swipes do that; the keys let go so nothing hangs.`); } }, onRange: ({ first, last }) => { if (keyboard?.custom) remember({ range: { first, last } }); else if (keyboard && saved.range) remember({ range: null }); const to = Math.min(last, first + 36); if (player.usesOwnSound()) ownSound.warm(first, to); else player.warm(first, to); }, octave: 3, octaves: SIZES[state.size].octaves, compact: true });
  if (saved.range && Number.isFinite(saved.range.first) && Number.isFinite(saved.range.last)) keyboard.setRange(saved.range.first, saved.range.last, true);   // the keys that were chosen with the scrollbar
  const bend = createBendStrip({ onBend: (value) => player.bend(value) });
  // the pitch wheel sits beside the keys
  const keysEl = keyboard.element.querySelector('.vkb-keys'), row = el('div', { className: 'vkb-row' });
  keysEl.replaceWith(row); row.append(bend.element, keysEl);
  const quietNow = () => { keyboard.releaseAll(); player.allOff(); };
  const allOff = el('button', { type: 'button', className: 'vkb-btn', textContent: 'All notes off', title: 'Ends every note of the keys and pads', onclick: quietNow });
  keyboard.element.querySelector('.vkb-bar').append(allOff);

  const noMidi = midiCan() ? [] : [
    el('button', { type: 'button', className: 'vkb-btn', textContent: 'No MIDI', disabled: true, title: whyNot('midi') }),
  ];
  const midi = midiCan() ? el('button', { type: 'button', className: 'vkb-btn keys-midi', textContent: 'MIDI in',
    title: 'Play with a MIDI keyboard or a virtual MIDI cable', 'aria-pressed': 'false' }) : null;
  const pill = el('button', { type: 'button', className: 'keys-pill', title: 'Open the keyboard', 'aria-label': 'Open the keyboard' }, [el('span', { textContent: '🎹' }), el('span', { className: 'keys-pill-label' }), el('i', { className: 'keys-pill-midi', title: 'MIDI in is on' })]);
  const shrink = el('button', { type: 'button', className: 'vkb-btn', textContent: '–', title: 'Minimize the keyboard', 'aria-label': 'Minimize the keyboard' });
  const grow = el('button', { type: 'button', className: 'vkb-btn', textContent: '⤢',
    title: 'Bigger keyboard, with the MIDI devices, the pads and the mappings', 'aria-label': 'Maximize the keyboard' });
  const close = el('button', { type: 'button', className: 'vkb-btn', textContent: '×', title: 'Close the keyboard', 'aria-label': 'Close the keyboard' });
  const sound = el('button', { type: 'button', className: 'vkb-btn keys-sound', textContent: '♪ Instrument',
    title: 'What the keys play: an instrument of the song, or the own sound of the keyboard', 'aria-expanded': 'false' });
  const record = el('button', { type: 'button', className: 'vkb-btn keys-record',
    title: 'Records a take: the first note is beat one, a second press ends it. '
      + 'While the song plays, the take gets its place in the song and ends when the song stops. With the Jam open it records into the Jam.',
    'aria-label': 'Record', 'aria-pressed': 'false' });
  const capture = el('button', { type: 'button', className: 'vkb-btn keys-capture', textContent: 'Capture', disabled: true });
  const takesButton = el('button', { type: 'button', className: 'vkb-btn keys-takes', hidden: true, title: 'The last takes, kept or not' });
  const notice = inlineMessage();
  const hold = el('button', { type: 'button', className: 'vkb-btn keys-hold', textContent: 'Hold', title: 'Keep the notes sounding after you let go of the keys', 'aria-pressed': 'false' });
  const pedal = el('span', { className: 'keys-pedal', title: 'The sustain pedal of a MIDI keyboard: lit while it is down' }, [el('i'), ' Sustain']);
  const transposeLabel = el('output', { className: 'keys-transpose', textContent: '0 st' });
  const down = el('button', { type: 'button', className: 'vkb-btn', textContent: '-', title: 'Transpose down a semitone', 'aria-label': 'Transpose down' });
  const up = el('button', { type: 'button', className: 'vkb-btn', textContent: '+', title: 'Transpose up a semitone', 'aria-label': 'Transpose up' });
  const lock = el('button', { type: 'button', className: 'vkb-btn keys-lock', textContent: 'Lock', title: 'Scale lock: a key outside the scale plays the nearest note of the scale', 'aria-pressed': String(state.lock) });
  const knobs = el('div', { className: 'keys-knobs' });
  const velocityKnob = knob({ label: 'Velocity', value: 100, min: 1, max: 127, unit: '', size: 54, step: 1, onPreview: (v) => keyboard.setFixedVelocity(v), onCommit: (v) => keyboard.setFixedVelocity(v) });

  // the take that is reviewed, one of keys-takes.js, as it was played
  let reviewed = null;
  const { click, countIn, playSong, loopBars, punchIn, punchOut } = state;
  Object.assign(takeSettings, { click, countIn, playSong, loopBars, punchIn, punchOut });
  // the quantize and the layer of the review: the take keeps the timing it was played with, so another choice begins from that again
  const quantize = () => ({ grid: Number(state.snap), strength: state.strength / 100, swing: state.swing, lap: state.lap });
  const requantize = (patch) => {
    Object.assign(state, patch); remember(patch);
    strengthRow.hidden = swingRow.hidden = Number(state.snap) === 0;
    if (reviewed) review.update(takeRows(reviewed.finished.take, quantize()));
  };
  const strength = unitField('Strength', { min: 0, max: 100, unit: '%', step: 5 }, state.strength, (v) => requantize({ strength: v }));
  const swing = unitField('Swing', { min: 0, max: 60, unit: '%', step: 5 }, state.swing, (v) => requantize({ swing: v }));
  const named = (text, title, control) => el('span', { className: 'keys-choice', title }, [el('span', { textContent: text }), control]);
  const strengthRow = named('Strength', 'How far a note goes to the grid', strength), swingRow = named('Swing', 'How much later every second step comes', swing);
  const grids = choice('Quantize', 'The grid the notes go to', SNAPS, state.snap, (v) => requantize({ snap: v }));
  strengthRow.hidden = swingRow.hidden = Number(state.snap) === 0;
  const layers = choice('Layer', 'The laps of the loop: all of them, or one', [['All layers', 'all']], 'all', (v) => { state.lap = v === 'all' ? null : Number(v); requantize({}); });
  const soundTip = 'With its sound: the clip plays what the keys played. Clip only: the notes';
  const connecting = (atOnce = false) => takeConnect(state.connect, { chosen: state.chosen, atOnce });
  const withSound = () => connecting(true) !== 'off';
  const sounds = choice('Sound', soundTip, [['With its sound', 'auto'], ['Clip only', 'off']], connecting(true), (v) => {
    state.chosen = v;
    if (state.connect !== 'ask') { state.connect = v; setBehaviour('take.connect', v); }   // who is asked each time chooses for this take
    paintPlace();
  });
  /** The words of Keep and what it will do follow the block, the bars and the layer that are chosen. */
  const paintPlace = () => {
    if (!reviewed || !review.open) return;
    const options = { had: reviewed.clips, withSound: withSound() };
    if (!reviewed.clips) review.setKeep(keepWords(reviewed.finished, options));
    clearTimeout(planTimer);
    planTimer = setTimeout(async () => {
      const mine = ++planAsked, one = reviewed;
      if (!one || !review.open) return;
      const plan = await keepPlan(one.finished, { ...quantize(), fromBar: review.from, toBar: review.to }, options);
      if (mine !== planAsked || one !== reviewed) return;   // another choice was made meanwhile
      const again = one.clips ? 'Keep replaces what this take wrote before.' : '';
      review.say([plan?.line, again].filter(Boolean).join('. '), plan?.differs ?? '');
    }, PLAN_MS);
  };
  let planTimer = 0, planAsked = 0;
  /** Writes bars of a take into the song and says where they are. */
  async function keepTake(one, from, to, lap) {
    const before = { state: one.state, clips: one.clips, curves: one.curves };
    let saved = null, why = '';
    try {
      saved = await saveTakeAsClip(one.finished, { ...quantize(), lap, fromBar: from, toBar: to }, {
        had: one.clips, curves: one.curves, replace: state.replace, withSound: withSound(),
      });
    } catch (error) { why = error.message || String(error); }
    if (saved && !saved.clips) why = saved.remarks.join(' ').replace(/\.$/, '');
    if (!saved?.clips) { notice.show('error', `The take was not kept${why ? `: ${why}` : ''}. It is still in Takes.`); return; }
    const turned = saved.turned.length ? curveWords(saved.turned) : '', kept = saved.names.length ? `Kept in ${saved.names.join(' and ')}` : turned || 'Kept';
    takes.change(one, { state: kept, clips: saved.clips, curves: saved.curves });
    notice.show('done', [`${kept}.`, ...(turned && turned !== kept ? [`${turned}.`] : []), ...(saved.remarks ?? [])].join(' '), {
      action: 'Undo', act: () => { undo(); takes.change(one, before); }, until: UNDO_MS,
    });
  }
  // the notes and the knobs of the chosen bars; at the end the song has its values again
  const previewTake = (rows, bars, done) => {
    const still = previewKnobs(reviewed.finished, { fromBar: review.from, toBar: review.to, lap: state.lap }), stop = previewRows(rows, bars, () => { still(); done(); });
    return () => { stop(); still(); };
  };
  const review = createTakeReview({
    ppq: TAKE_PPQ, clipBars: () => 99999, preview: previewTake, onChoose: () => paintPlace(), keepLabel: 'Keep as new clip', showExtend: false, tools: [layers, grids, strengthRow, swingRow, sounds],
    playText: '▶ Play take', discardText: 'Discard take',
    onDiscard() {
      const one = reviewed; takes.change(one, { state: 'Discarded' });
      notice.show('done', 'Take discarded.', { action: 'Undo', act: () => reviewTake(one), until: UNDO_MS }); },
    keepTitle: 'Write the chosen bars into MIDI clips of the song, the keys and the pads apart, with pressure, wheel, pedal and controllers',
    async keep({ from, to }) {
      const one = reviewed, { lap } = state;
      if (connecting() === 'ask') {
        const answer = await ask('Keep this take', '', [{ label: 'With its sound', value: 'auto', primary: true }, { label: 'Clip only', value: 'off' }]);
        if (!answer) { reviewTake(one); return; }
        state.chosen = answer;
      }
      await keepTake(one, from, to, lap);
    },
  });

  setTakeReview(review);
  setOwnSound(() => (player.usesOwnSound() ? ownSound.name().split(' · ')[0] : null));   // for the display of a device

  const clickBox = el('input', { type: 'checkbox', checked: state.click, 'aria-label': 'Metronome' });
  clickBox.onchange = () => setClick(clickBox.checked);
  // the button of the transport bar and a button of a device switch the same metronome
  const followClick = () => { const on = clickOfTake(saved.click); if (on !== state.click) take.clicks(on); takeSettings.click = state.click = clickBox.checked = on; };
  const set = (patch) => { Object.assign(state, patch); Object.assign(takeSettings, patch); remember(patch); };
  // the bar of punch out lies after that of punch in: a pair that does not is refused, and the box gets its value back
  const punch = (name, title, key) => {
    const box = unitField(name, { min: 0, max: 9999 }, state[key], (v) => {
      const next = { punchIn: state.punchIn, punchOut: state.punchOut, [key]: v };
      if (next.punchOut && next.punchOut <= Math.max(1, next.punchIn)) { box.value = state[key]; notice.show('warning', 'Punch out is a bar after punch in.'); return; }
      set({ [key]: v });
    });
    return named(name, title, box);
  };
  const countInTip = 'Bars of the metronome before a take; Off: the take begins at the first note';
  const countInChoice = choice('Count-in', countInTip, COUNT_INS.map(([bars, text]) => [text, bars]), state.countIn, (v) => setCountInBars(Number(v)));
  const followCountIn = () => { state.countIn = takeSettings.countIn; countInChoice.querySelector('select').value = String(state.countIn); };
  const knobTip = 'With the song: a knob that is turned in the page during a take, or before Capture, becomes a curve';
  const knobChoice = checkbox('Record knob moves', knobTip, takeSettings.knobMoves, setKnobMoves);
  const followKnobs = () => { knobChoice.querySelector('input').checked = takeSettings.knobMoves; };
  const followConnect = () => {
    if (state.connect === behaviour('take.connect')) return;
    state.connect = behaviour('take.connect'); keepWrites.querySelector('select').value = state.connect; sounds.querySelector('select').value = connecting(true); paintPlace();
  };
  const keepTip = 'With its sound: the clip plays what the keys played. Ask: for each take. Clip only: the notes';
  const keepWrites = choice('Keep writes', keepTip, KEEP_WRITES, state.connect, (v) => setBehaviour('take.connect', v));
  const takeRow = el('div', { className: 'keys-tools keys-take-options' }, [
    checkbox('With the song', 'Record starts the song, after the count-in', state.playSong, (on) => set({ playSong: on })),
    choice('Loop length', 'A take without the song goes round in these bars, a layer for each lap', LOOPS.map(([bars, text]) => [text, bars]), state.loopBars, (v) => set({ loopBars: Number(v) })),
    punch('Punch in', 'The first bar of the song that is recorded. 0: from the start of the take', 'punchIn'),
    punch('Punch out', 'The bar of the song recording stops before. 0: to the end of the take', 'punchOut'),
    knobChoice,
    choice('Write', 'Add: the notes of the clip stay. Replace: the notes in the bars of the take go', [['Add', 'add'], ['Replace', 'replace']], state.replace ? 'replace' : 'add', (v) => {
      state.replace = v === 'replace'; remember({ replace: state.replace });
    }),
    keepWrites,
    checkbox('Keep at once', 'A take goes into the song when it ends, without a question', state.atOnce, (on) => { state.atOnce = on; remember({ atOnce: on }); }),
  ]);
  drums.pressure = saved.padPressure ?? 'volume';
  const effects = choice('Effects while playing', '', EFFECT_CHOICES.map(([id, text]) => [text, id]), keysEffects.choice, (v) => keysEffects.set(v));
  const effectsNote = el('output', { className: 'keys-info' });
  const ms = (list) => { const sum = list.reduce((all, one) => all + one.ms, 0); return sum < 10 ? sum.toFixed(1) : String(Math.round(sum)); };
  const paintEffects = () => {
    const target = keysTarget(), block = target?.node?.id ?? target?.choose, choiceNow = keysEffects.choice, left = block ? keysEffects.left(block) : [],
      skipped = block && choiceNow !== 'off' ? keysEffects.skipped(block) : [];
    effects.title = choiceNow === 'off' ? 'The keys and pads play the instrument alone'
      : left.length ? `Left out for ${target.title}: ${left.map((one) => one.id).join(', ')}. Saves ${ms(left)} ms (calculated).`
        : choiceNow === 'fast' && block ? `Every effect of ${target.title} is fast.` : 'What the keys go through after their instrument';
    effects.title += `${effects.title.endsWith('.') ? '' : '.'} The song and an export keep every effect.`;
    const count = left.length + skipped.length;
    effectsNote.textContent = count ? `${count} ${count === 1 ? 'effect' : 'effects'} not heard` : '';
    effectsNote.title = [...left.map((one) => `${one.id}: adds ${ms([one])} ms`), ...skipped.map((id) => `${id}: cannot play live`)].join('\n');
  };
  const latency = el('output', { className: 'keys-info', title: 'The delay of the sound that this browser reports: its own buffer and the device' });
  const paintLatency = () => {
    const { base, output, state: running } = audioLatencyInfo(), known = running === 'running' && base + output > 0;
    latency.textContent = `Output latency (estimated) ${known ? `${base + output} ms` : '-'}`;
  };
  const latencyTimer = setInterval(() => { if (state.size === 'max') paintLatency(); paintRecord(); }, 500);
  const settingsRow = el('div', { className: 'keys-extra' }, [
    el('div', { className: 'keys-tools' }, [hold, pedal, el('span', { className: 'keys-transposer' }, [down, transposeLabel, up])]),
    el('div', { className: 'keys-tools' }, [
      choice('Scale', 'Mark the notes of a scale on the keys', [['Off', 'off'], ...Object.keys(SCALES).map((name) => [name, name])], state.scale, (v) => { state.scale = v; remember({ scale: v }); applyScale(); }),
      choice('Root', 'The root of the scale', ROOTS.map((name, i) => [name, i]), state.root, (v) => { state.root = Number(v); remember({ root: state.root }); applyScale(); }), lock,
    ]),
    el('div', { className: 'keys-tools' }, [
      choice('Wheel range', 'How far the pitch wheel bends', [1, 2, 7, 12, 24].map((range) => [`${range} st`, range]), player.settings.bendRange,
        (v) => { player.settings.bendRange = Number(v); remember({ bendRange: Number(v) }); }),
      countInChoice,
      el('label', { className: 'keys-choice', title: 'A click while a take is recorded' }, [el('span', { textContent: 'Metronome' }), clickBox]),
      ...(midi ? [] : [latency]),
    ]),
    takeRow,
    el('div', { className: 'keys-tools' }, [effects, effectsNote, ...(midi ? [latency] : [])]),
    el('label', { className: 'keys-velocity', title: 'The velocity that "Fixed 100" gives' }, [el('span', { textContent: 'Fixed velocity' }), velocityKnob]),
    knobs,
  ]);
  const grip = el('div', { className: 'keys-grip', title: 'Drag to resize: wider shows more octaves, taller makes the keys taller. Double-click to go back to the standard size.', role: 'separator', 'aria-label': 'Resize the keyboard' });
  const tabs = keysTabs({ keyboard: settingsRow, start: saved.tab, onOpen: (tab) => remember({ tab }), setPressure: (v) => { drums.pressure = v; remember({ padPressure: v }); } });
  const root = el('section', { id: 'keys-dock', className: 'keys-dock', 'data-size': state.size, 'aria-label': 'Keyboard' }, [
    el('div', { className: 'keys-head' }, [label, sound, record, capture, takesButton, ...(midi ? [midi] : noMidi), shrink, grow, close]),
    notice, review.element, keyboard.element, tabs.element, pill, grip,
  ]);

  // the sound menu: which instrument and which SoundFont the dock plays itself, and whether it does that always or only when there is nothing else to play
  let menu = null, stopHear = null, stopProgress = null;
  const closeMenu = () => {
    if (!menu) return;
    stopHear?.(); stopHear = null; stopProgress?.(); stopProgress = null; menu.remove(); menu = null; paintBlocks = null; paintProgram = null;
    sound.setAttribute('aria-expanded', 'false'); document.removeEventListener('pointerdown', outsideMenu, true); };
  const outsideMenu = (event) => { if (menu && !menu.contains(event.target) && !event.target.closest?.('.gm-picker') && event.target !== sound) closeMenu(); };
  const warmNow = () => { const range = keyboard.range; ownSound.warm(range.first, range.last); };
  let paintBlocks = null, paintProgram = null;   // the lists in the open menu
  /** The instruments of the song and the own sound, the one that plays marked. Choosing a block is the same as choosing it on the canvas. */
  const blockList = (setPlays) => {
    const list = el('div', { className: 'keys-blocks', role: 'listbox', 'aria-label': 'Instruments' });
    const reason = el('span', { id: 'keys-block-why', hidden: true, textContent: 'Connect a MIDI clip to play it live' });
    // a row that cannot be played keeps the focus, so its reason is reached with the keys and by a screen reader too
    const row = (id, text, current, choose, playable = true) => el('button', {
      type: 'button', role: 'option', className: 'keys-block', 'data-id': id, 'aria-selected': String(current), tabIndex: current ? 0 : -1, textContent: text,
      ...(playable ? { onclick: choose } : { 'aria-disabled': 'true', 'aria-describedby': reason.id, title: reason.textContent }),
    });
    const options = () => [...list.querySelectorAll('.keys-block')];
    list.onkeydown = (event) => {   // as the list of the Studio: it stops at both ends
      const all = options(), at = all.indexOf(document.activeElement), to = { ArrowDown: at + 1, ArrowUp: at - 1, Home: 0, End: all.length - 1 }[event.key];
      if (to === undefined) return;
      event.preventDefault();
      all[Math.max(0, Math.min(all.length - 1, to))].focus();
    };
    let marked = null;
    paintBlocks = () => {
      const blocks = songInstruments(), focused = list.contains(document.activeElement) ? document.activeElement.dataset.id : null;
      const pick = (id) => { setPlays('auto'); select(id); notifySelection(); notify(); };
      const none = blocks.length ? [] : [el('span', { className: 'keys-info', textContent: 'No instruments' })];
      const rows = blocks.map((one) => row(one.id, `${one.title} (${one.type})`, one.current, () => pick(one.id), one.playable));
      list.replaceChildren(...none, ...rows, row('', `Own sound: ${ownSound.name()}`, player.usesOwnSound(), () => setPlays('own')));
      const all = options();
      if (!all.some((one) => one.tabIndex === 0)) all[0].tabIndex = 0;   // an open window plays: the list is still reached with Tab
      const current = all.find((one) => one.getAttribute('aria-selected') === 'true'), moved = current?.dataset.id !== marked;
      marked = current?.dataset.id;
      if (focused !== null) ((moved && current) || all.find((one) => one.dataset.id === focused) || all[0]).focus();   // the rows are made again: the keys stay in the list
      if (moved) current?.scrollIntoView({ block: 'nearest' });   // a button of a device goes through it
    };
    paintBlocks();
    return [list, reason];
  };
  const openMenu = () => {
    const state = ownSound.state, status = el('output', { className: 'keys-sound-status' });
    const input = el('input', { type: 'text', className: 'keys-sound-program', value: gmProgramName(state.program), 'aria-label': 'Instrument', placeholder: 'Type or pick an instrument', title: 'A General MIDI instrument: hover a row to hear it' });
    const font = el('output', { className: 'keys-sound-font' });
    const paintFont = () => { font.textContent = ownSound.isPack() ? 'General MIDI pack' : ownSound.state.file; };
    const playsTip = 'Auto: the open window or the selected block when there is one, else the own sound. Own sound: always this sound.';
    const plays = choice('Plays', playsTip, [['Auto: window or block, else own sound', 'auto'], ['Always the own sound', 'own']], player.settings.plays, (v) => setPlays(v));
    const setPlays = (v) => { player.settings.plays = v; plays.querySelector('select').value = v; remember({ plays: v }); paintTarget(); };
    const pack = el('button', { type: 'button', className: 'vkb-btn', textContent: 'General MIDI pack', title: 'The SoundFont that comes with AMPLE', onclick: () => { ownSound.set({ file: OWN_PACK }); paintFont(); paintTarget(); warmNow(); } });
    const choose = el('button', { type: 'button', className: 'vkb-btn', textContent: 'Choose a .sf2…', title: 'A SoundFont file from the project: its notes are heard through the same General MIDI instruments', onclick: async () => { const picked = await openProjectFilePicker(ownSound.isPack() ? '' : ownSound.state.file, ['.sf2'], 'file'); if (picked) { ownSound.set({ file: picked }); paintFont(); paintTarget(); warmNow(); } } });
    const reset = el('button', { type: 'button', className: 'vkb-btn', textContent: 'Piano', title: 'Back to the acoustic grand piano of the General MIDI pack', onclick: () => { ownSound.set({ file: OWN_PACK, program: 0, bank: 0 }); input.value = gmProgramName(0); paintFont(); paintTarget(); warmNow(); } });
    menu = el('div', { className: 'keys-sound-pop', role: 'dialog', 'aria-label': 'Sound of the keyboard' }, [
      el('strong', { textContent: 'Instrument' }), ...blockList(setPlays), el('strong', { textContent: 'Own sound of the keyboard' }), plays,
      el('label', { className: 'keys-choice' }, [el('span', { textContent: 'Instrument' }), input]),
      el('div', { className: 'keys-tools' }, [el('span', { className: 'keys-choice' }, [el('span', { textContent: 'SoundFont' }), font]), pack, choose, reset]), status,
    ]);
    root.append(menu); paintFont();
    menu.onkeydown = (event) => {
      if (event.key !== 'Escape' || event.target === input) return;   // the list of the General MIDI instruments has an Esc of its own
      event.preventDefault(); event.stopPropagation();
      closeMenu(); sound.focus();
    };
    menu.querySelector('.keys-block[tabindex="0"]').focus();
    const picker = attachGmPicker(input, {
      hear: async (program) => { stopHear?.(); try { stopHear = await ownSound.hear(program); } catch (error) { status.textContent = error.message || String(error); } },
      stopHear: () => { stopHear?.(); stopHear = null; },
      pick: (program) => { ownSound.set({ program }); input.value = gmProgramName(program); paintTarget(); warmNow(); },
    });
    let shown = ownSound.state.program;
    paintProgram = () => {
      const { program } = ownSound.state;
      if (program === shown) return;   // what is typed in the field stays
      shown = program; input.value = gmProgramName(program); picker.show(program);
    };
    stopProgress = ownSound.onProgress((p) => { status.textContent = p.total ? `Rendering the notes of the keys… ${p.done}/${p.total}` : ''; });
    sound.setAttribute('aria-expanded', 'true');
    document.addEventListener('pointerdown', outsideMenu, true);
  };
  sound.onclick = () => (menu ? closeMenu() : openMenu());
  const applyScale = () => {
    const set = scaleSet(state.root, state.scale);
    keyboard.setScale(set, state.root);
    player.setScale(set, state.lock);
    lock.setAttribute('aria-pressed', String(state.lock && Boolean(set))); lock.classList.toggle('on', state.lock && Boolean(set));
  };
  const destination = () => { const receiver = activeReceiver(); return receiver ? { receiver, title: receiver.title } : { target: keysTarget() }; };
  // a take without the song has no bars a curve could stand on; said once for a take
  let saidLoose = false;
  whenLoose(() => {
    if (saidLoose || !take.loose || !takeSettings.knobMoves) return;
    saidLoose = true; notice.show('info', 'The song does not play: knobs are written as values, not as curves.');
  });
  let ticking = 0;   // while the count-in counts down
  function paintRecord() {
    const jam = activeReceiver()?.recording?.(), left = take.countLeft;
    const mode = take.active ? (left ? 'counting' : take.waiting || take.waitsForSong ? 'waiting' : 'recording') : jam ? 'recording' : '';
    if (!take.active) saidLoose = false;
    setRecording(Boolean(mode)); setCountIn(left ? state.countIn * barBeats() : 0);
    if (left && !ticking) ticking = setInterval(paintRecord, 100); else if (!left) { clearInterval(ticking); ticking = 0; }
    record.dataset.state = mode; record.classList.toggle('on', Boolean(mode)); record.setAttribute('aria-pressed', String(Boolean(mode)));
    const waits = take.waitsForSong ? 'the song' : 'a note';
    record.setAttribute('aria-label', { counting: 'Stop the count-in', waiting: `Cancel, waiting for ${waits}`, recording: 'Stop' }[mode] ?? 'Record');
    const seconds = Math.floor(take.seconds), layer = take.layer ? ` · layer ${take.layer}` : '';
    record.textContent = mode === 'counting' ? `■ Count-in ${left}` : mode === 'waiting' ? `● Waiting for ${waits}` :
      mode === 'recording' ? `■ Stop${take.active ? ` ${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}${layer}` : ''}` : '● Record';
    paintCapture();
  }
  const paintCapture = () => {
    const seconds = take.active ? 0 : take.captured;
    capture.disabled = seconds === 0;
    capture.textContent = seconds ? `Capture ${seconds} s` : 'Capture';
    capture.title = seconds ? 'Makes a take of what you just played without recording' : 'Play something first';
    if (seconds && !recall().captureTold) { remember({ captureTold: true });
      notice.show('info', 'What you just played is remembered for 2 minutes. Capture makes a take of it.', { action: 'Capture', act: () => capture.click() }); }
  };
  const paintTakes = () => {
    const count = takes.list.length;
    if (reviewed && !takes.list.includes(reviewed)) { reviewed = null; review.hide(); }   // of another project
    takesButton.hidden = count === 0; takesButton.textContent = `Takes (${count})`;
  };
  const knobsOf = (one) => (one.finished.take.knobs ? contentWords({ parts: [], knobs: one.finished.take.knobs }) : '');
  function reviewTake(one) {
    if (!one) return;
    reviewed = one;
    if (one.state === 'Discarded') takes.change(one, { state: NOT_IN_SONG });
    const { laps = 1 } = one.finished.take, list = layers.querySelector('select');
    state.lap = null; layers.hidden = laps < 2; state.chosen = null;
    sounds.querySelector('select').value = connecting(true);
    const each = Array.from({ length: laps }, (_, i) => el('option', { value: String(i), textContent: `Layer ${i + 1}` }));
    list.replaceChildren(el('option', { value: 'all', textContent: 'All layers' }), ...each);
    review.show(takeRows(one.finished.take, quantize()), {
      ...(one.clips ? { keepText: 'Keep', note: 'Keep replaces what this take wrote before.' } : {}), also: knobsOf(one), least: knobBars(one.finished.take),
    });
    paintPlace();
  }
  function newTake(one) {
    if (!one) { toast('Nothing was played.'); return; }
    if (state.atOnce) { state.lap = null; state.chosen = null; reviewed = one; keepTake(one, 0, Infinity, null); } else reviewTake(one);
  }
  const paintTarget = () => {
    const dest = destination(), own = player.usesOwnSound(), title = own ? ownSound.name() : dest.receiver ? dest.title : `${dest.target.title}${dest.target.kind === 'llama' ? ' (voice)' : ''}`;
    paintPlace();
    label.textContent = own ? `Playing: ${title} (own sound)` : `Playing: ${title}`;
    root.classList.remove('idle');
    pill.querySelector('.keys-pill-label').textContent = title;
    const llama = dest.receiver?.kind === 'llama' ? dest.receiver.node : dest.target?.kind === 'llama' ? dest.target.node : null;
    knobs.replaceChildren(...llamaKnobs(llama).map((options) => el('div', { className: 'studio-panel-control llama-dial' }, [el('span', { textContent: options.label }), knob(options)])));
    paintRecord(); paintEffects(); paintBlocks?.(); paintProgram?.();
  };
  // dragging: take the head (or the pill) and move the dock anywhere; the place is remembered, a double click on the head puts it back
  let pos = saved.pos && Number.isFinite(saved.pos.x) && Number.isFinite(saved.pos.y) ? { x: saved.pos.x, y: saved.pos.y } : null;
  const apply = () => {
    if (!pos) { for (const key of ['left', 'top', 'right', 'bottom', 'transform']) root.style[key] = ''; return; }
    const box = root.getBoundingClientRect(), width = Math.min(box.width || 300, window.innerWidth), height = Math.min(box.height || 100, window.innerHeight);
    pos = { x: Math.max(0, Math.min(window.innerWidth - width, pos.x)), y: Math.max(0, Math.min(window.innerHeight - height, pos.y)) };
    Object.assign(root.style, { left: pos.x + 'px', top: pos.y + 'px', right: 'auto', bottom: 'auto', transform: 'none' });
  };
  const grab = (handle, { skip = 'button, select, input, label, a' } = {}) => {
    handle.style.touchAction = 'none';
    handle.addEventListener('pointerdown', (event) => {
      if (event.button > 0 || (skip && event.target.closest?.(skip) && event.target.closest(skip) !== handle)) return;
      const box = root.getBoundingClientRect(), dx = event.clientX - box.left, dy = event.clientY - box.top;
      let moved = false;
      const move = (e) => {
        if (e.pointerId !== event.pointerId || pinch) return;   // another finger (a key being played, a pinch) is not this drag
        if (!moved && Math.hypot(e.clientX - event.clientX, e.clientY - event.clientY) < 5) return;
        moved = true; handle.dataset.dragged = '1';
        pos = { x: e.clientX - dx, y: e.clientY - dy }; apply();
      };
      const end = (e) => { if (e && e.pointerId !== event.pointerId) return; window.removeEventListener('pointermove', move); window.removeEventListener('pointerup', end); window.removeEventListener('pointercancel', end); if (moved) { remember({ pos }); setTimeout(() => { delete handle.dataset.dragged; }, 0); } };
      window.addEventListener('pointermove', move); window.addEventListener('pointerup', end); window.addEventListener('pointercancel', end);
    });
  };
  // resizing: the corner makes the dock wider (more octaves fit, the keys keep their width) and taller (taller keys); the size is remembered per size of the dock (keyboard and maximized)
  const dims = { ...(saved.dims || {}) };
  const octavesFor = (width) => Math.max(1, Math.min(6, Math.round(Math.floor((width - 24 - 36 - 8) / 40) / 7)));
  const fit = () => {
    const custom = dims[state.size];
    if (state.size === 'min' || !custom) { root.style.width = ''; root.style.removeProperty('--keys-h'); keyboard.setOctaves(SIZES[state.size].octaves); root.classList.remove('narrow'); return; }
    const width = Math.max(minWidth(), Math.min(custom.w, window.innerWidth - 8)), height = Math.max(MIN_KEYS, Math.min(MAX_KEYS, custom.h));
    root.style.width = width + 'px'; root.style.setProperty('--keys-h', height + 'px');
    root.classList.toggle('narrow', width < 540);
    const octaves = octavesFor(width);
    if (keyboard.octaves !== octaves) keyboard.setOctaves(octaves);
  };
  grip.style.touchAction = 'none';
  grip.addEventListener('pointerdown', (event) => {
    if (event.button > 0 || state.size === 'min') return;
    event.preventDefault(); event.stopPropagation();
    const box = root.getBoundingClientRect(), keys = root.querySelector('.vkb-keys').getBoundingClientRect();
    if (!pos) { pos = { x: box.left, y: box.top }; apply(); }   // from the corner it grows from where it is
    const startW = box.width, startH = keys.height, x0 = event.clientX, y0 = event.clientY;
    const move = (e) => {
      if (e.pointerId !== event.pointerId) return;
      dims[state.size] = { w: Math.round(Math.max(minWidth(), Math.min(window.innerWidth - 8, startW + e.clientX - x0))), h: Math.round(Math.max(MIN_KEYS, Math.min(MAX_KEYS, startH + e.clientY - y0))) };
      fit(); apply();
    };
    const end = (e) => { if (e && e.pointerId !== event.pointerId) return; window.removeEventListener('pointermove', move); window.removeEventListener('pointerup', end); window.removeEventListener('pointercancel', end); remember({ dims, pos }); };
    window.addEventListener('pointermove', move); window.addEventListener('pointerup', end); window.addEventListener('pointercancel', end);
  });
  // two fingers on the dock itself (its head, its padding, the settings: not on the keys, which play chords, nor on the wheel or a control) pinch it bigger or smaller, both ways at once
  const fingers = new Map();
  let pinch = null;
  const touchOk = (target) => !target.closest?.('.vkb-keys, .vkb-bend, button, select, input, label, .keys-grip, .keys-sound-pop, .mls-review-strip');
  root.style.touchAction = 'none'; root.style.userSelect = 'none'; root.style.webkitUserSelect = 'none'; root.style.webkitTouchCallout = 'none';
  root.addEventListener('contextmenu', (event) => event.preventDefault());
  // two fingers that do not play (a pinch) or any gesture the page takes over must not leave a key down
  const letGoOfKeys = () => keyboard.releaseAll();
  window.addEventListener('blur', letGoOfKeys); document.addEventListener('visibilitychange', letGoOfKeys);
  root.addEventListener('pointerdown', (event) => {
    if (event.pointerType !== 'touch' || state.size === 'min' || !touchOk(event.target)) return;
    fingers.set(event.pointerId, { x: event.clientX, y: event.clientY });
    if (fingers.size === 2) {
      const [a, b] = [...fingers.values()], box = root.getBoundingClientRect(), keys = root.querySelector('.vkb-keys').getBoundingClientRect();
      if (!pos) { pos = { x: box.left, y: box.top }; apply(); }
      pinch = { distance: Math.max(20, Math.hypot(a.x - b.x, a.y - b.y)), width: box.width, height: keys.height };
    }
  });
  root.addEventListener('pointermove', (event) => {
    if (!fingers.has(event.pointerId)) return;
    fingers.set(event.pointerId, { x: event.clientX, y: event.clientY });
    if (!pinch || fingers.size < 2) return;
    const [a, b] = [...fingers.values()], factor = Math.hypot(a.x - b.x, a.y - b.y) / pinch.distance;
    dims[state.size] = { w: Math.round(Math.max(minWidth(), Math.min(window.innerWidth - 8, pinch.width * factor))), h: Math.round(Math.max(MIN_KEYS, Math.min(MAX_KEYS, pinch.height * factor))) };
    fit(); apply();
  });
  const lift = (event) => { if (!fingers.delete(event.pointerId)) return; if (pinch && fingers.size < 2) { pinch = null; remember({ dims, pos }); } };
  root.addEventListener('pointerup', lift); root.addEventListener('pointercancel', lift);
  grip.addEventListener('dblclick', () => { delete dims[state.size]; remember({ dims, range: null }); keyboard.resetSpan(); fit(); apply(); });
  const setSize = (size) => { state.size = size; root.dataset.size = size; remember({ size }); fit(); place(); apply(); };
  // a window that is open as a modal dialog makes everything outside it inert: the dock goes into it, and back to the page when it is gone
  const place = () => {
    const modal = [...document.querySelectorAll('dialog[open]')].reverse().find((dialog) => dialog.matches(':modal'));
    const home = modal ?? document.body;
    if (root.parentElement !== home) { keyboard.releaseAll(); home.append(root); }
    root.classList.toggle('in-dialog', Boolean(modal));
  };
  const watch = new MutationObserver(place);
  watch.observe(document.body, { subtree: true, attributes: true, attributeFilter: ['open'], childList: true });
  // MIDI in is one switch for the whole app (midi-hub.js): this button shows it and flips it
  const paintMidi = (on, names) => { if (!midi) return; midi.setAttribute('aria-pressed', String(on)); midi.classList.toggle('on', on); root.classList.toggle('midi-on', on); midi.title = on ? (names.length ? `MIDI in: ${names.join(', ')}` : 'MIDI in is on, but no input was found yet: plug one in or start a virtual cable') : 'Play with a MIDI keyboard or a virtual MIDI cable'; };
  const midiFailed = (error) => { const [words, again] = midiAgain(); notice.show('error', error.message || String(error), { action: words, act: () => again().catch(midiFailed) }); };
  const noneYet = () => {
    if (midiActive() && !midiNames().length) toast('No MIDI input found yet. Plug a keyboard in or start a virtual MIDI cable: it is picked up at once.');
  };
  if (midi) midi.onclick = () => toggleMidi().then(noneYet).catch(midiFailed);
  hold.onclick = () => { const on = hold.getAttribute('aria-pressed') !== 'true'; hold.setAttribute('aria-pressed', String(on)); hold.classList.toggle('on', on); player.setHold(on); };
  lock.onclick = () => { state.lock = !state.lock; remember({ lock: state.lock }); applyScale(); };
  const transpose = (by) => { player.settings.transpose = Math.max(-24, Math.min(24, player.settings.transpose + by)); transposeLabel.textContent = `${player.settings.transpose > 0 ? '+' : ''}${player.settings.transpose} st`; };
  down.onclick = () => transpose(-1); up.onclick = () => transpose(1);
  record.onclick = () => {
    const receiver = activeReceiver();
    if (receiver?.record) { receiver.record(); setTimeout(paintRecord, 50); return; }   // the Jam that is open records its own take
    if (!take.active) { review.hide(); take.arm(); notice.clear(); }
    else take.finish();   // (what is not recording yet is cancelled)
  };
  capture.onclick = () => { const made = take.capture(); newTake(made && takes.add(finishedTake(made))); };
  takesButton.onclick = (event) => {
    event.stopPropagation();   // a click on the page closes a menu
    const box = takesButton.getBoundingClientRect();
    const labelOf = (one) => `${one.at.toLocaleTimeString()}, ${contentWords(one.finished.take)}, ${one.state}`;
    showMenu(box.left, box.bottom, takes.list.map((one) => ({ label: labelOf(one), fn: () => reviewTake(one) })));
  };
  shrink.onclick = () => setSize('min');
  pill.onclick = () => { if (pill.dataset.dragged) return; setSize('normal'); };   // a drag of the pill is not a click
  const head = root.querySelector('.keys-head');
  grab(head); grab(pill, { skip: '' });
  head.addEventListener('dblclick', (event) => { if (event.target.closest('button, select, input, label')) return; pos = null; remember({ pos: null }); apply(); });
  window.addEventListener('resize', () => { tabs.fit(); fit(); apply(); });
  grow.onclick = () => setSize(state.size === 'max' ? 'normal' : 'max');
  close.onclick = () => closeKeysDock();
  // keys that a MIDI note plays light up here too, the wheel and the pedal follow a MIDI keyboard
  const openMapping = mappings.onOpen((which) => { setSize('max'); tabs.open('mappings').open(which); });
  let there = midiNames();
  const gone = onMidiState((on, names) => {   // the notes of a device that goes away are let go: say it, also while a take runs
    const left = on ? there.filter((name) => !names.includes(name)) : [];
    there = names;
    if (left.length) notice.show('warning', `${left.map(deviceLabel).join(', ')} was disconnected. Its notes were ended.`);
  });
  const states = [gone, onClick(followClick), onCountIn(followCountIn), onKnobMoves(followKnobs), onBehaviour(followConnect), onTakeEnd(newTake),
    takes.onChange(() => { paintRecord(); paintTakes(); }), onMidiState(paintMidi), keysEffects.onChange(paintEffects), openMapping, () => tabs.dispose()];
  const stops = [subscribe(paintTarget), subscribeSelection(paintTarget), onReceivers(paintTarget), ...states, onMidiNote((type, pitch, value, channel) => {
    const pad = channel === DRUM_CHANNEL;   // a pad is a drum, not a key of the screen
    if (type === 'on' || type === 'off') { if (!pad) keyboard.lit(pitch, type === 'on'); }
    else if (type === 'sustain') pedal.classList.toggle('on', value >= 64);
    else if (type === 'bend') bend.set(value);
  })];
  paintTakes(); applyScale(); paintTarget(); paintMidi(midiActive(), midiNames()); paintLatency(); place(); fit(); apply();
  restoreMidi();   // MIDI in stays on for the next time
  const quiet = () => { clearInterval(latencyTimer); clearInterval(ticking); setRecording(take.active); setCountIn(0); };
  const actions = { record: () => record.click(), openTab(name) { setSize('max'); return tabs.open(name); } };
  return { root, ...actions, dispose() {
    quiet(); window.removeEventListener('blur', letGoOfKeys); document.removeEventListener('visibilitychange', letGoOfKeys);
    closeMenu(); review.stop(); whenLoose(() => {}); setTakeReview(null); setOwnSound(() => null);   // a take that runs goes on: the ● of the dock shows it when it opens again
    watch.disconnect(); stops.forEach((stop) => stop?.());
    keyboard.dispose(); player.allOff(); root.remove();
  }, setSize };
}

export function keysDockOpen() { return Boolean(dock); }
export function openKeysDock() { if (!dock) dock = build(); document.querySelector('#btn-keys')?.setAttribute('aria-pressed', 'true'); }
export function closeKeysDock() { dock?.dispose(); dock = null; document.querySelector('#btn-keys')?.setAttribute('aria-pressed', 'false'); }
export function toggleKeysDock() { if (dock) closeKeysDock(); else openKeysDock(); }
/** The ● of the dock, for the transport bar and a button of a MIDI controller; the dock opens when it is not there. */
export function toggleRecord() { openKeysDock(); dock.record(); }
/** Opens the dock on a tab: 'devices', 'pads', 'mappings', 'monitor' or 'keyboard' (for the Jam, Performance and the details of a mapping). Returns the tab. */
export function openKeysTab(name) { openKeysDock(); return dock.openTab(name); }

/** Wires the button of the top bar. */
export function initKeysDock() {
  const button = document.querySelector('#btn-keys');
  if (button) button.onclick = toggleKeysDock;
}
