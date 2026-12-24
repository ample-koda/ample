// The synth 2.0 editor (ID06 c): presets, add and remove sections, the curves of the envelopes, LFOs and filters, the modulation matrix as a table and a box for
// every option. Text stays the source: an option is one section edit (commit of "<section path>.<option>"), a preset, an add or a remove is one text change.
// A synth without sections gives no panel here, so the generic parameter list of the 1.x synth stays. A sampler with sections has the same panel, without the patches.
import { S, applyText } from '../../store.js';
import { el, toast } from '../../ui.js';
import { curveValue } from '../../knob-tape.js';
import {
  PRESETS, MATRIX_COLUMNS, addNested, addSection, applyPreset, blockSections, envelopeCurve, filterDb, lfoLevel, newSectionsOf, number, optionNames, removeSection,
  shownOptions,
} from '../../../lib/synth-editing.mjs';
import { plot, svg } from './helpers.js';
import { sectionCurve } from '../../../lib/automation-model.mjs';
import { firstCurveValue, isChannelCurve } from '../../../lib/mix-channels.mjs';
import { knob } from '../knob.js';
import { registerStudioPanel } from './registry.js';

const headerOf = (block) => S.doc?.blocks.find((b) => b.name === block)?.line;
const linesOf = () => String(S.doc?.text ?? '').split(/\r?\n/);
const valueOf = (section, name) => [...section.params].reverse().find((p) => p.name === name)?.value ?? '';

// the points of a curve in the 520 x 220 plot
function curvePoints(section) {
  const w = 480, h = 180, x0 = 20, y0 = 20, at = (x, y) => `${x0 + x * w},${y0 + (1 - y) * h}`;
  if (section.kind === 'env' || section.kind === 'amp') {
    const sustain = number(valueOf(section, 'sustain'), 80) / 100;
    return envelopeCurve(number(valueOf(section, 'attack'), 5), number(valueOf(section, 'decay'), 300), sustain, number(valueOf(section, 'release'), 200)).map(([x, y]) => at(x, y));
  }
  if (section.kind === 'lfo') {
    const shape = valueOf(section, 'shape') || 'sine';
    return Array.from({ length: 121 }, (_, i) => at(i / 120, lfoLevel(shape, (2 * i) / 120)));
  }
  if (section.kind === 'filter') {
    const type = valueOf(section, 'type') || 'lowpass', cutoff = number(valueOf(section, 'cutoff'), 2000), resonance = number(valueOf(section, 'resonance'), 10) / 100;
    return Array.from({ length: 121 }, (_, i) => at(i / 120, (Math.min(18, Math.max(-48, filterDb(type, cutoff, resonance, 20 * 1000 ** (i / 120)))) + 48) / 66));
  }
  return null;
}

function optionBox(context, section, p, refresh) {
  const path = `${section.path}.${p.name}`, range = context.block ? sectionCurve(context.type, path) : null;
  if (range) {
    // an option that can follow a curve is a knob with the menu of every control; a recording keeps its movement
    const spec = S.tpl?.[context.type]?.sections?.find((s) => s.kind === section.kind)?.options?.find((o) => o.name === p.name), curve = isChannelCurve(p.value);
    const standard = number(spec?.default, range.min), value = curve ? Number(firstCurveValue(p.value)) : p.value ? number(p.value, standard) : standard;
    const target = { block: context.block, name: path };
    return knob({ label: p.name, value, min: range.min, max: range.max, unit: range.unit, scale: range.log ? 'log' : 'linear', decimals: range.unit === 'Hz' ? 0 : 2,
      disabled: context.readOnly, defaultValue: standard, learn: target,
      format: curve ? (v) => (curveValue(target) === null ? 'curve' : `${v} ${range.unit}`) : undefined,
      onCommit: (next) => Promise.resolve(context.commit(path, `${next}${range.unit ? ` ${range.unit}` : ''}`)).then(refresh) });
  }
  const input = el('input', { value: p.value, disabled: context.readOnly, 'aria-label': `${p.name} of ${section.path}` });
  let sent = p.value;
  const send = () => {
    const text = input.value.trim();
    if (!text || text === sent) return;
    sent = text;
    Promise.resolve(context.commit(`${section.path}.${p.name}`, text)).then(refresh);
  };
  input.onchange = send;
  input.onkeydown = (event) => { if (event.key === 'Enter') send(); };
  return el('label', { className: 'synth-option' }, [el('span', { textContent: p.name }), input]);
}

// the options the template knows and the card does not show yet: picking one adds an empty box for it (twin of OptionCard.Picker)
function optionPicker(context, section, names, added, refresh) {
  const pick = el('select', { 'aria-label': `Add an option to ${section.path}`, disabled: context.readOnly },
    [el('option', { value: '', textContent: 'Add option' }), ...names.map((n) => el('option', { value: n, textContent: n }))]);
  pick.onchange = () => { if (pick.value) { added.add(pick.value); refresh(); } };
  return pick;
}

function sectionCard(context, section, lines, header, refresh, spec, extra) {
  const card = el('section', { className: 'studio-live-panel synth-section', 'aria-label': `Section ${section.path}` }, [el('h4', { textContent: section.path })]);
  const points = curvePoints(section);
  if (points) card.append(plot(`Curve of ${section.path}`, (graph) => graph.append(svg('polyline', { points: points.join(' '), class: 'studio-graph-curve' }))));
  // the written options, the usual ones of the kind and the ones added with the picker; an empty box is an option the song does not write (type a value to add it)
  if (!extra.has(section.path)) extra.set(section.path, new Set());
  const added = extra.get(section.path), shown = shownOptions(section, spec, added);
  card.append(el('div', { className: 'studio-eq-controls' }, shown.map((name) => optionBox(context, section, { name, value: valueOf(section, name) }, refresh))));
  const rest = optionNames(section, spec).filter((n) => !shown.includes(n));
  if (rest.length) card.append(optionPicker(context, section, rest, added, refresh));
  const remove = el('button', { type: 'button', textContent: `Remove ${section.path}`, disabled: context.readOnly });
  remove.onclick = () => change(removeSection(lines, header, section.path), refresh);
  card.append(remove);
  for (const kind of (spec?.sections ?? []).map((x) => x.kind).filter((k) => section.sections.every((c) => c.kind !== k))) {
    const nested = el('button', { type: 'button', textContent: `+ ${kind}`, disabled: context.readOnly, 'aria-label': `Add ${kind} to ${section.path}` });
    nested.onclick = () => change(addNested(lines, header, section.path, kind), refresh);
    card.append(nested);
  }
  section.sections.forEach((child) => card.append(sectionCard(context, child, lines, header, refresh, spec?.sections?.find((x) => x.kind === child.kind), extra)));
  return card;
}

async function change(result, refresh) {
  if (result.error) { toast(result.error); return; }
  if (await applyText(result.lines.join('\n'))) refresh();
}

function matrix(context, mods, lines, header, refresh, modSpec) {
  const names = MATRIX_COLUMNS;
  const head = el('tr', {}, [el('th', { textContent: 'slot' }), ...names.map((n) => el('th', { textContent: n })), el('th')]);
  const rows = mods.map((slot) => {
    const cells = names.map((n) => el('td', {}, [optionBox(context, slot, { name: n, value: valueOf(slot, n) }, refresh).querySelector('input')]));
    const remove = el('button', { type: 'button', textContent: 'Remove', disabled: context.readOnly, 'aria-label': `Remove ${slot.path}` });
    remove.onclick = () => change(removeSection(lines, header, slot.path), refresh);
    return el('tr', {}, [el('td', { textContent: slot.path }), ...cells, el('td', {}, [remove])]);
  });
  // the options of a slot the table has no column for (curve, smooth and the rest), written or not
  const more = mods.map((slot) => {
    const boxes = optionNames(slot, modSpec).filter((n) => !names.includes(n)).map((name) => optionBox(context, slot, { name, value: valueOf(slot, name) }, refresh));
    return boxes.length ? el('div', { className: 'studio-eq-controls', 'aria-label': `${slot.path} more options` }, [el('span', { textContent: slot.path }), ...boxes]) : null;
  }).filter(Boolean);
  return el('section', { className: 'studio-live-panel synth-matrix', 'aria-label': 'Modulation matrix' },
    [el('h4', { textContent: 'Modulation matrix' }), el('table', {}, [head, ...rows]), ...more]);
}

function sectionsPanel(context, type) {
  const lines = linesOf(), header = headerOf(context.block);
  if (header === undefined || !blockSections(lines, header).length) return null;
  const panel = el('section', { className: 'studio-live-panel synth-controls', 'aria-label': type === 'sampler' ? 'Sampler' : 'Synth' });
  const extra = new Map();   // per section path, the options added with the picker (kept while the panel is open)
  const draw = () => {
    const specs = S.tpl?.[type]?.sections ?? [], specOf = (kind) => specs.find((x) => x.kind === kind);
    const now = linesOf(), at = headerOf(context.block);
    panel.replaceChildren();
    if (at === undefined) { panel.append(el('p', { className: 'note', textContent: 'The block is not in the song.' })); return; }
    const sections = blockSections(now, at);
    const preset = el('select', { 'aria-label': 'Patch preset', disabled: context.readOnly }, Object.keys(PRESETS).map((p) => el('option', { value: p, textContent: p })));
    const use = el('button', { type: 'button', textContent: 'Use preset', disabled: context.readOnly, title: 'Replaces the sections of the block with the chosen patch.' });
    use.onclick = () => change(applyPreset(now, at, preset.value), draw);
    const kind = el('select', { 'aria-label': 'Kind of section', disabled: context.readOnly }, Object.keys(newSectionsOf(now, at)).map((k) => el('option', { value: k, textContent: k })));
    const add = el('button', { type: 'button', textContent: 'Add section', disabled: context.readOnly, title: 'Adds a section of the chosen kind after the last one.' });
    add.onclick = () => change(addSection(now, at, kind.value), draw);
    panel.append(el('div', { className: 'studio-eq-controls' }, type === 'synth' ? [preset, use, kind, add] : [kind, add]));
    sections.filter((s) => s.kind !== 'mod').forEach((s) => panel.append(sectionCard(context, s, now, at, draw, specOf(s.kind), extra)));
    const mods = sections.filter((s) => s.kind === 'mod');
    if (mods.length) panel.append(matrix(context, mods, now, at, draw, specOf('mod')));
  };
  draw();
  panel.onpointerdown = (event) => event.stopPropagation();
  panel.onclick = (event) => event.stopPropagation();
  return panel;
}

export const synthPanel = (context) => sectionsPanel(context, 'synth');
export const samplerPanel = (context) => sectionsPanel(context, 'sampler');

registerStudioPanel('synth', synthPanel);
registerStudioPanel('sampler', samplerPanel);
