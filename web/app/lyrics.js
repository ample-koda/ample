// The lyrics editor: a full-screen editor for the file a lyrics block points at ("[bar 9] text" per line), with checks against
// the block's placement, a timing strip, import and export of .lrc and .srt text, undo and redo, and two ways back:
// "Apply and back" (writes the file, journaled) and "Undo and back". @ample:lyrics-editor

import { readText, writeText } from './text-write.js';
import { infoNote } from './studio/panels/info.js';
import { $, ask, el, toast } from './ui.js';
import { S, edit, refreshInputs } from './store.js';
import { registerView, setView } from './views.js';
import { onPlayer } from './player.js';
import { TAGS, currentRowIndex, exportLrc, importLyrics, isSorted, lyricChecks, lyricsText, nextBar, parseLyrics, sortByTime, timedRows } from './lyrics-model.js';
import { createSaveControl } from './savecontrol.js';
import { songPlaces } from './song-time.js';

const L = { node: null, file: '', rows: [], snap: '', version: null, unit: 'bars', sel: -1, undo: [], redo: [], auto: true, bad: [] };
const tempo = () => (S.doc && S.doc.project ? S.doc.project.tempo : 120);
const barSec = (b) => songPlaces().secondsAt(b);
const secBar = (s) => Math.round(songPlaces().barsAt(s) * 100) / 100;

const sorted = () => isSorted(L.rows);

export async function openLyrics(node) {
  let file = node.params.file;
  if (!file) {
    // A lyrics block without a file gets its own: lyrics/<block name>.lyr, named in the song; the file is created when you apply.
    file = `lyrics/${node.id}.lyr`;
    if (!(await edit([{ type: 'setParameter', block: node.id, name: 'file', value: file }]))) return;
  }
  let read;
  try { read = await readText(file); } catch (e) { toast(e.message); return; }   // an empty editor for a file that could not be read would look like a file without lyrics
  L.node = node; L.file = file;
  show(read);
  setView('lyr');
}

/** Shows the text of the file in the editor: the next write is made for this version of it. */
function show({ text, version }) {
  L.snap = text; L.version = version;
  const r = parseLyrics(text);
  L.rows = r.rows; L.bad = r.bad; L.unit = 'bars'; L.sel = -1; L.undo = []; L.redo = [];
  if (r.bad.length) toast(`Line(s) ${r.bad.join(', ')} of the lyrics file are not in the [bar N] text format and are not shown.`);
}

const push = () => { const s = JSON.stringify(L.rows); if (L.undo.length && L.undo[L.undo.length - 1] === s) return; L.undo.push(s); L.redo = []; if (L.undo.length > 200) L.undo.shift(); updateUR(); };
function undoStep() { while (L.undo.length && L.undo[L.undo.length - 1] === JSON.stringify(L.rows)) L.undo.pop(); if (!L.undo.length) { toast('Nothing left to undo in this session.'); return; } L.redo.push(JSON.stringify(L.rows)); L.rows = JSON.parse(L.undo.pop()); render(); }
function redoStep() { if (!L.redo.length) { toast('Nothing to redo.'); return; } L.undo.push(JSON.stringify(L.rows)); L.rows = JSON.parse(L.redo.pop()); render(); }
function updateUR() { const u = $('#ly-undo'); const r = $('#ly-redo'); if (u) { u.disabled = !L.undo.length; u.textContent = `↶ Undo (${L.undo.length})`; } if (r) { r.disabled = !L.redo.length; r.textContent = `↷ Redo (${L.redo.length})`; } }

function sortRows(quiet) {
  if (sorted()) return;
  push();
  L.rows = sortByTime(L.rows);
  L.sel = -1;
  if (!quiet) { render(); toast('Sorted by time (lines with the same bar keep their order). Undo brings the old order back.'); }
}

function addLine() {
  push();
  L.rows.push({ bar: nextBar(L.rows, L.node.parts[0]?.at ?? 1), text: '' });
  L.sel = L.rows.length - 1;
  render();
}

function render() {
  const root = $('#ly');
  if (!L.node) return;
  root.innerHTML = '';
  const bar = el('div', { className: 'bmbar' });
  const unit = el('span', { className: 'row', style: 'margin:0' }, [['bars', 'bars'], ['seconds', 'seconds']].map(([k, l]) => el('button', { textContent: l, className: L.unit === k ? 'on' : '', onclick: () => { L.unit = k; render(); } })));
  const autoBox = Object.assign(el('input', { type: 'checkbox', checked: L.auto, style: 'width:auto' }), { onchange: (e) => { L.auto = e.target.checked; } });
  bar.append(
    el('button', { id: 'ly-undoback', textContent: '← Undo and back', title: 'Throw away the changes made in this editor and go back', onclick: undoBack }),
    el('b', { textContent: `Lyrics: ${L.node.title}   ${L.file}` }),
    createSaveControl(),
    el('button', { id: 'ly-undo', textContent: '↶ Undo (0)', onclick: undoStep }),
    el('button', { id: 'ly-redo', textContent: '↷ Redo (0)', onclick: redoStep }),
    unit,
    el('button', { id: 'ly-sort', textContent: 'Sort by time', onclick: () => sortRows(false), disabled: sorted() }),
    el('label', { title: 'Sort the lines by time automatically when you press Apply and back', style: 'white-space:nowrap' }, [autoBox, ' sort on apply']),
    el('button', { textContent: 'Import...', onclick: askImport }),
    el('button', { textContent: 'Export .lrc', onclick: exportLyrics }),
    el('span', { className: 'sp' }),
    el('span', { id: 'ly-status', className: 'note', style: 'margin:0' }),
    el('button', {
      id: 'ly-apply', textContent: 'Apply and back →', className: 'primary', onclick: applyBack,
      title: 'Write the lyrics file (journaled, not a checkpoint) and go back to the node editor',
    }),
  );
  const body = el('div', { className: 'lybody' });
  const left = el('div', { className: 'lyleft' });
  const right = el('div', { className: 'lyright', id: 'ly-right' });
  const tbl = el('div', { className: 'lytbl' });
  tbl.append(el('div', { className: 'lyrow lyhead' }, ['#', L.unit === 'bars' ? 'bar' : 'seconds', 'text', L.unit === 'bars' ? 'seconds' : 'bar', ''].map((t) => el('span', { textContent: t }))));
  L.rows.forEach((r, i) => {
    const row = el('div', { className: `lyrow${i === L.sel ? ' sel' : ''}${r.tag ? ' lytag' : ''}` });
    row.dataset.index = i;
    if (r.tag) {
      const tag = el('input', { value: r.text, placeholder: '[Verse]', className: 'lytxt', title: 'A section tag: it is not sung, it tells ACE what comes next', style: 'font-weight:600' });
      tag.setAttribute('list', 'ly-tags');
      tag.onfocus = () => { push(); L.sel = i; };
      tag.oninput = () => { r.text = tag.value; live(); };
      tag.onchange = () => { const w = tag.value.trim().replace(/^[?|]?$/g, ''); r.text = w ? `[${w}]` : ''; tag.value = r.text; live(); };
      const tacts = el('span', { className: 'lyacts' }, [
        el('button', { textContent: '↑', title: 'Move up', onclick: () => { push(); if (i) { [L.rows[i - 1], L.rows[i]] = [L.rows[i], L.rows[i - 1]]; L.sel = i - 1; render(); } } }),
        el('button', { textContent: '↓', title: 'Move down', onclick: () => { push(); if (i < L.rows.length - 1) { [L.rows[i + 1], L.rows[i]] = [L.rows[i], L.rows[i + 1]]; L.sel = i + 1; render(); } } }),
        el('span'),
        el('button', { textContent: '✕', title: 'Delete this tag', onclick: () => { push(); L.rows.splice(i, 1); L.sel = -1; render(); } }),
      ]);
      row.append(el('span', { textContent: i + 1, className: 'note' }), el('span', { textContent: '§', className: 'note', title: 'section tag' }), tag, el('span', { className: 'alt note', textContent: 'tag' }), tacts);
      tbl.append(row);
      return;
    }
    const num = el('input', { type: 'number', step: L.unit === 'bars' ? 0.25 : 0.5, min: L.unit === 'bars' ? 1 : 0, value: L.unit === 'bars' ? r.bar : Math.round(barSec(r.bar) * 100) / 100 });
    num.onfocus = () => { push(); L.sel = i; };
    num.oninput = () => { const v = Number(num.value); if (!Number.isNaN(v)) { r.bar = L.unit === 'bars' ? v : secBar(v); row.querySelector('.alt').textContent = L.unit === 'bars' ? `${barSec(r.bar).toFixed(2)} s` : `bar ${r.bar}`; live(); } };
    const txt = el('input', { value: r.text, placeholder: 'lyric line...', className: 'lytxt' });
    txt.onfocus = () => { push(); L.sel = i; };
    txt.oninput = () => { r.text = txt.value; live(); };
    const acts = el('span', { className: 'lyacts' }, [
      el('button', { textContent: '↑', title: 'Move up', onclick: () => { push(); if (i) { [L.rows[i - 1], L.rows[i]] = [L.rows[i], L.rows[i - 1]]; L.sel = i - 1; render(); } } }),
      el('button', { textContent: '↓', title: 'Move down', onclick: () => { push(); if (i < L.rows.length - 1) { [L.rows[i + 1], L.rows[i]] = [L.rows[i], L.rows[i + 1]]; L.sel = i + 1; render(); } } }),
      el('button', { textContent: '+', title: 'Insert a line after this one', onclick: () => { push(); L.rows.splice(i + 1, 0, { bar: r.bar + 2, text: '' }); L.sel = i + 1; render(); } }),
      el('button', { textContent: '✕', title: 'Delete this line', onclick: () => { push(); L.rows.splice(i, 1); L.sel = -1; render(); } }),
    ]);
    row.append(el('span', { textContent: i + 1, className: 'note' }), num, txt, el('span', { className: 'alt note', textContent: L.unit === 'bars' ? `${barSec(r.bar).toFixed(2)} s` : `bar ${r.bar}` }), acts);
    tbl.append(row);
  });
  left.append(el('datalist', { id: 'ly-tags' }, TAGS.map((x) => el('option', { value: x }))), tbl, el('div', { className: 'row' }, [
    el('button', { id: 'ly-add-tag', textContent: '+ Add a tag', title: 'Add a section tag such as [Verse] or [Chorus] before the selected line (or at the end)', onclick: () => { push(); L.rows.splice(L.sel >= 0 ? L.sel : L.rows.length, 0, { tag: true, text: '[Verse]' }); render(); } }),
    el('button', { id: 'ly-add', textContent: '+ Add a line', onclick: addLine }),
    infoNote('A bar can be fractional (9.5 = halfway through bar 9). The file stays a plain text file: [bar 9] text.', 'About the lyrics file'),
  ]));
  right.append(el('h4', { textContent: 'Checks', style: 'padding:0' }), el('div', { id: 'ly-checks' }), el('h4', { textContent: 'Timing view', style: 'padding:0;margin-top:12px' }), el('div', { id: 'ly-strip', className: 'lystrip' }), el('p', { className: 'note', id: 'ly-strip-note' }), el('h4', { textContent: 'This block', style: 'padding:0;margin-top:12px' }), el('div', { className: 'note', id: 'ly-block' }));
  body.append(left, right);
  root.append(bar, body);
  live();
}

function live() {
  const ck = $('#ly-checks');
  if (!ck) return;
  ck.innerHTML = '';
  const cs = lyricChecks(L.rows, L.node, barSec);
  cs.forEach((c) => {
    const r = el('div', { className: `seerr ${c.sev}`, textContent: `${{ error: '● ', warning: '▲ ', info: 'ℹ ' }[c.sev]}${c.msg}`, style: 'cursor:pointer' });
    r.onclick = () => { if (c.i >= 0) { L.sel = c.i; const t = document.querySelectorAll('.lyrow')[c.i + 1]; if (t) t.querySelector('input.lytxt').focus(); } };
    ck.append(r);
  });
  updateUR();
  const sb = $('#ly-sort');
  if (sb) sb.disabled = sorted();
  const nE = cs.filter((c) => c.sev === 'error').length;
  const nW = cs.filter((c) => c.sev === 'warning').length;
  $('#ly-status').textContent = `${nE} error(s), ${nW} warning(s) · ${timedRows(L.rows).length} lines${lyricsText(L.rows) !== L.snap ? ' · not applied' : ''}`;
  const seg = L.node.parts[0];
  const a = seg ? seg.at : 1;
  const b = seg ? seg.at + seg.length : Math.max(a + 8, ...timedRows(L.rows).map((x) => x.r.bar + 2));
  const strip = $('#ly-strip');
  strip.innerHTML = '';
  const pos = (bar2) => Math.max(0, Math.min(100, ((bar2 - a) / (b - a)) * 100));
  strip.append(el('div', { className: 'lypart', style: 'left:0;width:100%' }));
  L.rows.forEach((r, i) => {
    if (r.tag) return;
    const bad = cs.find((c) => c.i === i && c.sev !== 'info');
    const t = el('i', { title: `line ${i + 1} at bar ${r.bar}: ${r.text}`, style: `left:${pos(r.bar)}%;background:${bad ? (bad.sev === 'error' ? 'var(--bad)' : 'var(--warn)') : 'var(--acc)'}` });
    t.dataset.i = i;
    t.onclick = () => { L.sel = i; const e = document.querySelectorAll('.lyrow')[i + 1]; if (e) e.querySelector('input.lytxt').focus(); };
    strip.append(t);
  });
  $('#ly-strip-note').textContent = `bar ${a} to ${b} (the placement of this lyrics block: ${seg ? `at ${seg.at} for ${seg.length}` : 'none, using the lines themselves'}), ${barSec(b).toFixed(1)} s at the end`;
  $('#ly-block').textContent = `${L.node.title} · ${L.node.params.lang || '-'} · timing ${L.node.params.timing || '-'} · first5s ${L.node.params.first5s || '-'} · tempo ${tempo()}`;
}

async function applyBack() {
  if (L.auto && !sorted()) sortRows(true);
  const errs = lyricChecks(L.rows, L.node, barSec).filter((c) => c.sev === 'error');
  if (errs.length) { toast(`Fix the ${errs.length} error(s) first: ${errs[0].msg}.`); return; }
  try {
    const done = await writeText({ path: L.file, text: lyricsText(L.rows), base: L.snap, version: L.version });
    if (done.choice === 'cancel') return;
    if (done.choice === 'other') { show(done); render(); toast(`Kept ${L.file} as it is.`); return; }
    refreshInputs().catch(() => {});
  } catch (e) { toast(e.message); return; }
  toast('Lyrics written (journaled in AMPLE Redux; Save makes a checkpoint of the song files).');
  back();
}

async function undoBack() {
  if (lyricsText(L.rows) === L.snap || (!L.rows.length && !L.snap)) { back(); return; }
  const ok = await ask('Undo and back', 'Throw away the changes made in this editor session?', [{ label: 'Keep editing', value: false }, { label: 'Undo and back', value: true, primary: true }]);
  if (ok) { back(); toast('Changes discarded.'); }
}

function back() { L.node = null; setView('blocks', true); }

async function askImport() {
  const ta = el('textarea', { rows: 8, placeholder: '[00:21.00] first line\n[00:25.50] second line\n\nor an .srt:\n1\n00:00:21,000 --> 00:00:25,000\nfirst line', style: 'width:100%;font:12px ui-monospace,Consolas,monospace' });
  const v = await ask('Import lyrics', `Paste .lrc or .srt text. Times become bars at the project tempo (${tempo()} bpm), counted from the start of the song.`, [{ label: 'Cancel', value: false }, { label: 'Append', value: 'append' }, { label: 'Replace all', value: 'replace', primary: true }], [ta]);
  if (!v) return;
  const rows = importLyrics(ta.value, (seconds) => songPlaces().barsAt(seconds));
  if (!rows.length) { toast('Nothing recognised: expected [mm:ss.xx] lines or .srt blocks.'); return; }
  push();
  L.rows = v === 'replace' ? rows : L.rows.concat(rows);
  render();
  toast(`Imported ${rows.length} line(s).`);
}

function exportLyrics() {
  const t = exportLrc(L.rows, barSec);
  ask('Export .lrc', `Line timing as .lrc (seconds from the song start at ${tempo()} bpm). Select and copy.`, [{ label: 'Close', value: 1, primary: true }], [el('textarea', { rows: 8, readOnly: true, value: t, id: 'ly-export', style: 'width:100%;font:12px ui-monospace,Consolas,monospace' })]);
}

// The line that is being sung gets the class "now" while a take plays (no audio is involved: it only reads the player time).
function markNow(st) {
  const rows = document.querySelectorAll('#ly .lyrow:not(.lyhead)');
  const at = L.node && st.playing ? currentRowIndex(L.rows, secBar(st.time)) : -1;
  rows.forEach((row, i) => row.classList.toggle('now', i === at));
}

export function initLyrics() {
  registerView('lyr', render);
  onPlayer(markNow);
  addEventListener('keydown', (e) => {
    if (!L.node || $('#ly').style.display === 'none') return;
    const t = (e.target.tagName || '').toLowerCase();
    if (t === 'input' || t === 'textarea' || t === 'select') return;
    const k = e.key.toLowerCase();
    if ((e.ctrlKey || e.metaKey) && k === 'z') { e.preventDefault(); if (e.shiftKey) redoStep(); else undoStep(); }
    if ((e.ctrlKey || e.metaKey) && k === 'y') { e.preventDefault(); redoStep(); }
  });
}
