// The line at the bottom of the Studio and the items of the top bar that only say something: the last message, saved or not, the branch, the sound output,
// the connection with the server and the name of the project (plan/web-serendipity.md B2). Text of a project or the server is set as text only.
import { $, el } from './ui.js';
import { S, dirty, subscribe } from './store.js';
import { outputRate } from './playback-volume.js';
import { openPalette, keyHint, onKeys, runCommand } from './keymap.js';

const set = (node, text) => { if (node.textContent !== text) node.textContent = text; };

// why the saves of this project get no checkpoint, or nothing: what the last save answered (api.js). Shown for as long as it holds
let noCheckpoint = '';

function paint() {
  set($('#sb-saved'), !S.path ? 'No song open' : S.peek ? 'Read-only' : dirty() ? 'Unsaved changes' : noCheckpoint ? 'Saved, no checkpoint' : 'Saved');
  $('#sb-saved').title = noCheckpoint;
  $('#sb-saved').dataset.state = dirty() && !S.peek ? 'changed' : 'saved';
  const branch = S.history?.current;
  set($('#sb-branch'), branch ? `Branch: ${branch}` : '');
  const project = $('#h-project');
  set(project, S.project?.name ?? '');
  project.hidden = !S.project?.name;
  audio();
}
function audio() {
  const rate = outputRate();
  set($('#sb-audio'), rate ? `Audio ${Math.round(rate / 100) / 10} kHz, stereo` : 'Audio starts at the first Play');
}
function connection(on) {
  const box = $('#h-conn');
  box.dataset.state = on ? 'on' : 'off';
  set(box.querySelector('span'), on ? 'Connected' : 'Not connected');
}

export function initStatusBar() {
  document.addEventListener('ample:no-checkpoint', (event) => {
    if (event.detail === noCheckpoint) return;
    noCheckpoint = event.detail;
    // after the "Saved." of the save that found it, so that it is the line that stays
    if (noCheckpoint) setTimeout(() => import('./ui.js').then((ui) => ui.toast(noCheckpoint)), 0);
    paint();
  });
  // the last message is the text of the toast: it stays here after the toast is gone
  const toast = $('#toast'), message = $('#sb-message');
  // the text is drawn by the style sheet: the toast stays the one place in the page that holds the message
  message.dataset.text = 'Ready.';
  new MutationObserver(() => {
    const text = [...toast.childNodes].find((n) => n.nodeType === Node.TEXT_NODE)?.textContent?.trim();
    if (text && message.dataset.text !== text) message.dataset.text = text;
  }).observe(toast, { childList: true, characterData: true, subtree: true });
  message.onclick = () => import('./ui.js').then((m) => m.showRecentMessages());
  const search = $('#h-search');
  const hint = () => { search.querySelector('kbd').textContent = keyHint('palette').replace(/[ ()]/g, ''); };
  search.onclick = (event) => { event.stopPropagation(); openPalette(); };
  onKeys(hint); hint();
  $('#h-project').onclick = () => runCommand('open-project');
  document.addEventListener('ample:connection', (event) => connection(event.detail));
  document.addEventListener('ample:view', paint);
  addEventListener('pointerup', () => setTimeout(audio, 400));   // the sound output is made by the first press of Play
  subscribe(paint);
  paint();
}
