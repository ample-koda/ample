// Which view fills the canvas area: the node editor (blocks), the source editor, the library manager, the branch manager,
// the lyrics editor or the plugin settings. Each view registers a renderer; leaving the source editor needs a valid song.
// @ample:layout @ample:source-editor

import { $, ask } from './ui.js';
import { errors, graphBroken, S, unsupportedFeatures } from './store.js';
import { toast } from './ui.js';
import { behaviour } from './workflow.js';

export const V = { mode: 'blocks', renderers: {}, guard: null };

const SHOWN = { src: '#se', lib: '#lb', bm: '#bm', lyr: '#ly', plug: '#pg', pat: '#pt', seq: '#sq', trk: '#tk', nectar: '#nectar-work' };

/** The view a song starts in and an editor goes back to when it closes: the lanes in the layout of Nectar, else the blocks. */
export const homeView = () => (behaviour('layout') === 'nectar' ? 'nectar' : 'blocks');

export function registerView(mode, render) { V.renderers[mode] = render; }

/** Switches the view. Returns false when the switch was refused (the source editor has changes that do not compile). */
export function setView(mode, force = false) {
  if (V.mode === 'src' && mode !== 'src' && !force && V.guard && !V.guard()) return false;
  if (mode === 'src' && !S.path) { toast('Open a song first: there is no source to edit yet.'); return false; }   // no song loaded: nothing to show in the source editor
  V.mode = mode;
  document.dispatchEvent(new CustomEvent('ample:view', { detail: mode }));
  const wrap = $('#canvaswrap');
  wrap.classList.toggle('bmode', mode !== 'blocks');
  $('#work').classList.toggle('src-open', mode === 'src');   // the code editor has a scrollbar at the edge of the properties: the edge tab would lie over it (the toolbar button still toggles them)
  wrap.classList.toggle('lymode', mode === 'lyr' || mode === 'plug' || mode === 'pat' || mode === 'seq' || mode === 'trk');
  Object.entries(SHOWN).forEach(([m, sel]) => { $(sel).style.display = mode === m ? 'flex' : 'none'; });
  const buttons = { blocks: '#vs-blocks', src: '#vs-source', lib: '#vs-library', bm: '#vs-branches', nectar: '#vs-nectar' };
  $('#vswitch').setAttribute('role', 'group');
  $('#vswitch').setAttribute('aria-label', 'Workspace');
  Object.entries(buttons).forEach(([m, sel]) => {
    $(sel).classList.toggle('on', mode === m);
    if (mode === m) $(sel).setAttribute('aria-current', 'page'); else $(sel).removeAttribute('aria-current');   // the active workspace is named, not only coloured
  });
  if (V.renderers[mode]) V.renderers[mode]();
  updateBanner();
  return true;
}

/** The banner separates blocking document errors from editable MIDI modules with retained source events. */
export function updateBanner() {
  const n = errors().length;
  const features = unsupportedFeatures();
  // the module source stays one click away for modules that carry retained MIDI events; the warning (info icon) only shows what the node view cannot display
  const retained = V.mode === 'blocks' && (features.length > 0 || (S.moduleStack.length > 0 && /^[ \t]*# source-event /m.test(S.moduleDoc?.text || '')));
  const broken = graphBroken();
  $('#robanner').style.display = V.mode === 'blocks' && (broken || retained) ? 'flex' : 'none';
  $('#ro-midi-info').style.display = features.length ? '' : 'none';
  $('#ro-n').textContent = String(n);
  $('#ro-file').textContent = S.modulePath || S.path || 'the song';
  $('#ro-errors').style.display = broken ? 'inline' : 'none';
  $('#midi-gate').style.display = retained ? 'inline-flex' : 'none';
  $('#ro-back').style.display = broken ? '' : 'none';
}

export function initViews() {
  $('#vs-nectar').onclick = () => setView('nectar');
  $('#vs-blocks').onclick = () => setView('blocks');
  $('#vs-source').onclick = () => setView('src');
  $('#vs-library').onclick = () => setView('lib');
  $('#vs-branches').onclick = () => setView('bm');
  $('#ro-back').onclick = () => setView('src');
  $('#ro-source').onclick = () => document.dispatchEvent(new CustomEvent('ample:open-module-source'));
  $('#ro-midi-info').onclick = () => { const features = unsupportedFeatures(); void ask('Preserved MIDI data', `The node view does not display these retained MIDI events. They remain in the module source and can be inspected or edited there:\n\n${features.map((feature) => `• ${feature}`).join('\n')}`, [{ label: 'Close', value: true }]); };
}

export const refuse = (msg) => { toast(msg); return false; };
