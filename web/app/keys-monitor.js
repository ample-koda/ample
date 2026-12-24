// The tab Monitor of the keyboard dock (M25, contract part 8): every MIDI message in and out while the tab is there, painted at most ten times a second. @ample:midi-devices
import { el, toast } from './ui.js';
import { midiActive, midiAgain, midiCan, midiElsewhere, onMidiRaw, onMidiState, setMidi } from './midi-hub.js';
import { player } from './keys-play.js';
import { deviceLabel } from '../lib/midi-devices.mjs';
import { TYPE_NAMES, asText, createMidiLog, rowOf } from '../lib/midi-log.mjs';
import { dataTable } from './controls/data-table.js';
import { choiceBox, switchBox } from './controls/field-row.js';
import { stateButton } from './controls/state-button.js';
import { savePreset } from './midi-preset-files.js';
import { inlineMessage } from './controls/inline-message.js';

const PAINT_MS = 100, many = (count) => count.toLocaleString('en');
const DENIED = 'The browser did not allow it.';
export function monitorTab() {
  const log = createMidiLog(), filter = { device: '', channel: 0, kind: '', clock: false, find: '' }, started = performance.now(), names = new Set(), foot = el('output', { className: 'mc-note' });
  let paused = null, painted = -1, own = false, closed = false;   // paused: the number of the message where the table stands; own: this tab switched MIDI in on
  const message = inlineMessage();
  const button = (text, onclick, title = '') => el('button', { type: 'button', className: 'mc-button', textContent: text, title, onclick });
  const pause = stateButton('Pause', { glyph: 'pause', primary: true, tip: 'The table stands still; messages are still kept', onClick: () => {
    paused = paused === null ? log.count : null; pause.show(paused === null ? { text: 'Pause', glyph: 'pause', lit: false } : { text: 'Resume', glyph: 'play', lit: true }); paint(true);
  } });
  const table = dataTable('MIDI messages', [
    { head: 'Time', width: 70, number: true, cell: (row) => row.at.toFixed(3) }, { head: 'Dir', width: 40, cell: (row) => (row.out ? 'out' : 'in') },
    { head: 'Device', width: 150, cell: (row) => row.device },
    { head: 'Ch', width: 36, number: true, cell: (row) => (row.channel ? String(row.channel) : '') }, { head: 'Type', width: 96, cell: (row) => row.type },
    { head: 'Data', width: 170, cell: (row) => row.data },
    { head: 'Bytes', width: 170, cell: (row) => row.bytes },
  ]);
  const device = choiceBox('Device', [['', 'All']], '', (v) => { filter.device = v; paint(true); });
  const search = el('input', { type: 'search', 'aria-label': 'Search', placeholder: 'Search', oninput: () => { filter.find = search.value; paint(true); } });
  const copy = () => navigator.clipboard.writeText(asText(visible())).then(() => toast('Copied.'), () => toast(DENIED));
  const visible = () => log.shown(filter, paused ?? log.count, Infinity).rows;
  function paint(force = false) {
    if (element.hidden || (!force && painted === log.count && paused === null)) { return; }
    painted = log.count;
    const { rows, hidden } = log.shown(filter, paused ?? log.count), end = table.scrollHeight - table.scrollTop - table.clientHeight < 30;
    table.show(rows, (row) => row.id);
    if (end && paused === null) table.scrollTop = table.scrollHeight;   // follows, unless somebody looks back
    foot.textContent = !midiActive() && log.count === 0 ? '' : log.count === 0 ? 'Play a key or turn a knob.'
      : [`${many(log.count)} messages`, ...(hidden ? [`${many(hidden)} not shown by the filter`] : []), ...(paused === null ? [] : [`${many(log.count - paused)} new`])].join(', ');
  }
  const element = el('div', { className: 'mc-panel mc-monitor' }, [
    el('div', { className: 'mc-toolbar' }, [
      pause, button('Clear', () => { log.clear(); paused = null; pause.show({ text: 'Pause', glyph: 'pause', lit: false }); paint(true); }), device,
      choiceBox('Channel', [[0, 'All channels'], ...Array.from({ length: 16 }, (_, i) => [i + 1, `Channel ${i + 1}`])], 0, (v) => { filter.channel = Number(v); paint(true); }),
      choiceBox('Type', [['', 'All types'], ...TYPE_NAMES], '', (v) => { filter.kind = v; paint(true); }),
      switchBox('Clock and display', false, (v) => { filter.clock = v; paint(true); }, ' Clock and display'), search,
      el('i', { className: 'mc-space' }), button('Copy', copy, 'The rows of the filter, as text'),
      button('Export…', () => savePreset('midi-monitor.tsv', asText(visible())), 'The rows of the filter, as a file with tabs'),
    ]), message, table, foot,
  ]);
  const stop = onMidiRaw((port, bytes, out) => {
    const name = deviceLabel(port);
    log.add(rowOf(log.count, (performance.now() - started) / 1000, name, bytes, out, player.settings.bendRange));
    if (!names.has(name)) { names.add(name); device.append(el('option', { value: name, textContent: name })); }
  });
  const timer = setInterval(paint, PAINT_MS);
  // MIDI in that is switched on here goes off again with the tab
  const listen = async (act) => {
    try {
      await act();
      if (closed) { setMidi(false, false).catch(() => {}); return; }   // the browser answered after the tab was closed
      own = true; message.clear(); paint(true);
    } catch (error) { const [words, again] = midiAgain(); if (!closed) message.show('error', error.message, { action: words, act: () => listen(again) }); }
  };
  const offer = () => {
    if (midiActive()) { message.clear(); return; }
    if (!midiCan()) message.show('info', 'This browser has no MIDI. Chrome and Edge have it.');
    else if (midiElsewhere()) message.show('info', 'MIDI in is used by another tab.', { action: 'Use it here', act: () => listen(midiAgain()[1]) });
    else message.show('info', 'MIDI in is off. The browser can ask for permission.', { action: 'Listen', act: () => listen(() => setMidi(true, false)) });
  };
  const stopState = onMidiState(offer);
  offer(); paint(true);
  return { element, dispose() { closed = true; clearInterval(timer); stop(); stopState(); if (own) setMidi(false, false).catch(() => {}); } };
}
