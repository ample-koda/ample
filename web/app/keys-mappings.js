// The tab Mappings of the keyboard dock (M25, contract part 8): every control that works something, what it does and how, learning an action, and presets. @ample:midi-learn
import { el, showMenu, forPointer } from './ui.js';
import { flat, tplOf } from './store.js';
import { mappings } from './midi-learn.js';
import { COMMAND_NAMES } from './midi-commands.js';
import { bindingsList, clearBinding, onBindingsChange } from './performance-input.js';
import { loadedText, readPreset, writeMappings } from '../lib/midi-presets.mjs';
import { dataTable } from './controls/data-table.js';
import { choiceBox, fieldRow, switchBox } from './controls/field-row.js';
import { segmentedChoice } from './controls/segmented-choice.js';
import { stateButton } from './controls/state-button.js';
import { unitField } from './controls/unit-field.js';
import { UNDO_MS, inlineMessage } from './controls/inline-message.js';
import { openPreset, savePreset } from './midi-preset-files.js';
import { denormalize, normalize } from '../lib/studio-math.js';

export const KNOB_TYPES = [['absolute', 'Absolute'], ['relative64', 'Relative (64)'], ['twos', "Relative (two's complement)"], ['signbit', 'Relative (sign bit)']];
export const TAKEOVER_NAMES = [['pickup', 'Pick up'], ['scale', 'Scale'], ['direct', 'Jump']];
const SCOPES = [['project', 'Project', 'Kept in this project'], ['global', 'Global', 'Kept with you, for every project']];
const SHOWS = [['all', 'All'], ['project', 'This project'], ['global', 'Global'], ['perform', 'Perform']];
const PRESSES = [['toggle', 'Toggle', 'Each press switches'], ['momentary', 'Momentary', 'Only while it is held']];
const LEARN_TIP = 'Then click the knob to map, and turn a control', NONE = forPointer('No mappings. Right-click a knob and choose MIDI Learn, or press MIDI Learn here and click a knob.');
const TAKEOVER_TIP = 'When the knob stands elsewhere: Pick up waits until it is there, Scale moves in proportion, Jump goes there at once';
const button = (text, onclick, title = '') => el('button', { type: 'button', className: 'mc-button', textContent: text, title, onclick });

/** The parameter of a mapping: { node, spec } with the block and the template, or null when the song has not got it. */
function parameterOf({ block, name }) {
  const node = flat().nodes.find((one) => one.id === block || one.title === block), spec = node && tplOf(node)?.parameters?.find((one) => one.name === name);
  return node ? { node, spec } : null;
}
/** A place of the parameter (0 to 1) in its unit. */
function inUnit(spec, place) {
  if (!spec || !(spec.max > spec.min)) return `${Math.round(place * 100)} %`;
  const value = denormalize(place, spec.min, spec.max, spec.min > 0 && spec.max / spec.min >= 50 ? 'log' : 'linear');
  return `${Math.abs(value) >= 100 ? Math.round(value) : Math.round(value * 100) / 100}${spec.unit ? ` ${spec.unit}` : ''}`;
}

export function mappingsTab() {
  const message = inlineMessage(), details = el('div', { className: 'mc-details' }), empty = el('p', { className: 'mc-note mc-empty' });
  let show = 'all', find = '', last = null;
  const learn = stateButton('MIDI Learn', { glyph: 'learn', primary: true, tip: LEARN_TIP, onClick: () => {
    if (mappings.phase === 'waiting') mappings.cancel(); else mappings.pick();
  } });
  const actions = button('Map an action ▾', (event) => {
    event.stopPropagation();   // a click on the page closes a menu
    const box = actions.getBoundingClientRect(), knob = (i) => ({ label: `Knob ${i} of the chosen block`, fn: () => mappings.learn({ chosen: i }) });
    showMenu(box.left, box.bottom, [...Object.entries(COMMAND_NAMES).map(([command, label]) => ({ label, fn: () => mappings.learn({ command }) })), ...[1, 2, 3, 4, 5, 6, 7, 8].map(knob)]);
  }, 'Play, Stop, Record and others, and the knobs of the chosen block');
  const rows = () => {
    const learned = mappings.list().map((one) => ({ ...one, id: `${one.scope} ${one.key}` }));
    const doing = (what) => (what.kind === 'stop' ? 'Stop all' : `${what.kind} ${what.id ?? ''}`.trim());
    const perform = bindingsList().map((one) => ({
      id: `perform ${JSON.stringify(one.source)}`, scope: 'perform', control: one.label, label: one.label, device: '', does: `${doing(one.action)} (Perform)`,
      source: one.source, place: null, text: null, target: {} }));
    const words = find.toLowerCase();
    return [...learned, ...perform].filter((one) => (show === 'all' || one.scope === show) && (!words || `${one.label} ${one.device} ${one.does}`.toLowerCase().includes(words)));
  };
  const missing = (row) => (row.target.block && !parameterOf(row.target) ? `${row.target.block} is not in this song` : '');
  const valueOf = (row) => {
    if (row.target.chosen) return row.text ?? '-';
    if (!row.target.block) return '-';
    const found = parameterOf(row.target);   // where the parameter stands, not where the control does
    return row.place !== null ? inUnit(found?.spec, row.place) : String(found?.node.params?.[row.target.name] ?? found?.spec?.default ?? '-');
  };
  const rangeOf = (row) => {
    if (row.scope === 'perform' || row.target.command || row.target.press) return row.target.press === 'momentary' ? 'Momentary' : 'Toggle';
    const spec = row.target.block ? parameterOf(row.target)?.spec : null, low = inUnit(spec, row.target.min ?? 0), high = inUnit(spec, row.target.max ?? 1);
    return `${low} to ${high}${row.target.invert ? ', inverted' : ''}`;
  };
  function remove(row) {
    if (row.scope === 'perform') { clearBinding(row.source); return; }
    const undo = mappings.remove(row.scope, row.key);
    message.show('done', `Mapping of ${row.control} removed.`, { action: 'Undo', act: undo, until: UNDO_MS });
  }
  const deviceOf = (row) => (!row.device ? 'Any' : `${row.device}${mappings.deviceThere(row.device) ? '' : ' (Not connected)'}`);
  const removerOf = (row) => {   // one button per row: a row that is painted again keeps the focus
    if (!removers.has(row.id)) removers.set(row.id, button('×', () => remove(rowsNow.get(row.id)), `Remove the mapping of ${row.label}`));
    return removers.get(row.id);
  };
  const table = dataTable('MIDI Mappings', [
    { head: 'Control', width: 130, cell: (row) => row.label }, { head: 'Device', width: 150, cell: deviceOf },
    { head: 'Does', width: 190, cell: (row) => missing(row) || row.does }, { head: 'Value', width: 80, number: true, cell: valueOf }, { head: 'Range', width: 140, cell: rangeOf },
    { head: '', width: 40, cell: removerOf, title: () => 'Remove' },
  ], { onChoose: (row) => { last = row?.id ?? null; paintDetails(); } });
  const removers = new Map();
  let rowsNow = new Map();
  function paintDetails() {
    const row = rowsNow.get(last);
    if (!row || row.scope === 'perform') { details.replaceChildren(); return; }
    const { target, scope, key } = row, change = (patch) => mappings.change(scope, key, patch), spec = target.block ? parameterOf(target)?.spec : null, isNote = key.startsWith('n:');
    const log = spec?.min > 0 && spec.max / spec.min >= 50 ? 'log' : 'linear', ranged = spec && spec.max > spec.min;
    const place = (value) => (ranged ? normalize(value, spec.min, spec.max, log) : value / 100), value = (at) => (ranged ? denormalize(at, spec.min, spec.max, log) : at * 100);
    const unit = { min: ranged ? spec.min : 0, max: ranged ? spec.max : 100, unit: ranged ? spec.unit ?? '' : '%', decimals: 2 }, limit = (name, at, field) => {
      const box = unitField(name, unit, Number(value(at).toFixed(2)), (v) => {
        const next = place(v), other = field === 'min' ? target.max ?? 1 : target.min ?? 0;
        if (field === 'min' ? next >= other : next <= other) { message.show('warning', 'Min has to be below max.', { until: 4000 }); box.value = Number(value(at).toFixed(2)); return; }
        change({ [field]: next });
      });
      return fieldRow(name, box);
    };
    const press = isNote || target.command || target.press, knob = !press;
    details.replaceChildren(
      ...(knob ? [
        fieldRow('Knob type', choiceBox('Knob type', KNOB_TYPES, target.encoding ?? 'absolute', (encoding) => change({ encoding }), 'Absolute sends its position, Relative sends steps')),
        fieldRow('Takeover', choiceBox('Takeover', TAKEOVER_NAMES, target.takeover ?? 'pickup', (takeover) => change({ takeover }), TAKEOVER_TIP)),
      ] : [fieldRow('Press', segmentedChoice('Press', PRESSES, target.press ?? 'toggle', (v) => change({ press: v })))]),
      ...(target.command ? [] : [
        limit('Min', target.min ?? 0, 'min'), limit('Max', target.max ?? 1, 'max'),
        fieldRow('Invert', switchBox('Invert', target.invert === true, (invert) => change({ invert }))),
      ]),
      ...(target.block ? [] : [fieldRow('Scope', segmentedChoice('Scope', SCOPES, scope, (to) => { if (to !== scope) { last = `${to} ${key}`; mappings.move(scope, key); } }))]),
    );
  }
  let painted = '';
  function paint() {
    const list = rows(), waits = ['waiting', 'heard', 'conflict'].includes(mappings.phase);
    rowsNow = new Map(list.map((row) => [row.id, row]));
    for (const id of [...removers.keys()]) if (!rowsNow.has(id)) removers.delete(id);
    learn.show({ text: waits ? 'Turn a control' : mappings.picking ? 'Click a knob' : 'MIDI Learn', lit: waits || mappings.picking });
    table.show(list, (row) => row.id);
    table.hidden = !list.length; empty.hidden = list.length > 0;
    empty.textContent = find || show !== 'all' ? 'No mapping here.' : NONE;
    const now = JSON.stringify([last, rowsNow.get(last)?.target, rowsNow.get(last)?.scope]);
    if (now !== painted) { painted = now; paintDetails(); }
  }
  const search = el('input', { type: 'search', 'aria-label': 'Search', placeholder: 'Search', oninput: () => { find = search.value; paint(); } });
  const load = async () => {
    const text = await openPreset();
    if (text === null) return;
    const preset = readPreset(text);
    if (preset.kind !== 'mappings') { message.show('error', preset.error === 'newer version' ? 'This preset is of a newer AMPLE.' : 'This is no mapping preset of AMPLE.'); return; }
    const used = mappings.load(preset.items);
    message.show('done', `${loadedText(used, preset.total, 'mappings')}${preset.device && !mappings.deviceThere(preset.device) ? ` Made for ${preset.device}.` : ''}`);
  };
  const save = () => {
    const items = mappings.list().filter((one) => one.scope === 'project').map(({ key, target: { device: _, ...target } }) => ({ control: key, ...target }));
    savePreset('mappings.json', writeMappings({ name: 'Mappings', device: mappings.list().find((one) => one.device)?.device ?? '', items }));
  };
  const clear = () => {
    const count = mappings.list().filter((one) => one.scope === 'project').length;
    if (!count) return;
    message.show('warning', `Remove ${count} ${count === 1 ? 'mapping' : 'mappings'} of this project?`, { action: 'Remove', act: () => {
      const undo = mappings.clear('project');
      message.show('done', 'The mappings are removed.', { action: 'Undo', act: undo, until: UNDO_MS });
    }, cancel: true });
  };
  const shows = choiceBox('Show', SHOWS, show, (v) => { show = v; paint(); });
  const element = el('div', { className: 'mc-panel mc-mappings' }, [
    el('div', { className: 'mc-toolbar' }, [learn, actions, shows, search, el('i', { className: 'mc-space' }), button('Load preset', load), button('Save preset', save), button('Remove all', clear)]),
    message, empty, table, details,
  ]);
  let frame = 0;
  const soon = () => { if (!frame && !element.hidden) frame = requestAnimationFrame(() => { frame = 0; paint(); }); };   // a knob that turns sends more than a page can show
  const stops = [mappings.onChange(paint), mappings.onMove(soon), onBindingsChange(paint)];
  paint();
  const open = ({ scope, key }) => { show = 'all'; shows.value = 'all'; find = search.value = ''; last = `${scope} ${key}`; paint(); table.chosen = last; };
  return { element, paint, open, showPerform() { show = shows.value = 'perform'; paint(); },
    dispose() { cancelAnimationFrame(frame); stops.forEach((stop) => stop()); } };
}
