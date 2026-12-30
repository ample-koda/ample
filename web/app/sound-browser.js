// The sound browser (issue 49): the sounds of the project, the recordings, the installed packs and the instruments in one list. A click plays, the arrow keys walk through a folder and
// play, a drag puts the sound on the rack, the board or a timeline. A folder is read when it is opened. Nothing of the song changes until something is dropped or added. @ample:sounds
import { api } from './api.js';
import { el, showMenu, toast } from './ui.js';
import { S, flat, readOnly } from './store.js';
import { V } from './views.js';
import { beginFileDrag } from './dragfile.js';
import { addSound, asWav, placeSoundFile } from './new-sound.js';
import { behaviour, onBehaviour, setBehaviour } from './workflow.js';
import * as player from './sound-player.js';
import { neighbour, packTree, soundRows } from '../lib/sound-list.mjs';
import { isSound } from '../lib/route-targets.mjs';
import { freeBlockName } from '../lib/file-kinds.mjs';

const playsOnClick = () => behaviour('sound.play') === 'on';
const seconds = new Map();   // path -> the length of a sound that was read
const say = (error) => toast(error.message || String(error));

/** Adds a sound of the list: to the open sequencer as a channel, else to the song as a block. */
async function addToSong(item) {
  if (item.block) { await addSound({ type: item.block, name: freeBlockName(item.block, flat().nodes.map((n) => n.id)) }); return; }
  if (V.mode === 'seq') { const { addSoundChannel } = await import('./sequencer.js'); await addSoundChannel(item.path); return; }
  await addAsBlock(item);
}
async function addAsBlock(item) {
  if (item.path.startsWith('pack:')) {
    // no block plays a file of a pack by itself: it becomes a channel of the first sequencer, or of a new one
    const { addToRack } = await import('./rack.js');
    await addToRack(item.path);
    return;
  }
  const path = await asWav(item.path);
  await placeSoundFile(path, { name: freeBlockName(path, flat().nodes.map((n) => n.id)) });
}

/**
 * Draws the browser in a container.
 * @param {HTMLElement} host the container
 * @returns {{ update(): void, dispose(): void, focus(): void }}
 */
export function mountSounds(host) {
  const project = { path: '', name: 'Project', isDir: true };
  const recordings = { path: 'recordings', name: 'Recordings', isDir: true, optional: true };
  const packs = { path: 'pack:', name: 'Packs', isDir: true, packs: true };
  const instruments = { path: 'block:', name: 'Instruments', isDir: true };
  const roots = [project, recordings, packs, instruments];
  const open = new Set(['']);
  let chosen = null, rows = [], drawn = 0, gone = false;

  const search = el('input', { type: 'search', placeholder: 'Search sounds...', 'aria-label': 'Search sounds', className: 'sounds-search' });
  const list = el('div', { className: 'sounds-list', role: 'tree', tabIndex: 0, 'aria-label': 'Sounds' });
  const title = el('strong'), time = el('span', { className: 'note' }), wave = el('div', { className: 'sounds-wave', title: 'Click to play from there' });
  const stopButton = el('button', { textContent: '■ Stop', onclick: () => player.stop() });
  const onClick = el('input', { type: 'checkbox', checked: playsOnClick() });
  onClick.onchange = () => setBehaviour('sound.play', onClick.checked ? 'on' : 'off');
  const box = el('div', { className: 'sounds-now', hidden: true }, [
    el('div', { className: 'row' }, [title, el('span', { className: 'sp' }), time]), wave, el('div', { className: 'row' }, [stopButton, el('label', {}, [onClick, ' Play on click'])]),
  ]);
  const root = el('div', { className: 'sounds' }, [search, list, box]);
  host.append(root);

  async function read(item) {
    if (item.children || item.path === 'block:') return;
    // a folder that is not made yet is not asked for: the list of the project says whether it is there
    if (item.optional) {
      await read(project);
      if (!project.children?.some((x) => x.isDir && x.path === item.path)) { item.children = []; return; }
    }
    try {
      if (item.packs) item.children = packTree((await api.get('/api/packs/files')).files).children;
      else item.children = (await api.get(`/api/project/tree?path=${encodeURIComponent(item.path)}&depth=1`)).children.map((x) => ({ path: x.path, name: x.name, isDir: x.isDir }));
    } catch (error) { item.children = item.optional ? [] : null; if (!item.optional) say(error); }
  }
  const instrumentRows = () => (S.templates ?? []).filter((t) => isSound(S.tpl[t.id]) && t.id !== 'import-audio')
    .map((t) => ({ path: `block:${t.id}`, name: t.title, isDir: false, block: t.id })).sort((a, b) => a.name.localeCompare(b.name, 'en', { sensitivity: 'base' }));

  async function toggle(item) {
    if (open.has(item.path)) open.delete(item.path); else { open.add(item.path); await read(item); }
    if (!gone) draw();
  }

  function choose(item, { play = playsOnClick() } = {}) {
    chosen = item.path;
    for (const node of list.querySelectorAll('[role=treeitem]')) { const on = node.dataset.path === chosen; node.classList.toggle('on', on); node.setAttribute('aria-selected', String(on)); }
    if (item.isDir || item.block) return;
    showWave(item);
    if (play) player.toggle(item.path).catch(say);
  }

  let waveFor = null;
  async function showWave(item) {
    box.hidden = false;
    title.textContent = item.name; title.title = item.path;
    if (waveFor === item.path) return;
    waveFor = item.path;
    wave.replaceChildren(el('i', { className: 'sounds-head' }));   // the strip is there at once, the picture comes when it is read
    if (item.path.startsWith('pack:')) return;
    let peaks;
    try { peaks = await api.projectFilePeaks(item.path); } catch { return; }
    if (gone || waveFor !== item.path) return;   // another sound was chosen in the meantime
    seconds.set(item.path, peaks.seconds);
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'), line = document.createElementNS('http://www.w3.org/2000/svg', 'polyline');
    svg.setAttribute('viewBox', `0 0 ${Math.max(1, peaks.peaks.length / 2)} 40`); svg.setAttribute('preserveAspectRatio', 'none'); svg.setAttribute('aria-hidden', 'true');
    line.setAttribute('points', peaks.peaks.map((v, i) => `${Math.floor(i / 2)},${20 - v * 18}`).join(' '));
    line.setAttribute('vector-effect', 'non-scaling-stroke');
    svg.append(line); wave.prepend(svg);
    paint();
    const length = list.querySelector(`[data-path="${CSS.escape(item.path)}"] .sounds-length`);
    if (length) length.textContent = `${peaks.seconds.toFixed(1)} s`;
  }

  function paint(now = player.state()) {
    const own = now.path === waveFor;
    const whole = now.duration || seconds.get(waveFor) || 0;
    time.textContent = own && now.error ? now.error : `${(own ? now.time : 0).toFixed(1)} / ${whole.toFixed(1)} s`;
    stopButton.disabled = !now.playing;
    const head = wave.querySelector('.sounds-head');
    if (head) { head.hidden = !(own && now.playing); head.style.left = `${whole ? Math.min(100, now.time / whole * 100) : 0}%`; }
    for (const node of list.querySelectorAll('.playing')) if (node.dataset.path !== now.path || !now.playing) node.classList.remove('playing');
    if (now.playing) list.querySelector(`[data-path="${CSS.escape(now.path ?? '')}"]`)?.classList.add('playing');
  }

  function menu(event, item) {
    event.preventDefault();
    choose(item, { play: false });
    const at = event.currentTarget.getBoundingClientRect(), locked = readOnly();
    const own = !item.path.startsWith('pack:') && !item.block;
    showMenu(event.clientX || at.left + 20, event.clientY || at.bottom, [
      { head: item.name },
      ...(item.isDir ? [{ label: open.has(item.path) ? 'Close' : 'Open', fn: () => toggle(item) }] : []),
      ...(!item.isDir && !item.block ? [{ label: 'Play', fn: () => player.play(item.path).catch(say) }] : []),
      ...(!locked && !item.isDir && !item.block ? [{ label: 'Add as a channel', fn: () => import('./sequencer.js').then((m) => m.addSoundChannel(item.path)).catch(say) }] : []),
      ...(!locked && (item.block || (own && !item.isDir)) ? [{ label: item.block ? 'Add to the song' : 'Add as a block',
        fn: () => (item.block ? addToSong(item) : addAsBlock(item)).catch(say) }] : []),
      ...(own && item.path ? ['-', { label: 'Show in the Project panel', fn: () => document.dispatchEvent(new CustomEvent('ample:reveal-file', { detail: item.path })) }] : []),
    ], { plan: 'plain' });
  }

  function draw() {
    if (gone) return;
    instruments.children = instrumentRows();
    rows = soundRows(roots.filter((r) => !(r.optional && r.children && !r.children.length)), open, search.value);
    const mine = ++drawn;
    const nodes = rows.map(({ item, depth, more }) => {
      if (!item) return el('div', { className: 'sounds-more note', textContent: `${more} more: search to find them` });
      const node = el('div', { className: `sounds-row${item.isDir ? ' dir' : ''}${item.path === chosen ? ' on' : ''}`, role: 'treeitem', draggable: !!item.path && !item.isDir,
        'aria-level': String(depth + 1),
        'aria-selected': String(item.path === chosen), title: item.path || 'The folder of the project' }, [
        el('span', { className: 'sounds-mark', 'aria-hidden': 'true', textContent: item.isDir ? (open.has(item.path) ? '▾' : '▸') : item.block ? '♪' : '∿' }),
        el('span', { className: 'sounds-name', textContent: item.name }),
        ...(item.isDir ? [] : [el('span', { className: 'sounds-length note', textContent: seconds.has(item.path) ? `${seconds.get(item.path).toFixed(1)} s` : '' })]),
      ]);
      node.dataset.path = item.path;
      if (item.isDir) node.setAttribute('aria-expanded', String(open.has(item.path)));
      node.style.paddingInlineStart = `${6 + depth * 14}px`;
      node.onclick = () => { list.focus({ preventScroll: true }); if (item.isDir) { choose(item); toggle(item); } else choose(item); };
      node.ondblclick = () => { if (!item.isDir) addToSong(item).catch(say); };
      node.oncontextmenu = (event) => menu(event, item);
      node.ondragstart = (event) => {
        player.stop();
        if (item.block) { event.dataTransfer.setData('text/plain', item.block); return; }
        beginFileDrag(event, { path: item.path, isDir: false });
      };
      return node;
    });
    if (mine !== drawn) return;
    if (!nodes.length) nodes.push(el('p', { className: 'note', textContent: 'No sound has all of these words. Folders that were not opened yet are not searched.' }));
    list.replaceChildren(...nodes);
    paint();
  }

  list.onkeydown = (event) => {
    const item = rows.find((r) => r.item?.path === chosen)?.item ?? null;
    const go = (by) => {
      const next = neighbour(rows, chosen, by);
      if (!next) return;
      if (next.path === chosen) return;
      choose(next);
      list.querySelector(`[data-path="${CSS.escape(next.path)}"]`)?.scrollIntoView({ block: 'nearest' });
    };
    const keys = {
      ArrowDown: () => go(1), ArrowUp: () => go(-1),
      ArrowRight: () => { if (item?.isDir && !open.has(item.path)) toggle(item); },
      ArrowLeft: () => { if (item?.isDir && open.has(item.path)) toggle(item); },
      Enter: () => { if (!item) return; if (item.isDir) toggle(item); else addToSong(item).catch(say); },
      ' ': () => { if (item && !item.isDir && !item.block) player.toggle(item.path).catch(say); },
      Escape: () => player.stop(),
    };
    if (event.ctrlKey || event.metaKey || event.altKey || !Object.hasOwn(keys, event.key)) return;
    event.preventDefault(); event.stopPropagation();
    keys[event.key]();
  };
  // the folders of the project are read for a search, one level after the other, and only while somebody searches
  let reading = false;
  search.oninput = async () => {
    draw();
    if (reading || !search.value.trim()) return;
    reading = true;
    try {
      const wait = [project, recordings, packs];
      for (let n = 0; wait.length && n < 400 && !gone && search.value.trim(); n++) {
        const next = wait.shift();
        const fresh = !next.children;
        await read(next);
        wait.push(...(next.children ?? []).filter((x) => x.isDir));
        if (fresh) draw();
      }
    } finally { reading = false; }
  };
  search.onkeydown = (event) => { if (event.key === 'ArrowDown') { event.preventDefault(); list.focus(); } };
  wave.onclick = (event) => { const at = wave.getBoundingClientRect(); player.seek((event.clientX - at.left) / at.width).catch(say); };
  const off = player.onSound(paint);
  read(project).then(() => read(recordings)).then(draw);
  draw();
  return {
    update() { for (const r of roots) if (r !== instruments) r.children = null; waveFor = null; Promise.all(roots.filter((r) => open.has(r.path)).map(read)).then(draw); },
    dispose() { gone = true; off(); player.stop(); root.remove(); },
    focus() { search.focus(); search.select(); },
  };
}

let tab = null;
/** The tab Sounds of the left column, in the Nectar layout. It is made once; the browser in it when it is opened the first time. */
export function addSoundsTab(always = false) {
  const bar = document.querySelector('#ltabs'), left = document.querySelector('#left');
  if (!bar || !left || bar.querySelector('[data-l="sounds"]')) return;
  if (!always && behaviour('layout') !== 'nectar') { const end = onBehaviour(() => { if (behaviour('layout') === 'nectar') { end(); addSoundsTab(); } }); return; }
  const pane = el('div', { id: 'pane-sounds' });
  pane.style.display = 'none';
  left.insertBefore(pane, left.querySelector('#lgrip'));
  const button = el('button', { role: 'tab', 'aria-selected': 'false', 'aria-label': 'Sounds', title: 'Sounds: click to hear, drag to use', textContent: '♪' });
  button.dataset.l = 'sounds';
  bar.append(button);
  const others = () => [...bar.querySelectorAll('button')].filter((b) => b !== button);
  button.onclick = () => {
    for (const other of others()) { other.classList.remove('on'); other.setAttribute('aria-selected', 'false'); }
    for (const other of left.querySelectorAll(':scope > [id^="pane-"]')) other.style.display = other === pane ? '' : 'none';
    button.classList.add('on'); button.setAttribute('aria-selected', 'true');
    tab ??= mountSounds(pane);
  };
  bar.addEventListener('click', (event) => {
    if (!event.target.closest('button') || event.target.closest('button') === button) return;
    pane.style.display = 'none'; button.classList.remove('on'); button.setAttribute('aria-selected', 'false');
  });
  onBehaviour(() => {
    const nectar = behaviour('layout') === 'nectar';
    button.hidden = !nectar;
    if (!nectar && button.classList.contains('on')) bar.querySelector('button')?.click();
  });
  button.click();
}
/** F8 in the Nectar layout: the search of the sounds. */
export function focusSounds() { document.querySelector('#ltabs [data-l="sounds"]')?.click(); tab?.focus(); }
