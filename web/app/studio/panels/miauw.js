// The Miauw window: the cat on top, pages (Cat, Movement, Sound) with their sections, knobs, sliders, choices and toggles, a pad for meow and resonance in the Mouth
// section, a preset picker and "Remove my settings". Every change goes through the same edit path as the other windows (one change, one undo step). @ample:miauw

import { el } from '../../ui.js';
import { registerStudioPanel } from './registry.js';
import { knob } from '../knob.js';
import { selector } from '../selector.js';
import { drawCat } from '../../miauw-avatar.js';
import { PAGES, PRESETS, avatarValues, controlOf, lineValue, padLines, paramById, presetChanges, presetOf, readAll, removeLines } from '../../../lib/miauw-model.mjs';

const decimalsOf = (p) => (p.step === 1 ? 0 : p.max - p.min <= 1 ? 2 : 2);

function miauwPanel(context) {
  const root = el('section', { className: 'studio-effect-panel studio-miauw-panel', 'aria-label': 'Miauw' });
  const values = readAll(context.params);
  const send = (lines) => {
    for (const l of lines) { if (l.remove) delete context.params[l.name]; else context.params[l.name] = l.value; }
    if (context.commitMany) return context.commitMany(lines);
    return lines.forEach((l) => context.commit(l.name, l.value));
  };
  const refresh = () => { Object.assign(values, readAll(context.params)); repaintCat(); presets.value = presetOf(context.params); };

  // the cat on top: it shows its mouth for the meow of the block while it is held open
  const stage = el('div', { className: 'llama-stage miauw-stage' });
  const canvas = el('canvas', { className: 'miauw-canvas', width: 360, height: 400, 'aria-label': 'The cat of this block' });
  canvas.style.cssText = 'width:150px;height:166px';
  stage.append(canvas);
  let open = false;
  const repaintCat = () => {
    const ctx = canvas.getContext('2d');
    ctx.setTransform(2.4, 0, 0, 2.4, 0, 0); ctx.clearRect(0, 0, 150, 166);
    drawCat(ctx, { x: 0, y: 0, width: 150, height: 166 }, avatarValues(open ? { singing: true, level: 0.7, mouth: values.meow, pitch: 60, vibrato: 0 } : { singing: false }, open ? 0 : 1));
  };
  stage.onpointerdown = () => { open = true; repaintCat(); const up = () => { open = false; repaintCat(); window.removeEventListener('pointerup', up); }; window.addEventListener('pointerup', up); };
  stage.title = 'Hold to open its mouth';

  const control = (id) => {
    const p = paramById(id), kind = controlOf(p), disabled = Boolean(context.readOnly);
    const label = p.name, wrap = el('div', { className: 'studio-panel-control miauw-control', title: p.doc || '' });
    const commit = (v) => send([{ name: id, value: lineValue(p, v) }]);
    if (kind === 'choice') {
      const choices = p.labels.map((l, i) => ({ value: String(i), label: l }));
      const pick = selector({ label, value: String(Math.round(values[id])), choices, disabled, onCommit: (v) => { values[id] = Number(v); commit(v); repaintCat(); } });
      wrap.append(el('label', {}, [el('span', { textContent: label }), pick]));
    } else if (kind === 'toggle') {
      const box = el('input', { type: 'checkbox', checked: values[id] >= 0.5, disabled, 'aria-label': label });
      box.onchange = () => { values[id] = box.checked ? 1 : 0; commit(values[id]); };
      wrap.append(el('label', {}, [el('span', { textContent: label }), box]));
    } else if (kind === 'slider') {
      const input = el('input', { type: 'range', min: String(p.min), max: String(p.max), step: String(p.step || (p.max - p.min) / 200), value: String(values[id]), disabled, 'aria-label': label });
      const shown = el('output', { textContent: `${Number(values[id].toFixed(2))}${p.unit ? ' ' + p.unit : ''}` });
      input.oninput = () => { values[id] = Number(input.value); shown.textContent = `${Number(values[id].toFixed(2))}${p.unit ? ' ' + p.unit : ''}`; context.params[id] = lineValue(p, values[id]); };
      input.onchange = () => { values[id] = Number(input.value); commit(values[id]); };
      wrap.append(el('label', {}, [el('span', { textContent: label }), input, shown]));
    } else {
      wrap.append(knob({ label, value: values[id], min: p.min, max: p.max, unit: p.unit || '', size: 58, decimals: decimalsOf(p), step: p.step || 0, disabled,
        onPreview: (next) => { values[id] = next; context.params[id] = lineValue(p, next); repaintCat(); },
        onCommit: (next) => { values[id] = next; commit(next); repaintCat(); } }));
    }
    return wrap;
  };

  // the pad: left to right the first value (meow), bottom to top the second (resonance)
  const pad = (ids) => {
    const [px, py] = ids.map(paramById);
    const dot = el('i', { className: 'llama-pad-dot' });
    // the three labels sit in separate corners like the native pad: still (top left), meow (top right), resonance (bottom left)
    const corner = (text, style) => el('span', { className: 'llama-pad-axis', textContent: text, style });
    const axis = [corner('still', ''), corner(`${px.name.toLowerCase()} →`, 'left:auto;right:6px'), corner(`${py.name.toLowerCase()} ↑`, 'top:auto;bottom:4px')];
    const box = el('div', { className: 'llama-pad miauw-pad', role: 'slider', tabIndex: 0,
      'aria-label': `${px.name} (left to right) and ${py.name} (bottom to top)` }, [...axis, dot]);
    const frac = (p) => (values[p.id] - p.min) / (p.max - p.min);
    const place = () => { dot.style.left = `${frac(px) * 100}%`; dot.style.top = `${(1 - frac(py)) * 100}%`; };
    place();
    let down = false;
    const at = (e) => {
      const r = box.getBoundingClientRect();
      return { x: Math.min(1, Math.max(0, (e.clientX - r.left) / r.width)), y: Math.min(1, Math.max(0, 1 - (e.clientY - r.top) / r.height)) };
    };
    const set = (e, commit) => {
      const q = at(e), lines = padLines(px, py, q.x, q.y);
      values[px.id] = px.min + q.x * (px.max - px.min); values[py.id] = py.min + q.y * (py.max - py.min);
      place(); repaintCat();
      if (commit) send(lines); else for (const l of lines) context.params[l.name] = l.value;
    };
    if (!context.readOnly) {
      box.onpointerdown = (e) => { down = true; box.setPointerCapture(e.pointerId); set(e, false); };
      box.onpointermove = (e) => { if (down) set(e, false); };
      box.onpointerup = (e) => { if (!down) return; down = false; set(e, true); };
    }
    return box;
  };

  const pages = el('div', { className: 'miauw-pages' });
  const tabs = el('div', { className: 'llama-modes miauw-tabs', role: 'tablist' });
  let current = 0;
  const showPage = () => {
    [...tabs.children].forEach((b, i) => b.setAttribute('aria-selected', String(i === current)));
    pages.replaceChildren(...PAGES[current].sections.map((s) => el('fieldset', { className: 'miauw-section' }, [
      el('legend', { textContent: s.title }),
      ...(s.pad ? [pad(s.pad)] : []),
      el('div', { className: 'llama-knobs' }, s.params.map(control)),
    ])));
  };
  PAGES.forEach((page, i) => tabs.append(el('button', { type: 'button', role: 'tab', textContent: page.title, onclick: () => { current = i; showPage(); } })));

  // presets: a preset writes its values as lines; "(none)" removes the cat's lines
  const choices = [...PRESETS.map((p) => ({ value: p.name, label: p.name })), { value: '(none)', label: '(none)' }];
  const presets = selector({ label: 'Preset', value: presetOf(context.params), choices, disabled: Boolean(context.readOnly), onCommit: (v) => {
    send(v === '(none)' ? removeLines(context.params) : presetChanges(context.params, PRESETS.find((x) => x.name === v)));
    refresh(); showPage();
  } });
  const clear = el('button', { type: 'button', textContent: 'Remove my settings', disabled: Boolean(context.readOnly),
    title: 'Remove every line the cat has in this block, so it plays with its own defaults (one undo step)',
    onclick: () => { send(removeLines(context.params)); refresh(); showPage(); } });
  const bar = el('div', { className: 'llama-bar' }, [el('label', {}, [el('span', { textContent: 'Preset' }), presets]), clear]);

  root.append(stage, el('div', { className: 'llama-controls' }, [bar, tabs, pages]));
  showPage(); repaintCat();
  return root;
}

registerStudioPanel('miauw', miauwPanel);
