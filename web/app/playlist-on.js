// Whether the Playlist is there, asked without loading it. A person who chose keeps the choice; nobody chose: the Nectar layout has it, the AMPLE layout has the Arrangement. @ample:playlist
import { behaviour, onBehaviour } from './workflow.js';

const KEY = 'ample.playlist.on', BY_ITSELF = 'ample.playlist.auto';
const read = (key) => { try { return localStorage.getItem(key); } catch { return null; } };
const write = (key, value) => { try { if (value === null) localStorage.removeItem(key); else localStorage.setItem(key, value); } catch { /* storage may be blocked */ } };

export const playlistOn = () => read(KEY) === '1';
/** What the person chose; from then on the layout decides nothing. */
export function choosePlaylist(on) { write(KEY, on ? '1' : '0'); write(BY_ITSELF, null); }

/** The setting follows the layout as long as nobody chose, and the tab Arrangement goes from the row while the Playlist takes its place; the Playlist opens it from its bar. */
function followLayout() {
  const nectar = behaviour('layout') === 'nectar';
  if (nectar && read(KEY) === null) { write(KEY, '1'); write(BY_ITSELF, '1'); }
  if (!nectar && read(BY_ITSELF)) { write(KEY, null); write(BY_ITSELF, null); }
  const tab = document.querySelector('#btabs button[data-t="arr"]');
  if (tab) tab.hidden = nectar && playlistOn() && !tab.classList.contains('on');
}
export function initPlaylistOn() {
  const show = async () => {
    const m = await import('./playlist.js');
    m.syncTab();
    // the tab that goes was the open one: the Playlist takes its place
    if (behaviour('layout') === 'nectar' && playlistOn() && document.querySelector('#btabs button[data-t="arr"]')?.classList.contains('on')) {
      const min = document.querySelector('#bottom')?.classList.contains('min');
      (await import('./panels.js')).setBottomTab('playlist');
      if (min) document.querySelector('#b-min')?.click();   // a panel that was folded stays folded
    }
    followLayout();
    m.renderPlaylist();
  };
  const both = () => { followLayout(); show().catch((error) => console.error('playlist', error)); };
  followLayout();
  if (playlistOn()) both();
  onBehaviour(both);
}
