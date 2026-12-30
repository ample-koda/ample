// The window "Choose a sample" (Serendipity's SamplesWindow): the sample sets of the project with their voices, layers and round robins, and the WAV files of the
// installed packs. Each sound can be heard, and a set or a pack file is written into the chosen block as one change. @ample:samples
import { api } from './api.js';
import { el, toast } from './ui.js';
import { S, edit, flat, readOnly, tplOf } from './store.js';
import * as sounds from './sound-player.js';

const MOST = 200;   // pack files shown at once; the search narrows them
// the name of a voice without its layer and round-robin ending, as SampleName.Parse of the server takes it off
const voiceOf = (name) => name.toLowerCase().replace(/(?<=.)_r[1-9]\d{0,2}$/, '').replace(/(?<=.)_v[1-9]\d{0,2}$/, '');
const fail = (error) => toast(error?.message || String(error));

export async function openSamplesWindow() {
  document.querySelector('#samples-window')?.close();
  const status = el('p', { className: 'sw-status note', 'aria-live': 'polite' });
  const say = (text) => { status.textContent = text; };
  const act = (label, name, run) => el('button', { type: 'button', textContent: label, 'aria-label': name, onclick: run });
  const hear = (path) => sounds.play(path).catch(fail);

  // the sample-set (or file) parameter of the chosen block gets the value
  async function use(value, file) {
    const node = flat().nodes.find((n) => n.id === S.sel);
    if (!node) { say('Choose a block on the board first.'); return; }
    if (readOnly()) { say('This song cannot be changed now.'); return; }
    const params = tplOf(node)?.parameters || [];
    // the kit or set of the block, not another folder it takes too (the fallback of drums)
    const own = file ? null : params.find((p) => p.name === 'kit' || p.name === 'set');
    const target = own ?? params.find((p) => p.kind === (file ? 'file' : 'sampleset'));
    if (!target) { say(`${node.id} has no ${file ? 'file' : 'sample set'} parameter.`); return; }
    try {
      await edit([{ type: 'setParameter', block: node.id, name: target.name, value }]);
      say(`${node.id} ${target.name} is ${value} now.`);
    } catch (error) { say(error?.message || String(error)); }
  }

  const setList = el('div', { className: 'sw-sets', role: 'listbox', 'aria-label': 'Sample sets' });
  const setFiles = el('div', { className: 'sw-files' });
  async function showSet(set, button) {
    for (const other of setList.children) other.setAttribute('aria-selected', String(other === button));
    let names = [];
    try { names = (await api.get(`/api/sampleset/list?folder=${encodeURIComponent(set.folder)}`)).names; } catch (error) { say(error?.message || String(error)); }
    if (button.getAttribute('aria-selected') !== 'true') return;
    const rows = set.voices.map((voice) => {
      const file = names.find((name) => voiceOf(name) === voice.name);
      const play = act('▶', `Hear ${voice.name}`, () => hear(`${set.folder}/${file}.wav`));
      play.disabled = !file;
      return el('tr', {}, [el('td', {}, [play]), el('th', { scope: 'row', textContent: voice.name }), el('td', { textContent: String(voice.layers) }),
        el('td', { textContent: String(voice.roundRobins) })]);
    });
    const pitched = set.notes > 0 ? `, ${set.notes} named after a note (a pitched set)` : '';
    setFiles.replaceChildren(el('h3', { textContent: set.folder }),
      el('p', { textContent: `${set.voices.length} voice(s)${pitched}; up to ${set.layers} layer(s) and ${set.roundRobins} round robin(s).` }),
      act('Use this set for the chosen block', 'Use this set for the chosen block', () => use(set.folder, false)),
      el('table', {}, [el('thead', {}, [el('tr', {}, ['Hear', 'Voice', 'Layers', 'Round robins'].map((t) => el('th', { scope: 'col', textContent: t })))]),
        el('tbody', {}, rows)]));
  }

  const search = el('input', { type: 'search', placeholder: 'Search pack files', 'aria-label': 'Search pack files' });
  const packList = el('div', { className: 'sw-packs' });
  let packFiles = [];
  function filterPacks() {
    const wanted = search.value.trim().toLowerCase(), found = packFiles.filter((f) => f.toLowerCase().includes(wanted));
    packList.replaceChildren(...found.slice(0, MOST).map((value) => el('div', { className: 'sw-pack' }, [act('▶', `Hear ${value}`, () => hear(value)),
      el('span', { textContent: value }), act('Use', `Use ${value} for the chosen block`, () => use(value, true))])));
    if (!found.length) packList.append(el('p', { className: 'note', textContent: packFiles.length ? 'No pack file has that in its name.' : 'No sound pack is installed.' }));
    else if (found.length > MOST) packList.append(el('p', { className: 'note', textContent: `${found.length - MOST} more: search to narrow them.` }));
  }
  search.oninput = filterPacks;

  const panes = [el('div', { className: 'sw-pane sw-two', role: 'tabpanel' }, [setList, setFiles]), el('div', { className: 'sw-pane', role: 'tabpanel' }, [search, packList])];
  const tabs = ['Sample sets of the project', 'Packs'].map((label, i) => el('button', { type: 'button', role: 'tab', textContent: label, onclick: () => show(i) }));
  const show = (i) => { panes.forEach((pane, at) => { pane.hidden = at !== i; }); tabs.forEach((tab, at) => tab.setAttribute('aria-selected', String(at === i))); };

  const close = el('button', { type: 'button', textContent: 'Close', onclick: () => box.close() });
  const box = el('dialog', { id: 'samples-window', className: 'tx-dialog samples-window', 'aria-label': 'Choose a sample' }, [
    el('div', { className: 'tx-head' }, [el('h2', { textContent: 'Choose a sample' })]), el('div', { className: 'sw-tabs', role: 'tablist' }, tabs), ...panes, status,
    el('div', { className: 'tx-foot' }, [close]),
  ]);
  box.addEventListener('close', () => { sounds.stop(); box.remove(); });
  show(0);
  document.body.append(box);
  box.showModal();

  try {
    const [{ sets }, { files }] = await Promise.all([api.get('/api/samples'), api.get('/api/packs/files')]);
    packFiles = files;
    filterPacks();
    setList.replaceChildren(...sets.map((set) => {
      const button = el('button', { type: 'button', role: 'option', 'aria-selected': 'false', textContent: `${set.folder}  (${set.voices.length})`,
        onclick: () => showSet(set, button) });
      return button;
    }));
    if (!sets.length) setList.append(el('p', { className: 'note', textContent: 'The project has no folder with WAV files.' }));
    say(`${sets.length} sample set(s) in the project, ${files.length} pack file(s) installed.`);
    setList.querySelector('button')?.click();
  } catch (error) { say(error?.message || String(error)); }
}
