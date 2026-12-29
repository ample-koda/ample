// The tab Devices of the keyboard dock (M25, contract part 8): every MIDI device once, with its state, what it is used for and what is advanced behind it, and who leads the tempo. @ample:midi-devices
import { el } from './ui.js';
import { devices } from './midi-devices.js';
import { launchkey } from './launchkey.js';
import { SOUND_HINT } from '../lib/launchkey-sounds.mjs';
import { display } from './display.js';
import { showSimulator, simulatorOpen } from './display-simulator.js';
import { drums } from './keys-drums.js';
import { midiActive, midiAgain, midiCan, midiElsewhere, setMidi } from './midi-hub.js';
import { transport } from './midi-commands.js';
import { PAD_PRESSURES, TOUCHES, USES } from '../lib/midi-devices.mjs';
import { PROFILES, recognised } from '../lib/launchkey-profiles.mjs';
import { RANDOM, SPLASHES } from '../lib/splash-chooser.mjs';
import { MODES } from '../lib/display-center.mjs';
import { statusMark } from './controls/status-mark.js';
import { sectionHead } from './controls/section-head.js';
import { choiceBox, fieldRow, switchBox } from './controls/field-row.js';
import { segmentedChoice } from './controls/segmented-choice.js';
import { unitField } from './controls/unit-field.js';
import { UNDO_MS, inlineMessage } from './controls/inline-message.js';

const CHANNELS = [[0, 'All'], ...Array.from({ length: 16 }, (_, i) => [i + 1, String(i + 1)])], POLL_MS = 100;
const DISPLAY_TIP = 'Graphics: AMPLE draws. Text: the letters of the device. Mixed: text at rest, drawings for what changes.', DELAY = { min: -500, max: 500, unit: 'ms' };
/** The profiles for a port; Automatic says what its name was recognised as. */
const profilesFor = (port) => PROFILES.map(([id, name]) => [id, id === 'auto' ? `${name} (${recognised(port)})` : name]);
const button = (text, onclick, title = '') => el('button', { type: 'button', className: 'mc-button', textContent: text, title, onclick });

/** openPads(): shows the tab Pads; setPressure(value): what pressing harder on a pad does. Returns { element, dispose }. */
export function devicesTab({ openPads, setPressure }) {
  const message = inlineMessage(), list = el('div', { className: 'mc-list', role: 'listbox', 'aria-label': 'Devices' }), details = el('div', { className: 'mc-details' });
  const clock = el('div'), marks = new Map();
  let chosen = null, drawn = '';

  const attempt = (act) => act().catch((error) => { const [words, again] = midiAgain(); message.show('error', error.message, { action: words, act: () => attempt(again) }); });
  const turnOn = () => attempt(() => setMidi(true));
  function banner(all) {
    if (!midiCan()) message.show('info', 'This browser has no MIDI. Chrome and Edge have it.');
    else if (midiElsewhere()) message.show('info', 'MIDI in is used by another tab.', { action: 'Use it here', act: () => attempt(midiAgain()[1]) });
    else if (!midiActive()) message.show('info', 'MIDI in is off.', { action: 'Turn on', act: turnOn });
    else if (!all.length) message.show('info', 'No MIDI device. Plug one in; it appears here.');
    else if (message.dataset.standing) message.clear();
    if (!midiCan() || !midiActive() || !all.length) message.dataset.standing = '1'; else delete message.dataset.standing;
  }

  function launchkeyPart(device) {
    const port = device.inputs[0], on = launchkey.on, state = el('span', { className: 'mc-note', textContent: launchkey.status });
    const allow = launchkey.displayAllowed ? [] : [button('Allow display', () => launchkey.setText(true), 'The browser asks permission for system exclusive messages')];
    return [
      fieldRow('Lights, buttons and display', switchBox('Lights, buttons and display', on, (next) => launchkey.setOn(next)), 'Off: a plain keyboard', [state]),
      ...(on ? [fieldRow('Encoders', el('span', { className: 'mc-note', textContent: SOUND_HINT }))] : []),
      ...(on ? [fieldRow('Display', choiceBox('Display', MODES, display.mode, display.setMode, DISPLAY_TIP), '',
        [...allow, button(simulatorOpen() ? 'Close simulator' : 'Simulator', () => { showSimulator(!simulatorOpen()); paint(true); }, 'The display in a panel of the page')]),
      fieldRow('Splash', choiceBox('Splash', [...SPLASHES, [RANDOM, 'Random']], display.splashChoice, display.setSplashChoice, 'What the display shows when the device is connected')),
      fieldRow('Easter eggs', switchBox('Easter eggs', display.easterEggs, display.setEasterEggs))] : []),
      ...(port ? [] : [el('p', { className: 'mc-note', textContent: 'The keys are not connected.' })]),
    ];
  }
  function trouble(device) {
    if (device.status === 'busy') return ['error', `${device.label} is in use by another program. Close that program, then try again.`, 'Try again', devices.retry];
    if (device.status === 'partial') return ['warning', 'The keys play. Lights, buttons and display are in use by another program.', 'Try again', devices.retry];
    if (device.status === 'failed') return ['warning', 'The Launchkey stopped answering. It plays as a plain keyboard.', 'Try again', () => { launchkey.setOn(false); launchkey.setOn(true); }];
    if (device.status === 'notConnected') return ['info', 'Not connected. It is used again when it is back.', 'Forget', () => {
      const undo = devices.forget(device.key);
      message.show('done', `${device.label} forgotten.`, { action: 'Undo', act: undo, until: UNDO_MS });
    }];
    return null;
  }
  function paintDetails(device) {
    if (!device) { details.replaceChildren(); return; }
    const set = (patch) => devices.change(device.key, patch), plays = device.use === 'notes', isInput = device.inputs.length > 0 || !device.there;
    const port = device.inputs.find((name) => name !== device.control) ?? device.inputs[0];
    const why = trouble(device), inline = inlineMessage(), outputs = device.outputs.filter((name) => launchkey.partOf(name)?.role !== 'control');
    if (why) inline.show(why[0], why[1], { action: why[2], act: why[3] });
    const advanced = el('div', { className: 'mc-advanced' }, [
      ...(isInput ? [fieldRow('Channel', choiceBox('Channel', CHANNELS, device.channel, (v) => set({ channel: Number(v) }), 'Only this MIDI channel is heard'))] : []),
      ...(isInput && plays ? [fieldRow('Pad pressure', choiceBox('Pad pressure', PAD_PRESSURES, drums.pressure, setPressure, 'What pressing harder on a pad does'))] : []),
      ...(isInput ? [fieldRow('Play and stop buttons', switchBox('Play and stop buttons', device.buttons, (v) => set({ buttons: v })), 'They control the song')] : []),
      ...(outputs.length ? [fieldRow('Delay', unitField('Delay', DELAY, device.delay, (v) => set({ delay: v })), 'The clock is sent this much later; below 0 is earlier')] : []),
      ...(port ? [fieldRow('Profile', choiceBox('Profile', profilesFor(port), display.profileOf(port), (id) => launchkey.chooseProfile(port, id),
        'Which device this is, when its name is not recognised'))] : []),
      ...(device.there ? [fieldRow('Ports', el('span', { className: 'mc-note', textContent: [...new Set([...device.inputs, ...device.outputs])].join('; ') }))] : []),
    ]);
    details.replaceChildren(
      el('div', { className: 'mc-title' }, [
        el('strong', { textContent: device.label }), ...(device.launchkey ? [el('span', { className: 'mc-note', textContent: 'Launchkey profile' })] : []),
      ]), inline,
      ...(isInput ? [fieldRow('Use', segmentedChoice('Use', USES, device.use, (use) => set({ use })))] : []),
      ...(isInput && plays ? [
        fieldRow('Drum pads', switchBox('Drum pads', device.drums, (v) => set({ drums: v }), ' play the drums of the song'),
          'On: channel 10 plays the drums of the song. Off: it plays the chosen block.', [button('Pad Mapping', openPads)]),
        fieldRow('Touch of the keys', choiceBox('Touch of the keys', TOUCHES, device.keys, (v) => set({ keys: v }), 'How loud a key sounds for how hard it is played')),
        fieldRow('Touch of the pads', choiceBox('Touch of the pads', TOUCHES, device.pads, (v) => set({ pads: v }), 'How loud a pad sounds for how hard it is played')),
      ] : []),
      ...(device.launchkey ? launchkeyPart(device) : []),
      ...(outputs.length ? [fieldRow('Send clock', switchBox('Send clock', device.sendClock, (v) => set({ sendClock: v })), 'The device follows the tempo of AMPLE',
        devices.source === device.key ? [el('span', { className: 'mc-note', textContent: 'Start and stop come from this device' })] : [])] : []),
      sectionHead('Advanced', { advanced, key: 'device' }), advanced,
    );
    if (devices.source === device.key) details.querySelector('[aria-label="Send clock"]')?.setAttribute('disabled', '');
  }
  function paintClock(all) {
    const leads = all.filter((device) => device.inputs.length || device.key === devices.source), words = clock.querySelector('output');
    const tempo = devices.source ? devices.clockTempo() : transport.tempo();
    const text = devices.source ? (tempo ? `${tempo.toFixed(1)} BPM` : `No clock from ${all.find((d) => d.key === devices.source)?.label ?? devices.source}`) : `${Math.round(tempo * 100) / 100} BPM`;
    if (words && clock.dataset.of === JSON.stringify([devices.source, leads.map((d) => d.key)])) { words.textContent = text; return; }
    clock.dataset.of = JSON.stringify([devices.source, leads.map((d) => d.key)]);
    clock.replaceChildren(fieldRow('Start and stop from', choiceBox('Start and stop from', [['', 'AMPLE'], ...leads.map((d) => [d.key, d.label])], devices.source, (key) => {
      const { stopped, undo } = devices.setSource(key), label = all.find((d) => d.key === key)?.label ?? key;
      const text = key ? `Start and stop now follow ${label}.${stopped ? ' It gets no clock of AMPLE any more.' : ''}` : 'Start and stop no longer follow a device.';
      message.show('done', text, { action: 'Undo', act: undo, until: UNDO_MS });
    }, 'The song keeps its own tempo.'), '', [el('output', { className: 'mc-note', textContent: text })]));
  }
  function paint(force = false) {
    const all = devices.list();
    if (!all.some((device) => device.key === chosen)) chosen = all.find((device) => device.there)?.key ?? all[0]?.key ?? null;
    const now = JSON.stringify([midiActive(), midiElsewhere(), launchkey.on, launchkey.status, launchkey.displayAllowed, display.mode, display.splashChoice, display.easterEggs, display.profiles,
      devices.source, chosen,
      all.map(({ status, ...rest }) => [rest, status === 'active' || status === 'sending' ? 'connected' : status])]);
    if (now !== drawn || force) {
      drawn = now; marks.clear(); banner(all);
      const focus = document.activeElement?.closest?.('.mc-list, .mc-details') && document.activeElement.getAttribute('aria-label');
      list.replaceChildren(...all.map((device) => {
        const mark = statusMark(device.label);
        marks.set(device.key, mark);
        const isChosen = device.key === chosen;
        const row = el('button', {
          type: 'button', role: 'option', className: 'mc-device', 'aria-selected': String(isChosen), 'aria-label': device.label, tabIndex: isChosen ? 0 : -1,
        },
          [mark, el('span', { className: 'mc-device-name', textContent: device.label, title: device.label })]);
        row.onclick = () => { chosen = device.key; paint(); };
        row.onkeydown = (event) => {
          const by = event.key === 'ArrowDown' ? 1 : event.key === 'ArrowUp' ? -1 : 0, next = all[all.indexOf(device) + by];
          if (!by || !next) return;
          event.preventDefault(); chosen = next.key; paint(); list.querySelector('[aria-selected="true"]')?.focus();
        };
        return row;
      }));
      paintDetails(all.find((device) => device.key === chosen));
      if (focus) element.querySelector(`[aria-label="${CSS.escape(focus)}"]`)?.focus();   // the control that was used is made again
    }
    for (const device of all) marks.get(device.key)?.set(device.status);
    paintClock(all);
  }
  // also without a device: the simulator shows what a Launchkey would
  const foot = el('div', { className: 'mc-foot' }, [clock, button('Display simulator', () => showSimulator(!simulatorOpen()), 'The display of a Launchkey in a panel of the page')]);
  const element = el('div', { className: 'mc-panel mc-devices' }, [message, el('div', { className: 'mc-panes' }, [list, details]), foot]);
  const again = () => paint(), stops = [devices.onChange(again), display.onChange(again), launchkey.onChange(again)];
  const timer = setInterval(() => { if (element.isConnected && !element.hidden) paint(); }, POLL_MS);
  paint();
  return { element, dispose() { clearInterval(timer); stops.forEach((stop) => stop()); } };
}
