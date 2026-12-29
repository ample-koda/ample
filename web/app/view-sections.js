// The sections of the song as bands above the ruler of the Arrangement (and later the Playlist): a click selects the bars, a right click renames, moves
// to the chosen bars, or removes. They live in the view block of the song (`section "Drop" at 33 for 32`), so they change no sound. @ample:view-sections
import { el, ask } from './ui.js';
import { markThing, openView } from '../lib/view-menu.mjs';
import { S, readOnly, sectionsOf, notify, viewEdits } from './store.js';
import { freshName, sectionAt } from '../lib/view-sections.mjs';

const colours = ['#5b8def', '#e0833a', '#4fae8b', '#b565d9', '#d9a441', '#d95f7a'];

async function askName(title, value) {
  const input = el('input', { type: 'text', value, 'aria-label': 'Name of the section' });
  const ok = await ask(title, 'The name shows above the ruler.', [{ label: 'Cancel', value: false }, { label: 'OK', value: true, primary: true }], [el('label', {}, [document.createTextNode('Name'), input])]);
  return ok ? input.value.trim() : null;
}

/** The items of the menu of a section (index >= 0) or of the empty ruler (index -1); `bar` is the bar that was pressed. The plan `sections` puts them in order. */
export function sectionItems(bar, index) {
  const list = sectionsOf(), madeFrom = S.doc?.text;   // the place of a section counts for the song the menu was opened on
  const range = S.range;   // the bars chosen on the ruler, { firstBar, bars }
  if (index >= 0) {
    const change = (to) => viewEdits([{ type: 'view.section-change', index, ...to }], { madeFrom });
    const rename = async () => { const name = await askName('Rename section', list[index].name); if (name) await change({ name }); };
    return [
      { label: 'Rename…', edits: true, fn: rename },
      ...(range ? [{ label: `Set to bars ${range.firstBar} to ${range.firstBar + range.bars - 1}`, edits: true, fn: () => change({ at: range.firstBar, length: range.bars }) }] : []),
      { label: 'Delete', edits: true, danger: true, fn: () => viewEdits([{ type: 'view.section-remove', index }], { madeFrom }) },
    ];
  }
  const at = range ? range.firstBar : bar, length = range ? range.bars : 8;
  const add = async () => { const name = await askName('New section', freshName(list)); if (name) await viewEdits([{ type: 'view.section-add', name, at, length }]); };
  return [{ label: `New section at bars ${at} to ${at + length - 1}…`, edits: true, fn: add }];
}

/** Marks an element as the place of the menu of a section (index) or of the empty ruler (-1); the view wires its stable parent once with `wireOnce(parent, ['sections'], ...)`. */
export const markSection = (element, barOf, index) => markThing(element, 'sections', (event) => sectionItems(barOf(event), typeof index === 'function' ? index(event) : index));

/** The bar under a menu that was asked on a ruler: the pointer's place, else the chosen bars (a key has no pointer). */
export function barOfRuler(axis, ruler, event) {
  const x = event?.clientX ?? event?.x;
  return typeof x === 'number' ? axis.barIn(x - ruler.getBoundingClientRect().left) : S.range?.firstBar || 1;
}

/** The options of the menu of a view with sections: the menu is grey, not absent, in a read-only song. */
export const sectionWiring = { get readOnly() { return readOnly(); } };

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
    markSection(band, () => s.at, i);
    band.onkeydown = (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); openView('sections', band, e, sectionItems(s.at, i), sectionWiring); } };
    strip.append(band);
  });
}

export { sectionAt };

