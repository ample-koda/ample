// The sections of the song as bands above the ruler of the Arrangement (and later the Playlist): a click selects the bars, a right click renames, moves
// to the chosen bars, or removes. They live in the view block of the song (`section "Drop" at 33 for 32`), so they change no sound. @ample:view-sections
import { el, showMenu, ask, toast } from './ui.js';
import { S, readOnly, sectionsOf, notify, viewEdits } from './store.js';
import { freshName, sectionAt } from '../lib/view-sections.mjs';

const colours = ['#5b8def', '#e0833a', '#4fae8b', '#b565d9', '#d9a441', '#d95f7a'];

async function askName(title, value) {
  const input = el('input', { type: 'text', value, 'aria-label': 'Name of the section' });
  const ok = await ask(title, 'The name shows above the ruler.', [{ label: 'Cancel', value: false }, { label: 'OK', value: true, primary: true }], [el('label', {}, [document.createTextNode('Name'), input])]);
  return ok ? input.value.trim() : null;
}

/** The menu for a section (index >= 0) or for the empty ruler (index -1); `bar` is the bar that was clicked. */
export function sectionMenu(event, bar, index) {
  const list = sectionsOf(), madeFrom = S.doc?.text;   // the place of a section counts for the song the menu was opened on
  const range = S.range;   // the bars chosen on the ruler, { firstBar, bars }
  const editable = !readOnly();
  const items = [];
  if (index >= 0) {
    const change = (to) => viewEdits([{ type: 'view.section-change', index, ...to }], { madeFrom });
    const rename = async () => { const name = await askName('Rename section', list[index].name); if (name) await change({ name }); };
    items.push({ label: 'Rename section...', fn: rename });
    if (range) items.push({ label: `Set to bars ${range.firstBar} to ${range.firstBar + range.bars - 1}`, fn: () => change({ at: range.firstBar, length: range.bars }) });
    items.push({ label: 'Remove section', danger: true, fn: () => viewEdits([{ type: 'view.section-remove', index }], { madeFrom }) });
  } else {
    const at = range ? range.firstBar : bar, length = range ? range.bars : 8;
    const add = async () => { const name = await askName('New section', freshName(list)); if (name) await viewEdits([{ type: 'view.section-add', name, at, length }]); };
    items.push({ label: `New section at bars ${at} to ${at + length - 1}...`, fn: add });
  }

  if (!editable) { toast('The song has errors: sections can be edited when they are fixed.'); return; }
  showMenu(event.clientX, event.clientY, items);
}

/** Draws the bands into a strip that lies over the ruler; `bw` is the width of a bar in pixels. */
export function drawSections(strip, axis) {
  strip.textContent = '';
  const list = sectionsOf();
  list.forEach((s, i) => {
    const band = el('div', { className: 'arr-section', title: `${s.name}: bars ${s.at} to ${s.at + s.length - 1}. Right click to rename, move or remove.`, role: 'button', tabIndex: 0, 'aria-label': `Section ${s.name}, bars ${s.at} to ${s.at + s.length - 1}`, textContent: s.name });
    band.style.left = `${axis.x(s.at)}px`;
    band.style.width = `${axis.width(s.at, s.length)}px`;
    band.style.setProperty('--section', colours[i % colours.length]);
    band.onpointerdown = (e) => e.stopPropagation();   // the ruler would start choosing bars (and capture the pointer) under it
    band.onclick = (e) => { e.stopPropagation(); S.range = { firstBar: s.at, bars: s.length }; notify(); };
    band.oncontextmenu = (e) => { e.preventDefault(); e.stopPropagation(); sectionMenu(e, s.at, i); };
    band.onkeydown = (e) => { if (e.key === 'Enter' || e.key === ' ' || e.key === 'ContextMenu') { e.preventDefault(); const r = band.getBoundingClientRect(); sectionMenu({ clientX: r.left, clientY: r.bottom }, s.at, i); } };
    strip.append(band);
  });
}

export { sectionAt };
