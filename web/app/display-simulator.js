// Display Simulator (M25, LK8): the display of a device in a panel of the page, from the same frames, with or without a device or MIDI. It is a screen like the display itself. Every pixel is a whole
// number of pixels of the monitor (2 to 10), so they stay square and sharp. Opening it and what it shows never move the focus. @ample:device-display
import { el } from './ui.js';
import { center, display } from './display.js';
import { MODES } from '../lib/display-center.mjs';
import { EGGS, RANDOM, SPLASHES } from '../lib/splash-chooser.mjs';
import { SCREENS } from '../lib/launchkey-profiles.mjs';
import { PixelCanvas } from '../lib/pixel-canvas.mjs';
import { LEAST_STEP, MOST_STEP, clampPlace, fittingStep, stepOf } from '../lib/simulator-size.mjs';

const LIT = [0xf2, 0xf7, 0xff], DARK = [0x05, 0x07, 0x0a];   // the light of the display: no colour of a theme, because the picture has to equal the device
const changed = new Set();
let panel = null;
const scale = () => globalThis.devicePixelRatio || 1;

/** Paints a PixelCanvas on a canvas element, `step` pixels a pixel. */
export function paintPixels(element, canvas, step = 1) {
  const width = canvas.width * step, height = canvas.height * step;
  if (element.width !== width || element.height !== height) { element.width = width; element.height = height; }
  const context = element.getContext('2d'), image = context.createImageData(width, height);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const [r, g, b] = canvas.at(Math.trunc(x / step), Math.trunc(y / step)) ? LIT : DARK, at = (y * width + x) * 4;
      image.data[at] = r; image.data[at + 1] = g; image.data[at + 2] = b; image.data[at + 3] = 255;
    }
  }
  context.putImageData(image, 0, 0);
}

function build() {
  const title = el('span', { className: 'display-sim-title', tabIndex: 0, title: 'Drag to move; arrow keys move it too' });
  const picture = el('canvas', { className: 'display-sim-picture', role: 'img', 'aria-label': 'Display' });
  const profile = el('select', { 'aria-label': 'Profile', title: 'Which display this is' });
  const mode = el('select', { 'aria-label': 'Display', title: 'Graphics: AMPLE draws. Text: the letters of the device. Mixed: text at rest, drawings for what changes.' });
  const also = el('input', { type: 'checkbox', 'aria-label': 'Also on the device' });
  const scroll = el('input', { type: 'checkbox', 'aria-label': 'Scroll long text' });
  const optionOf = ([value, textContent]) => el('option', { value, textContent });
  const splash = el('select', { 'aria-label': 'Splash', title: 'What the display shows when the device is connected' }, [...SPLASHES, [RANDOM, 'Random']].map(optionOf));
  const eggs = el('input', { type: 'checkbox', 'aria-label': 'Easter eggs' });
  const show = el('select', { 'aria-label': 'Show splash', title: 'Show one now' }, [
    optionOf(['', 'Show splash']), el('optgroup', { label: 'Splash' }, SPLASHES.map(optionOf)), el('optgroup', { label: 'Easter eggs' }, EGGS.map(optionOf)),
  ]);
  const button = (text, tip, act) => el('button', { type: 'button', className: 'vkb-btn', textContent: text, title: tip, onclick: act });
  const grip = el('button', { type: 'button', className: 'display-sim-grip', 'aria-label': 'Size', title: 'Drag to resize; + and - change the size' });
  const element = el('section', { className: 'display-sim', 'aria-label': 'Display Simulator' }, [
    el('div', { className: 'display-sim-head' }, [title, button('×', 'Close', () => showSimulator(false))]),
    el('div', { className: 'display-sim-frame' }, [picture]),
    el('div', { className: 'display-sim-tools' }, [
      profile, mode, el('label', { title: 'Off: the device shows its own display. Its pads, knobs and lights go on.' }, [also, ' Also on the device']),
      el('label', {}, [scroll, ' Scroll long text']),
      el('label', {}, ['Splash ', splash]), el('label', {}, [eggs, ' Easter eggs']), show,
      button('Show again', 'Show the splash again', () => display.splash()), button('Save picture', 'Save the picture as a PNG file', save),
    ]),
    grip,
  ]);
  let screen = null, pump = null, latest = null, drawn = 0;

  const output = (of) => ({
    width: of.width, height: of.height, ownText: false, answers: false,
    send(canvas) {   // the newest frame is painted when the page paints; the frame is the pump's own again after this
      latest.copyFrom(canvas);
      if (!drawn) drawn = requestAnimationFrame(() => { drawn = 0; paintPixels(picture, latest); });
      return true;
    },
    clear() { latest.clear(); paintPixels(picture, latest); },
  });
  function size(step) {   // in CSS pixels, so that a pixel is `step` pixels of the monitor also at 125 and 150 percent
    picture.style.width = `${(screen.width * step) / scale()}px`; picture.style.height = `${(screen.height * step) / scale()}px`;
  }
  function place() {
    const { width, height } = element.getBoundingClientRect(), { left, top } = display.simulator;
    const at = clampPlace(left ?? innerWidth - width - 16, top ?? 72, width, height, innerWidth, innerHeight);   // also when the window became smaller or the monitor is gone
    element.style.left = `${at.left}px`; element.style.top = `${at.top}px`;
  }
  function follow() {
    if (display.screen() !== screen) {
      const old = pump;
      screen = display.screen();
      latest = new PixelCanvas(screen.width, screen.height);
      pump = center.add(output(screen));
      if (old) center.remove(old);
    }
    title.textContent = `Simulated display: ${screen.name}`;
    picture.title = display.mode === 'graphics' ? '' : 'Text: approximation, the device has letters of its own';
    profile.replaceChildren(...[['follow', 'Follow the device'], ...SCREENS.map((s) => [s.id, s.name])].map(([value, textContent]) => el('option', { value, textContent })));
    profile.value = display.simulator.profile;
    mode.replaceChildren(...MODES.map(([value, textContent]) => el('option', { value, textContent }))); mode.value = display.mode;
    also.checked = display.onDevice;
    scroll.checked = display.scrollText;
    splash.value = display.splashChoice; eggs.checked = display.easterEggs;
    size(fittingStep(display.simulator.step, screen.width, innerWidth, scale()));
    place();
  }
  function save() {
    const file = el('canvas');
    paintPixels(file, latest, display.simulator.step);
    file.toBlob((blob) => { const url = URL.createObjectURL(blob); el('a', { href: url, download: 'display.png' }).click(); setTimeout(() => URL.revokeObjectURL(url), 1000); });
  }
  const dragged = (handle, start, move) => handle.addEventListener('pointerdown', (event) => {
    if (event.button !== 0) return;
    const from = start(event);
    handle.setPointerCapture(event.pointerId);
    const go = (e) => move(from, e);
    const end = () => { handle.removeEventListener('pointermove', go); handle.removeEventListener('pointerup', end); handle.removeEventListener('pointercancel', end); };
    handle.addEventListener('pointermove', go); handle.addEventListener('pointerup', end); handle.addEventListener('pointercancel', end);
  });
  dragged(title, (e) => { const box = element.getBoundingClientRect(); return { x: e.clientX - box.left, y: e.clientY - box.top }; }, (from, e) => {
    display.setSimulator({ left: Math.round(e.clientX - from.x), top: Math.round(e.clientY - from.y) });
  });
  dragged(grip, (e) => ({ x: e.clientX, width: picture.getBoundingClientRect().width }), (from, e) => {
    display.setSimulator({ step: stepOf(from.width + e.clientX - from.x, screen.width, scale()) });
  });
  title.addEventListener('keydown', (e) => {
    const by = { ArrowLeft: [-16, 0], ArrowRight: [16, 0], ArrowUp: [0, -16], ArrowDown: [0, 16] }[e.key];
    if (!by) return;
    e.preventDefault();
    const box = element.getBoundingClientRect();
    display.setSimulator({ left: Math.round(box.left + by[0]), top: Math.round(box.top + by[1]) });
  });
  grip.addEventListener('keydown', (e) => {
    const by = e.key === '+' || e.key === 'ArrowRight' ? 1 : e.key === '-' || e.key === 'ArrowLeft' ? -1 : 0;
    if (by) { e.preventDefault(); display.setSimulator({ step: Math.max(LEAST_STEP, Math.min(MOST_STEP, display.simulator.step + by)) }); }
  });
  profile.onchange = () => display.setSimulator({ profile: profile.value });
  splash.onchange = () => display.setSplashChoice(splash.value);
  eggs.onchange = () => display.setEasterEggs(eggs.checked);
  show.onchange = () => { if (show.value) display.splash(show.value); show.value = ''; };
  scroll.onchange = () => display.setScrollText(scroll.checked);
  mode.onchange = () => display.setMode(mode.value);
  also.onchange = () => display.setOnDevice(also.checked);
  document.body.append(element);
  const stop = display.onChange(follow);
  addEventListener('resize', follow);
  follow();
  return { element, close() { stop(); removeEventListener('resize', follow); cancelAnimationFrame(drawn); center.remove(pump); element.remove(); } };
}

export const simulatorOpen = () => Boolean(panel);
export const onSimulator = (listener) => { changed.add(listener); return () => changed.delete(listener); };
/** Opens or closes the simulator; it is open again at the next visit when it was open. */
export function showSimulator(on) {
  if (on === simulatorOpen()) return;
  if (on) { panel = build(); display.splash(); } else { const old = panel; panel = null; old.close(); }
  display.setSimulator({ open: on });
  for (const listener of changed) listener(on);
}
export function initSimulator() { if (display.simulator.open) showSimulator(true); }
