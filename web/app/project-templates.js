// The templates of a project: JSON files in its templates folder (so they travel with the project and its history). Saving some blocks of the song as a template, choosing which of their values become settings,
// and putting a template into a song at a bar, under free names. @ample:templates
import { api } from './api.js';
import { S, activeDoc, flat, notify, notifySelection, select, songEdits } from './store.js';
import { textEdits } from './text-edits.js';
import { ask, el, toast } from './ui.js';
import { openWindow } from './window.js';
import { play } from './player.js';
import { adjustableValues, blockRanges, firstBar, makeTemplate, readSettings, switchableBlocks, templateProblems } from '../lib/template-model.mjs';

const DIR = 'templates';

/** The templates of the project, by name. A file that is not a valid template is left out. */
export async function listProjectTemplates() {
  let tree;
  try { tree = await api.get(`/api/project/tree?path=${DIR}`); } catch { return []; }
  const out = [];
  for (const file of (tree.children || []).filter((c) => !c.isDir && c.name.endsWith('.json'))) {
    try {
      const template = JSON.parse((await api.get(`/api/file?path=${encodeURIComponent(file.path)}`)).text);
      if (!templateProblems(template).length) out.push({ ...template, path: file.path });
    } catch { /* not a template */ }
  }
  return out.sort((a, b) => a.name.localeCompare(b.name));
}

export const saveProjectTemplate = (template) => api.put('/api/file', { path: `${DIR}/${template.id}.json`, text: `${JSON.stringify(template, null, 2)}\n` });
export const deleteProjectTemplate = (path) => api.delete(`/api/project/file?path=${encodeURIComponent(path)}`);

// the settings of a template as an edit takes them
const settingsOf = (template) => readSettings(template).map((s) => ({ name: s.name, default: s.default, ...(s.off === null ? {} : { kind: 'switch', off: s.off }) }));
const isMaster = (b) => b.type === 'master';

/** Builds the template as a draft (its settings at their defaults, nothing added to the song) and plays one block of it (or its master). */
export async function listenTemplate(template, only) {
  const { text } = await textEdits(template.source, [{ type: 'template.fill', song: activeDoc()?.text ?? null, settings: settingsOf(template) }]);
  const report = await api.post('/api/build/text', { text, ...(only ? { only } : {}) });
  const take = only ? (report.blocks || []).find((b) => (b.block ?? b.Block) === only)?.takeId : report.masterTakeId;
  if (!take) throw new Error(only ? `${only} did not make any sound.` : 'This template has no master to listen to.');
  await play(take);
}

const changed = () => document.dispatchEvent(new CustomEvent('ample:templates-changed'));

/** The blocks that are selected on the board (real blocks, not the ports of a group). */
export function selectedBlockNames() {
  const real = new Set(flat().nodes.filter((n) => !n.proxy && !n.isGroup).map((n) => n.id));
  return [...(S.selSet ?? [])].filter((id) => real.has(id));
}

/** The window that saves the selected blocks as a template: a name, a note, tags, and which values become settings. */
export async function openSaveTemplate() {
  const names = selectedBlockNames();
  if (!names.length) { toast('Select the blocks first: a template is made from the blocks that are selected.'); return null; }
  const blocks = activeDoc().blocks.filter((b) => names.includes(b.name)), found = blocks.map((b) => b.name);
  const external = blocks.flatMap((b) => b.froms.filter((f) => !names.includes(f.block)).map((f) => ({ block: b.name, from: f.block })));
  let source;
  try { source = (await textEdits(activeDoc().text, [{ type: 'template.extract', blocks: found }])).text; } catch (error) { toast(error.message || String(error)); return null; }
  const values = adjustableValues(source);
  const name = el('input', { value: found.length === 1 ? found[0] : `${found[0]} and more`, 'aria-label': 'Template name' });
  const say = el('input', { placeholder: 'What it does, in a line', 'aria-label': 'Description' });
  const tags = el('input', { placeholder: 'tags, separated by commas', 'aria-label': 'Tags' });
  const rows = values.map((v) => {
    const box = el('input', { type: 'checkbox', 'aria-label': `Make ${v.param} of ${v.block} a setting` });
    const label = el('input', { value: v.param, 'aria-label': `Label of ${v.param} of ${v.block}`, disabled: true });
    box.onchange = () => { label.disabled = !box.checked; };
    return { v, box, label, node: el('div', { className: 'pt-row' }, [box, el('span', { textContent: `${v.block} · ${v.param} = ${v.value}` }), label]) };
  });
  // blocks that people may switch off when they use the template (a background tone, say): each gets an on/off setting that starts as it is now
  const switches = switchableBlocks(source).map((b) => {
    const box = el('input', { type: 'checkbox', 'aria-label': 'Let people switch ' + b.block + ' on or off' });
    const label = el('input', { value: b.block, 'aria-label': 'Label of the switch of ' + b.block, disabled: true });
    box.onchange = () => { label.disabled = !box.checked; };
    return { b, box, label, node: el('div', { className: 'pt-row' }, [box, el('span', { textContent: b.block + ' · now ' + (b.on ? 'on' : 'off') }), label]) };
  });
  let changedAnything = false;
  for (const input of [name, say, tags]) input.oninput = () => { changedAnything = true; };
  const content = el('div', { className: 'pt' }, [
    el('p', { className: 'pt-blocks', textContent: `Blocks: ${found.join(', ')}.` }),
    ...(external.length ? [el('p', { className: 'bw-warn', textContent: `${external.length} link${external.length === 1 ? '' : 's'} to blocks that are not selected are left out: ${[...new Set(external.map((e) => `${e.block} ← ${e.from}`))].join(', ')}.` })] : []),
    el('label', { className: 'bw-field' }, [el('span', { textContent: 'Name' }), name]),
    el('label', { className: 'bw-field' }, [el('span', { textContent: 'Description' }), say]),
    el('label', { className: 'bw-field' }, [el('span', { textContent: 'Tags' }), tags]),
    ...(switches.length ? [el('h4', { textContent: 'Blocks people may switch on or off', className: 'pt-h' }), el('div', { className: 'pt-list' }, switches.map((r) => r.node))] : []),
    ...(rows.length ? [el('h4', { textContent: 'Values that can be changed when the template is used', className: 'pt-h' }), el('div', { className: 'pt-list' }, rows.map((r) => r.node))] : []),
  ]);
  const save = async () => {
    if (!name.value.trim()) { toast('Give the template a name.'); return false; }
    const picks = rows.filter((r) => r.box.checked).map(({ v, label }) => ({ ...v, name: `${v.block}-${v.param}`.replace(/[^\w-]+/g, '-'), label: label.value.trim() || v.param }));
    const picked = switches.filter((r) => r.box.checked).map(({ b, label }) => ({ ...b, name: ('use-' + b.block).replace(/[^\w-]+/g, '-'), label: label.value.trim() || b.block }));
    const made = await textEdits(source, [{
      type: 'template.settings',
      values: picks.map(({ block, param, name: key }) => ({ block, param, name: key })), switches: picked.map(({ block, name: key }) => ({ block, name: key })),
    }]);
    const settings = [
      ...picks.map((p) => ({ name: p.name, label: p.label, default: p.value })),
      ...picked.map((p) => ({ name: p.name, label: p.label, kind: 'switch', off: ' disabled', default: p.on ? '' : ' disabled' })),
    ];
    const template = makeTemplate({
      name: name.value, say: say.value.trim(), tags: tags.value.split(',').map((t) => t.trim()).filter(Boolean), source: made.text, settings,
    });
    const existing = (await listProjectTemplates()).find((t) => t.id === template.id);
    if (existing && (await ask('Replace the template?', `A template named ${existing.name} exists in this project.`, [{ label: 'Cancel', value: false }, { label: 'Replace', value: true, primary: true }])) !== true) return false;
    await saveProjectTemplate(template);
    toast(`Saved the template ${template.name} in the ${DIR} folder.`);
    changed();
    return true;
  };
  return openWindow({
    id: 'save-template', title: 'Save as template', modal: true, resizable: true, width: 640, height: 600, content,
    dirty: () => changedAnything,
    question: { title: 'Save this template?', text: 'You filled in the template and did not save it yet.', discard: 'Do not save' },
    saveLabel: 'Save',
    save,
    buttons: [{ label: 'Cancel', value: 'cancel' }, { label: 'Save template', value: 'saved', primary: true, onclick: async () => (await save()) }],
  });
}

/** The window that puts a template into the song: where it starts, its settings, and the names the blocks will get. */
export function openInsertTemplate(template) {
  const start = el('input', { type: 'number', min: 1, value: firstBar(template.source), 'aria-label': 'Starts at bar' });
  const inputs = readSettings(template).map((s) => ({
    s,
    input: s.off === null ? el('input', { value: s.default, 'aria-label': s.label })
      : el('input', { type: 'checkbox', checked: s.on, role: 'switch', 'aria-label': s.label }),
  }));
  let touched = false;
  for (const x of [start, ...inputs.map((i) => i.input)]) x.oninput = () => { touched = true; };
  const content = el('div', { className: 'pt' }, [
    ...(template.say ? [el('p', { textContent: template.say })] : []),
    ...(template.tags?.length ? [el('div', { className: 'bw-chips' }, template.tags.map((t) => el('span', { className: 'tpl-chip', textContent: t })))] : []),
    el('label', { className: 'bw-field' }, [el('span', { textContent: 'Starts at bar' }), start]),
    ...inputs.map(({ s, input }) => {
      const label = el('span', { textContent: s.label });
      return el('label', { className: s.off === null ? 'bw-field' : 'bw-switch' }, s.off === null ? [label, input] : [input, label]);
    }),
    el('pre', { className: 'pt-source', textContent: template.source }),
  ]);
  const add = async () => {
    const values = Object.fromEntries(inputs.map(({ s, input }) => [s.name, s.off === null ? input.value : input.checked ? 'on' : 'off']));
    let master;
    if (blockRanges(template.source).some(isMaster) && activeDoc().blocks.some(isMaster)) {
      const why = 'The song already has a master. Link the template to it (the sound of the template goes into the master of the song), or add its master as well?';
      master = await ask('This template has a master', why, [
        { label: 'Cancel', value: false }, { label: 'Add its own master', value: 'add' }, { label: 'Link to the master of the song', value: 'link', primary: true, focus: true },
      ]);
      if (!master) return false;
    }
    const made = await songEdits([{
      type: 'template.insert', source: template.source, settings: settingsOf(template), values, at: Math.max(1, Math.trunc(Number(start.value)) || 1), master,
    }]);
    if (!made) return false;
    // the blocks that came in are selected, so they can be moved, grouped or deleted at once (a master that was linked to the song's own is not one of them)
    const added = made.selection?.names ?? [];
    if (added.length) { select(added[0]); for (const name of added.slice(1)) select(name, true); notifySelection(); notify(); }
    toast(`Added ${added.join(', ')}.`);
    return true;
  };
  return openWindow({
    id: 'insert-template', title: `Add: ${template.name}`, modal: true, resizable: true, width: 620, height: 560, content,
    dirty: () => touched,
    question: { title: 'Add this template to the song?', text: 'You changed its settings and did not add it yet.', discard: 'Do not add' },
    saveLabel: 'Add to song', save: add,
    buttons: [{ label: 'Cancel', value: 'cancel' }, { label: 'Add to song', value: 'added', primary: true, onclick: async () => (await add()) }],
  });
}

/**
 * Drag a template card into the song: while the button is down a preview of the blocks it would add (under the names they would get) hangs at the pointer and the board lights up when it is over it.
 * Let go over the board and the window with the settings opens, where adding can still be cancelled or confirmed. Let go elsewhere, or press Esc, and nothing happens.
 */
export function dragTemplate(template, start, card) {
  const board = () => document.querySelector('#cv');
  const over = (x, y) => { const r = board()?.getBoundingClientRect(); return !!r && x >= r.left && x <= r.right && y >= r.top && y <= r.bottom; };
  let ghost = null;
  const makeGhost = () => {
    const blocks = blockRanges(template.source);
    const names = blocks.map((b) => el('span', { textContent: b.name }));
    ghost = el('div', { className: 'tpl-drag', 'aria-hidden': 'true' }, [
      el('b', { textContent: `${template.name}: adds ${blocks.length} block${blocks.length === 1 ? '' : 's'}` }),
      ...blocks.slice(0, 8).map((b, i) => el('div', { className: 'tpl-drag-block' }, [names[i], el('small', { textContent: b.type })])),
      ...(blocks.length > 8 ? [el('small', { textContent: `and ${blocks.length - 8} more` })] : []),
      el('small', { className: 'tpl-drag-hint' }),
    ]);
    document.body.append(ghost);
    // the names they would get: the edit is tried on a copy of the text
    textEdits(activeDoc().text, [{ type: 'template.insert', source: template.source, settings: settingsOf(template), at: 1, master: 'add' }])
      .then(({ selection }) => names.forEach((label, i) => { label.textContent = selection?.names[i] ?? label.textContent; }), () => { /* the names of the template stay */ });
  };
  const place = (e) => {
    ghost.style.transform = `translate(${e.clientX + 14}px, ${e.clientY + 14}px)`;
    const on = over(e.clientX, e.clientY);
    ghost.classList.toggle('on', on);
    board()?.classList.toggle('tpl-drop', on);
    ghost.querySelector('.tpl-drag-hint').textContent = on ? 'Let go to add (you can still cancel)' : 'Drag it onto the board';
  };
  const stop = () => {
    document.removeEventListener('pointermove', move, true);
    document.removeEventListener('pointerup', up, true);
    document.removeEventListener('pointercancel', stop, true);
    document.removeEventListener('keydown', key, true);
    ghost?.remove();
    board()?.classList.remove('tpl-drop');
    card?.classList.remove('dragging');
  };
  const move = (e) => {
    if (!ghost) {
      if (Math.hypot(e.clientX - start.x, e.clientY - start.y) < 6) return;
      makeGhost();
      card?.classList.add('dragging');
    }
    e.preventDefault();
    place(e);
  };
  const up = (e) => {
    const wasDrag = !!ghost;
    const dropped = wasDrag && over(e.clientX, e.clientY);
    stop();
    if (wasDrag) card?.addEventListener('click', (ev) => ev.stopPropagation(), { capture: true, once: true });
    if (dropped) openInsertTemplate(template);
  };
  const key = (e) => { if (e.key === 'Escape') { e.stopPropagation(); stop(); } };
  document.addEventListener('pointermove', move, true);
  document.addEventListener('pointerup', up, true);
  document.addEventListener('pointercancel', stop, true);
  document.addEventListener('keydown', key, true);
}
