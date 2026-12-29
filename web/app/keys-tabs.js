// The tabs of the largest keyboard dock (M25, contract part 2): Keyboard, Devices, Pads, Mappings and, with room, Monitor. A tab is made when it is opened and let go when another one is. The Jam
// and Performance have no MIDI settings of their own: they open these. @ample:virtual-keyboard
import { el } from './ui.js';
import { devicesTab } from './keys-devices.js';
import { padsTab } from './keys-pads.js';
import { mappingsTab } from './keys-mappings.js';
import { monitorTab } from './keys-monitor.js';

const TABS = [['keyboard', 'Keyboard'], ['devices', 'Devices'], ['pads', 'Pads'], ['mappings', 'Mappings'], ['monitor', 'Monitor']], ROOM = 900;
/** keyboard: the element of the first tab; setPressure(value). Returns { element, open(name) -> the tab, name, fit(), dispose() }. */
export function keysTabs({ keyboard, setPressure, start = 'keyboard', onOpen = () => {} }) {
  const makers = new Map(Object.entries({ devices: () => devicesTab({ openPads: () => api.open('pads'), setPressure }), pads: padsTab, mappings: mappingsTab, monitor: monitorTab }));
  const buttons = new Map(TABS.map(([name, text]) => [name, el('button', { type: 'button', role: 'tab', id: `keys-tab-${name}`, textContent: text, 'aria-controls': 'keys-tab-panel' })]));
  const panel = el('div', { id: 'keys-tab-panel', className: 'keys-tab-panel', role: 'tabpanel' }, [keyboard]);
  const bar = el('div', { className: 'keys-tabs', role: 'tablist', 'aria-label': 'MIDI' }, [...buttons.values()]), element = el('div', { className: 'keys-tabbed' }, [bar, panel]);
  let now = 'keyboard', tab = null;
  const shown = () => TABS.map(([name]) => name).filter((name) => !buttons.get(name).hidden);
  const mark = () => {
    for (const [name, button] of buttons) { const on = name === now; button.setAttribute('aria-selected', String(on)); button.tabIndex = on ? 0 : -1; }
    panel.setAttribute('aria-labelledby', `keys-tab-${now}`);
  };
  const api = {
    element,
    get name() { return now; },
    get tab() { return tab; },
    open(name) {
      if (name !== now) {
        tab?.dispose(); tab?.element.remove(); tab = null;
        now = name; keyboard.hidden = name !== 'keyboard';
        const make = makers.get(name);
        if (typeof make === 'function') { tab = make(); panel.append(tab.element); }
        mark(); onOpen(name);
      }
      return tab;
    },
    /** The monitor needs room. */
    fit() { const room = innerWidth > ROOM; buttons.get('monitor').hidden = !room; if (!room && now === 'monitor') api.open('keyboard'); },
    dispose() { tab?.dispose(); tab = null; },
  };
  for (const [name, button] of buttons) {
    button.onclick = () => api.open(name);
    button.onkeydown = (event) => {
      const by = event.key === 'ArrowRight' ? 1 : event.key === 'ArrowLeft' ? -1 : 0, list = shown();
      if (!by) return;
      event.preventDefault();
      const next = list[(list.indexOf(name) + by + list.length) % list.length];
      api.open(next); buttons.get(next).focus();
    };
  }
  mark(); api.fit();
  if (makers.has(start) && !buttons.get(start).hidden) api.open(start);
  return api;
}
