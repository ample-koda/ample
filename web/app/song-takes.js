// Build > Clear the takes of this song, as on the desktop: the server says what would go (the same rule as there), the window names the song, the number of
// takes and the size, Cancel has the focus, and the clean-up is only run for exactly what was shown (its fingerprint).

import { api } from './api.js';
import { S, refreshBuildStatus } from './store.js';
import { ask, el, toast } from './ui.js';
import { stopAll } from './transport-bar.js';

const size = (b) => (b >= 1024 ** 3 ? `${(b / 1024 ** 3).toFixed(1)} GB` : b >= 1024 ** 2 ? `${(b / 1024 ** 2).toFixed(1)} MB` : `${Math.ceil(b / 1024)} KB`);
const counted = (n, one) => `${n} ${one}${n === 1 ? '' : 's'}`;

const planOf = async (song, withImported) => (await api.post('/api/storage/plan', { song, withImported })).plan;

// a song that imports others: their takes too, or this song's only; null is Cancel
async function whichSongs(name, imported) {
  const shown = imported.slice(0, 5).join(', ') + (imported.length > 5 ? ', …' : '');
  return ask(`Clear the takes of ${name}`,
    `${name} imports ${counted(imported.length, 'song')}: ${shown}.\n\nWith the imported songs, their takes are cleared too; they are made again when the song is built.`,
    [{ label: 'Cancel', value: null, focus: true }, { label: 'This song only', value: false }, { label: 'With the imported songs', value: true }]);
}

const confirmed = (name, plan) => ask(`Clear the takes of ${name}`,
  `This removes ${counted(plan.takes, 'take')} of ${name} and frees ${size(plan.bytes)} on disk.\n\n`
  + 'Playback stops. The next build or play makes the takes again, which can take a while for a big song.\n'
  + 'Chosen, final and baked takes stay. A block with the same name in another song of this project loses its takes too.',
  [{ label: 'Cancel', value: false, focus: true }, { label: 'Clear the takes', value: true }],
  [el('ul', { className: 'song-takes' }, plan.byBlock.map((l) => el('li', { textContent: `${l.name}: ${counted(l.takes, 'take')}, ${size(l.bytes)}` })))]);

async function finished() {
  for (;;) {
    const state = await api.get('/api/storage/status');
    if (state.state !== 'running') return state;
    await new Promise((done) => setTimeout(done, 300));
  }
}

export async function clearSongTakes() {
  const song = S.path;
  if (!song) return;
  const name = song.split('/').pop();
  try {
    let plan = await planOf(song, false), withImported = false;
    if (plan.imported.length) {
      withImported = await whichSongs(name, plan.imported);
      if (withImported === null || withImported === undefined) return;
      if (withImported) plan = await planOf(song, true);
    }
    if (!plan.takes) { toast(`${name} has no takes to clear.`); return; }
    if (!await confirmed(name, plan)) return;
    await stopAll();   // the playback reads these takes
    await api.post('/api/storage/clean', { song, withImported, fingerprint: plan.fingerprint });
    const state = await finished();
    if (state.state === 'done') toast(`Cleared the takes of ${name}: ${size(state.bytes)} freed. The next build makes them again.`);
    else toast(`The takes of ${name} were not all cleared: ${state.error || state.state}.`);
    refreshBuildStatus();
  } catch (e) {
    toast(`${e.code ? `${e.code}: ` : ''}${e.message}`);
  }
}
