import { api } from './api.js';
import { el, toast } from './ui.js';
import { S, build, dirty, errors, flat, stopBuild, subscribe } from './store.js';
import { masterTakeOf } from '../lib/transport-model.mjs';
import { download as downloadTake } from './player.js';
import { saveFile } from './sound-source.js';

const download = (address) => saveFile(address).catch((error) => toast(error.message || String(error)));
export function exportOriginal(item) { download(`/api/project/export?path=${encodeURIComponent(item.path)}`); }

/** Keep conversion/compression visible and cancellable without buffering the download in the browser. */
/** What a WAV export does with the sound (kept in the browser): depth 16, 24 or 32 (float), the master limiter and TPDF dither. */
export const exportChoice = () => {
  try { return { depth: 24, limiter: true, dither: true, ...JSON.parse(localStorage.getItem('ample.export') || '{}') }; } catch { return { depth: 24, limiter: true, dither: true }; }
};
export const setExportChoice = (choice) => localStorage.setItem('ample.export', JSON.stringify(choice));

/** The dialog of the WAV choices: depth, master limiter (off only for 32-bit float) and dither. */
export function exportOptionsDialog() {
  const now = exportChoice();
  const choices = [[16, '16 bit'], [24, '24 bit'], [32, '32 bit float']];
  const options = choices.map(([v, text]) => el('option', { value: String(v), textContent: text, selected: v === now.depth }));
  const depth = el('select', { 'aria-label': 'Bit depth' }, options);
  const limiter = el('input', { type: 'checkbox', checked: now.limiter, 'aria-label': 'Limiter' });
  const dither = el('input', { type: 'checkbox', checked: now.dither, 'aria-label': 'Dither' });
  const sync = () => { limiter.disabled = depth.value !== '32'; if (limiter.disabled) limiter.checked = true; };
  depth.onchange = sync; sync();
  const ok = el('button', { type: 'button', className: 'primary', textContent: 'Save' });
  const cancel = el('button', { type: 'button', textContent: 'Cancel' });
  const head = el('div', { className: 'tx-head' }, [el('h2', { textContent: 'WAV export' })]);
  const box = el('dialog', { className: 'tx-dialog', 'aria-label': 'WAV export options' }, [head,
    el('div', { className: 'tx-body' }, [el('label', { textContent: 'Depth ' }, [depth]), el('label', { textContent: ' Limiter ' }, [limiter]), el('label', { textContent: ' Dither ' }, [dither])]),
    el('div', { className: 'tx-foot' }, [cancel, ok])]);
  document.body.append(box); box.showModal();
  ok.onclick = () => { setExportChoice({ depth: Number(depth.value), limiter: limiter.checked, dither: dither.checked }); box.close(); };
  cancel.onclick = () => box.close();
  box.addEventListener('close', () => box.remove());
}

export async function exportAs(item, format) {
  const heading = el('h2', { textContent: `Export as ${format.toUpperCase()}` });
  const step = el('p', { textContent: 'Preparing export...', role: 'status', 'aria-live': 'polite' });
  const progress = el('progress', { max: 1, 'aria-label': 'Export progress' });
  const stats = el('p', { className: 'dim' });
  const cancel = el('button', { type: 'button', textContent: 'Cancel export' });
  const close = el('button', { type: 'button', className: 'tx-x', textContent: '✕', 'aria-label': 'Cancel export' });
  const body = el('div', { className: 'tx-body' }, [el('p', { textContent: item.path }), step, progress, stats]);
  const foot = el('div', { className: 'tx-foot' }, [cancel]);
  const box = el('dialog', { className: 'tx-dialog project-export-dialog', 'aria-label': `Export ${item.name}` }, [el('div', { className: 'tx-head' }, [heading, el('span', { className: 'sp' }), close]), body, foot]);
  document.body.append(box); box.showModal();
  let id = null, cancelled = false, terminal = false;
  const requestCancel = async () => {
    if (terminal) { box.close(); return; }
    cancelled = true; cancel.disabled = true; step.textContent = 'Cancelling export...';
    if (id) try { await api.post('/api/project/export/cancel', { id }); } catch (error) { toast(error.message); cancel.disabled = false; }
  };
  cancel.onclick = requestCancel; close.onclick = requestCancel;
  box.addEventListener('cancel', (event) => { if (!terminal) { event.preventDefault(); requestCancel(); } });
  box.addEventListener('close', () => box.remove());
  try {
    const choice = exportChoice();
    const wavChoice = format === 'wav' ? { bitDepth: choice.depth, limiter: choice.limiter, dither: choice.dither } : {};
    let job = await api.post('/api/project/export', { path: item.path, format, ...wavChoice });
    id = job.id;
    if (cancelled) await api.post('/api/project/export/cancel', { id });
    while (true) {
      step.textContent = cancelled && job.state === 'running' ? 'Cancelling export...' : job.step;
      if (job.fraction == null || job.step === 'Counting files') progress.removeAttribute('value'); else progress.value = job.fraction;
      stats.textContent = `${Math.floor(job.elapsedSeconds)}s${format === 'zip' ? ` · ${job.files}/${job.totalFiles} files` : ''} · ${(job.bytes / 1048576).toFixed(1)} MB${job.totalBytes ? ` / ${(job.totalBytes / 1048576).toFixed(1)} MB` : ''}${job.audioSeconds ? ` · ${job.audioSeconds.toFixed(1)}s audio converted` : ''}`;
      if (job.state !== 'running') {
        terminal = true; cancel.disabled = false; cancel.textContent = 'Close'; close.setAttribute('aria-label', 'Close');
        if (job.state === 'ready' && !cancelled) {
          progress.value = 1;
          const url = `/api/project/export/download?id=${encodeURIComponent(id)}`;
          foot.prepend(el('button', { type: 'button', className: 'primary', textContent: 'Download again', onclick: () => download(url) }));
          download(url);
        }
        break;
      }
      await new Promise((resolve) => setTimeout(resolve, 350));
      job = await api.get(`/api/project/export/status?id=${encodeURIComponent(id)}`);
    }
  } catch (error) {
    terminal = true; step.textContent = error.message || 'Export failed.'; cancel.disabled = false; cancel.textContent = 'Close'; close.setAttribute('aria-label', 'Close');
    if (id) api.post('/api/project/export/cancel', { id }).catch(() => {});
  }
}

/** The master of the whole song as it is now, built at full quality, or null when it has to be built first. */
function currentMaster() {
  const made = S.build.master;
  const whole = made && !made.range && made.intent !== 'preview' && made.text === S.doc?.text && !Object.values(S.build.status || {}).some((s) => s?.status === 'failed');
  return whole ? masterTakeOf(S.build.takes || {}, flat().nodes.map((n) => n.id), flat().nodes) : null;
}

/**
 * Exports the open song as WAV or MP3: builds it first when it is not built as it stands, with the progress and Cancel in this window, and then hands the file to the browser. The song
 * is not saved or changed by it.
 */
export async function exportSong(format) {
  if (!S.path || !S.doc) { toast('Open a song first.'); return; }
  const kind = format.toUpperCase();
  const step = el('p', { id: 'song-export-step', textContent: 'Preparing...', role: 'status', 'aria-live': 'polite' });
  const progress = el('progress', { max: 1, 'aria-label': 'Export progress' });
  const cancel = el('button', { type: 'button', id: 'song-export-cancel', textContent: 'Cancel' });
  const foot = el('div', { className: 'tx-foot' }, [cancel]);
  const box = el('dialog', { id: 'song-export', className: 'tx-dialog project-export-dialog', 'aria-label': `Export the song as ${kind}` }, [
    el('div', { className: 'tx-head' }, [el('h2', { textContent: `Export the song as ${kind}` })]),
    el('div', { className: 'tx-body' }, [el('p', { textContent: `${S.path}${dirty() ? ' (with the changes that are not saved)' : ''}` }), step, progress]), foot,
  ]);
  document.body.append(box);
  box.showModal();
  let running = true, stopped = false, building = false;
  const show = () => {
    if (!building) return;
    const total = S.build.queued?.size || 0, done = S.build.completed?.size || 0;
    step.textContent = total ? `Building the song: ${done} of ${total} blocks` : 'Building the song...';
    if (total) progress.value = done / total; else progress.removeAttribute('value');
  };
  const unlisten = subscribe(show);
  const stop = () => { if (!running) { box.close(); return; } stopped = true; if (building) stopBuild(); };
  cancel.onclick = stop;
  box.addEventListener('cancel', (event) => { if (running) { event.preventDefault(); stop(); } });
  box.addEventListener('close', () => { unlisten(); box.remove(); });
  const end = (text) => { running = false; step.textContent = text; cancel.textContent = 'Close'; progress.hidden = true; };
  try {
    const [first] = errors();
    if (first) {
      end(`The song has an error, so it cannot be built: ${first.message}`);
      foot.prepend(el('button', { type: 'button', className: 'primary', textContent: `Go to line ${first.line}`,
        onclick: () => { box.close(); import('./source.js').then((m) => m.gotoLine(first.line)); } }));
      return;
    }
    let take = currentMaster();
    if (!take) {
      building = true;
      show();
      const report = await build();
      building = false;
      take = report?.masterTakeId ?? report?.MasterTakeId ?? null;
      const failed = (report?.blocks || []).filter((b) => (b.status ?? b.Status) === 'failed').map((b) => b.block ?? b.Block);
      if (stopped) { end('Stopped. Nothing was exported.'); return; }
      if (!take || failed.length) {
        end(failed.length ? `These blocks could not be built: ${failed.join(', ')}. Nothing was exported.` : S.build.error || 'The song has no sound to export yet.');
        return;
      }
    }
    if (stopped) { end('Stopped. Nothing was exported.'); return; }
    step.textContent = `Writing the ${kind}...`;
    progress.removeAttribute('value');
    const name = S.path.slice(S.path.lastIndexOf('/') + 1).replace(/\.amplet$/i, '');
    const written = await downloadTake(take, format, name);
    end(written ? `${kind} is ready: your browser has the file.` : `The ${kind} could not be written; the message says why.`);
  } catch (error) { end(error.message || 'The export failed.'); } finally { building = false; }
}
