// The pads of a device as they lie on it: place, drum and, for the chosen one, the note (M25). Click a pad, or drag a drum on it; arrow keys go through them. The web version of PadGrid. @ample:pads
import { el } from '../ui.js';

/**
 * padGrid(pads, { columns, onPick(i), onDrop(i, drum), onFiles(i, files), onMenu(i, event) }): pads are [{ place, note }] from the top left. An element with
 * face(i, { drum, note, own (a mapping of the person), silent (the kit has no such drum), waiting, colour }), selected, hit(i, velocity), press(i, value) and release(i).
 */
export function padGrid(pads, { columns = 8, onPick = () => {}, onDrop = () => {}, onFiles = null, onMenu = null } = {}) {
  let selected = 0;
  const buttons = pads.map((pad, i) => {
    const button = el('button', { type: 'button', className: 'mc-pad', 'data-pad': pad.place }, [
      el('span', { className: 'mc-pad-place', textContent: String(pad.place) }), el('span', { className: 'mc-pad-drum' }),
      el('span', { className: 'mc-pad-note' }), el('i', { className: 'mc-pad-level' }),
    ]);
    button.onclick = () => { element.selected = i; onPick(i); };
    button.oncontextmenu = (event) => { if (!onMenu) return; event.preventDefault(); event.stopPropagation(); element.selected = i; onMenu(i, event); };
    button.ondragover = (event) => { event.preventDefault(); button.classList.add('over'); };
    button.ondragleave = () => button.classList.remove('over');
    button.ondrop = (event) => { event.preventDefault(); 
      event.stopPropagation(); button.classList.remove('over');
      const drum = event.dataTransfer.getData('text/plain'), { files } = event.dataTransfer;
      if (files.length && onFiles) { element.selected = i; onFiles(i, [...files]); } else if (drum) { element.selected = i; onDrop(i, drum); }
    };
    button.onkeydown = (event) => {
      const by = { ArrowRight: 1, ArrowLeft: -1, ArrowDown: columns, ArrowUp: -columns }[event.key], next = i + by;
      if (!by || next < 0 || next >= pads.length) return;
      event.preventDefault(); element.selected = next; buttons[next].focus(); onPick(next);
    };
    return button;
  });
  const element = el('div', { className: 'mc-pads', role: 'group', 'aria-label': 'Pads' }, buttons);
  element.style.setProperty('--columns', columns);
  const mark = () => buttons.forEach((button, i) => {
    const on = i === selected;
    button.classList.toggle('chosen', on); button.setAttribute('aria-pressed', String(on)); button.tabIndex = on ? 0 : -1;
  });
  Object.defineProperty(element, 'selected', { get: () => selected, set: (i) => { selected = i; mark(); } });
  element.face = (i, { drum, note, own = false, silent = false, missing = false, waiting = false, colour = '' }) => {
    const button = buttons[i], [, name, note_] = button.children;
    name.textContent = waiting ? 'Hit a pad' : missing ? 'missing' : silent ? 'no sound' : drum; note_.textContent = note;
    button.classList.toggle('own', own); button.classList.toggle('silent', silent); button.classList.toggle('waiting', waiting);
    if (colour) button.style.setProperty('--pad', colour); else button.style.removeProperty('--pad');
    button.setAttribute('aria-label', `Pad ${pads[i].place}, ${missing ? 'missing' : silent ? 'no sound' : drum}${own ? ', own drum' : ''}`);
  };
  element.hit = (i, velocity) => { const button = buttons[i]; button?.classList.add('hit'); button?.style.setProperty('--level', String(velocity / 127)); };
  element.press = (i, value) => buttons[i]?.style.setProperty('--level', String(value / 127));
  element.release = (i) => { buttons[i]?.classList.remove('hit'); buttons[i]?.style.setProperty('--level', '0'); };
  mark();
  return element;
}
