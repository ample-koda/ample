// The frame of a phone: one list of places, a rail at the left when the phone lies down and a bar at the bottom when it stands up. It only chooses what is in
// view; every place is drawn by the view that also draws it on a desktop. @ample:mobile-ui
import { $, el, toast } from './ui.js';
import { V, setView } from './views.js';
import { frameOf, LOW_TOUCH, NARROW } from '../lib/screens.mjs';

/** The frame the page has now: 'rail', 'bar' or ''. */
export const frame = () => document.body.dataset.frame || '';

const part = (name) => () => import('./nectar-layout.js').then((m) => m.showPart(name));
// `in` says in which frames a place stands. "more" opens the menu of the header, which holds every other view and panel
const PLACES = [
  { id: 'rack', label: 'Rack', icon: '▦', run: part('rack') },
  { id: 'playlist', label: 'Playlist', icon: '▤', run: part('playlist') },
  { id: 'mixer', label: 'Mixer', icon: '▥', run: part('mixer') },
  { id: 'roll', label: 'Piano roll', icon: '♫', run: () => import('./roll-views.js').then((m) => m.openRollFor()) },
  { id: 'blocks', label: 'Blocks', icon: '◫', run: () => { setView('blocks'); asked(); }, in: 'rail' },
  { id: 'source', label: 'Source', icon: '≡', run: () => { setView('src'); asked(); }, in: 'rail' },
  { id: 'more', label: 'More', icon: '⋯', run: () => $('#btn-more').click(), in: 'bar' },
];

let lanePart = 'rack';   // the part of the lanes that is in view (nectar-layout.js says it)
const placeNow = () => (V.mode === 'nectar' ? lanePart : V.mode === 'blocks' ? 'blocks' : V.mode === 'src' ? 'source' : '');

const asked = () => document.dispatchEvent(new CustomEvent('ample:place'));

// a floating rack has room beside the work only with a mouse: a finger's screen shows one thing at a time
const noRoomForRack = () => Boolean(frame()) || ('sides' in document.body.dataset && matchMedia('(pointer: coarse)').matches);
function closeRackWindow() {
  if (!noRoomForRack() || !document.querySelector('#rack-window')) return;
  // one click may ask twice: it is looked at again when the module is there, or the second ask would open the rack anew
  import('./rack.js').then((m) => { if (m.rackWindowOpen()) m.toggleRackWindow(); });
}

// A view that was asked for is not covered: a panel that slid over the work goes, and so does the floating rack where it would lie over the view; on a phone
// the bottom sheet and the piano roll window too. `asked` is 'rack' when the rack itself was asked for.
function uncover(asked = '') {
  if ($('#work').matches('.dr-L, .dr-R')) $('#drawer-back').click();
  if (asked !== 'rack') closeRackWindow();
  if (!frame()) return;
  if (!$('#bottom').classList.contains('min')) $('#b-min').click();
  for (const close of document.querySelectorAll('dialog.mls-panel[open] .mls-close')) close.click();
}

// The views that were in view before this one, for the Back button of a phone (back-stack.js): one entry for each change a person made.
const trail = [];
let here = null, queued = false;
const where = () => ({ mode: V.mode, part: V.mode === 'nectar' ? lanePart : '' });
const same = (a, b) => a.mode === b.mode && a.part === b.part;
function note() {
  queued = false;
  const now = where();
  if (here && same(here, now)) return;
  // what the page does by itself (the first view of a song) is no step back, and nor is a change under a window
  if (here && frame() && navigator.userActivation?.hasBeenActive && !document.querySelector('dialog:modal')) {
    trail.push({ ...here });
    if (trail.length > 20) trail.shift();
  }
  here = now;
}
const noteSoon = () => { if (!queued) { queued = true; queueMicrotask(note); } };

/** The steps back there are, the oldest first. */
export const viewTrail = () => (frame() ? trail : []);
/** Goes back to the view before. */
export async function viewBack(entry) {
  const at = trail.indexOf(entry);
  if (at < 0) return;
  trail.splice(at, 1);
  here = { mode: entry.mode, part: entry.part };
  if (entry.mode === 'nectar') (await import('./nectar-layout.js')).showPart(entry.part);
  else if (setView(entry.mode)) asked();
}

export function initPhoneFrame() {
  const nav = el('nav', { id: 'phone-nav', 'aria-label': 'Views' }, PLACES.map((place) => el('button', {
    type: 'button', 'data-place': place.id, onclick: () => Promise.resolve(place.run()).catch((error) => toast(error.message || String(error))),
  }, [el('span', { className: 'ico', 'aria-hidden': 'true', textContent: place.icon }), el('span', { textContent: place.label })])));
  document.body.append(nav);
  // the name of the song is the way to the open files: there is no row of tabs
  $('#h-project').addEventListener('click', (event) => {
    if (!frame()) return;
    event.stopImmediatePropagation();
    import('./tabs.js').then((m) => m.toggleFileList($('#h-project')));
  });
  const mark = () => {
    for (const button of nav.children) {
      if (button.dataset.place === placeNow()) button.setAttribute('aria-current', 'page'); else button.removeAttribute('aria-current');
    }
  };
  const apply = () => {
    const now = frameOf((query) => matchMedia(query).matches);
    for (const [i, place] of PLACES.entries()) nav.children[i].hidden = Boolean(place.in && place.in !== now);
    if (now === frame()) return;
    if (now) document.body.dataset.frame = now; else delete document.body.dataset.frame;
    document.dispatchEvent(new CustomEvent('ample:frame'));
    dispatchEvent(new Event('resize'));   // the canvases take the new size
  };
  let mode = V.mode;
  document.addEventListener('ample:view', (event) => {
    if (event.detail !== mode) uncover();
    mode = event.detail;
    queueMicrotask(mark);
    noteSoon();
  });
  document.addEventListener('ample:lanes', (event) => { lanePart = event.detail; mark(); noteSoon(); });
  document.addEventListener('ample:place', (event) => uncover(event.detail));
  // the tabs under the work and the view switch over it ask for a view too, also when it is the one behind the rack
  for (const bar of ['#btabs', '#vswitch']) {
    $(bar).addEventListener('click', (event) => { if (!frame() && event.target.closest('button')) uncover(); });
  }
  // on a phone the rack of the bar or rail takes over from a floating one
  document.addEventListener('ample:frame', () => { if (frame()) closeRackWindow(); });
  for (const query of [LOW_TOUCH, NARROW]) matchMedia(query).addEventListener?.('change', apply);
  apply();
  mark();
}
