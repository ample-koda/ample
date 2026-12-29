import { registerPlaybackAudio } from './playback-volume.js';
// Choosing the part of an audio file that an import-audio block uses (its start and end): the waveform of the file, a drag to select a region, handles to move
// the start and the end, the mouse wheel to zoom (Shift + wheel to move along), a preview of just that part (once or repeated) and Apply, which writes start
// and end to the block. @ample:clipper

import { stop as stopPlayer } from './player.js';
import { el } from './ui.js';
import { clipRange, isWhole, panned, secondsOf, withEnd, withSpan, withStart, zoomed, zoomedToPart } from '../lib/clip-range.mjs';
import { readSound } from './sound-source.js';

const WIDTH = 720, HEIGHT = 120, GRAB = 8;

/**
 * Opens the dialog for a project audio file. Resolves with { start, end, whole } in seconds when the part is applied, or null when it is cancelled.
 * @param {string} path project path of the audio file
 * @param {{ start?: string, end?: string }} current the values the block has now (empty: the whole file)
 * @param {{ url?: string }} [source] the audio to show when it is not a file of the project (the take that feeds a cut block); `path` is then only its label
 */
export async function chooseAudioPart(path, current = {}, source = {}) {
  stopPlayer();
  const url = source.url || `/api/project/audio?path=${encodeURIComponent(path)}`;
  const answer = await readSound(url);
  if (!answer.ok) throw new Error(`The sound could not be read (${answer.status}).`);
  const sound = await answer.blob();
  const buffer = await new OfflineAudioContext(1, 1, 44100).decodeAudioData(await sound.arrayBuffer());
  const soundAddress = URL.createObjectURL(sound);
  const data = buffer.getChannelData(0);
  let r = clipRange(buffer.duration, current.start, current.end);   // the part, and what the waveform shows of the file

  const dialog = el('dialog', { className: 'clipper', 'aria-labelledby': 'clipper-title' });
  const canvas = el('canvas', { width: WIDTH, height: HEIGHT, className: 'clipper-wave', title: 'Drag over the waveform to choose a part, drag the yellow handles to adjust it, scroll to zoom (Shift + scroll to move along)' });
  const startInput = el('input', { type: 'number', min: 0, step: 0.01, 'aria-label': 'Start in seconds' });
  const endInput = el('input', { type: 'number', min: 0, step: 0.01, 'aria-label': 'End in seconds' });
  const repeat = el('input', { type: 'checkbox', checked: true, 'aria-label': 'Repeat the preview' });
  const playButton = el('button', { type: 'button', textContent: '▶ Preview part' });
  const info = el('span', { className: 'note' });
  const audio = registerPlaybackAudio(new Audio(soundAddress));
  let timer = 0;

  const x = (time) => ((time - r.viewStart) / (r.viewEnd - r.viewStart)) * WIDTH;
  const at = (px) => r.viewStart + (px / WIDTH) * (r.viewEnd - r.viewStart);

  const draw = (playhead = null) => {
    const g = canvas.getContext('2d');
    g.clearRect(0, 0, WIDTH, HEIGHT);
    g.fillStyle = 'rgba(86,160,240,.18)'; g.fillRect(x(r.start), 0, x(r.end) - x(r.start), HEIGHT);
    // one min and max per pixel column of what is shown
    const perColumn = ((r.viewEnd - r.viewStart) * buffer.sampleRate) / WIDTH, mid = HEIGHT / 2;
    g.fillStyle = '#56a0f0';
    for (let column = 0; column < WIDTH; column++) {
      const from = Math.floor(r.viewStart * buffer.sampleRate + column * perColumn), to = Math.min(data.length, Math.max(from + 1, Math.floor(from + perColumn)));
      let lo = 0, hi = 0;
      const stride = Math.max(1, Math.floor((to - from) / 64));   // enough samples to see the shape, not all of them
      for (let i = from; i < to; i += stride) { const v = data[i]; if (v < lo) lo = v; if (v > hi) hi = v; }
      g.fillRect(column, mid + lo * mid, 1, Math.max(1, (hi - lo) * mid));
    }
    g.fillStyle = '#e8c35b';
    g.fillRect(x(r.start) - 1, 0, 3, HEIGHT); g.fillRect(x(r.end) - 2, 0, 3, HEIGHT);
    g.fillRect(x(r.start) - 1, 0, 9, 10); g.fillRect(x(r.end) - 8, HEIGHT - 10, 9, 10);   // the grips of the handles
    if (playhead !== null) { g.fillStyle = '#fff'; g.fillRect(x(playhead), 0, 1, HEIGHT); }
    const [start, end, long, total, from, to] = [r.start, r.end, r.end - r.start, r.total, r.viewStart, r.viewEnd].map((s) => s.toFixed(2));
    info.textContent = `${start} s to ${end} s · ${long} s of ${total} s · showing ${from} to ${to} s`;
  };
  const sync = () => { startInput.value = r.start.toFixed(2); endInput.value = r.end.toFixed(2); draw(); };
  const choose = (next) => { r = next; sync(); };
  const show = (next) => { r = next; draw(); };
  const stopPreview = () => { clearInterval(timer); audio.pause(); playButton.textContent = '▶ Preview part'; draw(); };
  const play = () => {
    if (!audio.paused) { stopPreview(); return; }
    audio.currentTime = r.start; audio.play();
    playButton.textContent = '■ Stop preview';
    timer = setInterval(() => {
      if (audio.currentTime >= r.end - 0.01) { if (repeat.checked) audio.currentTime = r.start; else { stopPreview(); return; } }
      draw(audio.currentTime);
    }, 30);
  };

  const scale = () => WIDTH / canvas.getBoundingClientRect().width;
  const localX = (event) => (event.clientX - canvas.getBoundingClientRect().left) * scale();
  const handleAt = (px) => (Math.abs(px - x(r.start)) <= GRAB ? 'start' : Math.abs(px - x(r.end)) <= GRAB ? 'end' : null);

  canvas.onpointermove = (event) => { if (!canvas.hasPointerCapture(event.pointerId)) canvas.style.cursor = handleAt(localX(event)) ? 'ew-resize' : 'crosshair'; };
  canvas.onpointerdown = (event) => {
    canvas.setPointerCapture(event.pointerId);
    const px = localX(event), grabbed = handleAt(px), anchor = at(px);
    if (!grabbed) choose(withSpan(r, anchor, anchor));
    canvas.onpointermove = (move) => {
      const here = at(localX(move));
      choose(grabbed === 'start' ? withStart(r, here) : grabbed === 'end' ? withEnd(r, here) : withSpan(r, anchor, here));
    };
    canvas.onpointerup = () => { canvas.onpointermove = null; canvas.onpointerup = null; canvas.onpointermove = (m) => { if (!canvas.hasPointerCapture(m.pointerId)) canvas.style.cursor = handleAt(localX(m)) ? 'ew-resize' : 'crosshair'; }; };
  };
  // the wheel zooms around the pointer; with Shift it moves along the file
  canvas.onwheel = (event) => {
    event.preventDefault();
    show(event.shiftKey ? panned(r, (event.deltaY || event.deltaX) / 500) : zoomed(r, at(localX(event)), event.deltaY < 0 ? 0.8 : 1.25));
  };
  startInput.onchange = () => choose(withStart(r, secondsOf(startInput.value)));
  endInput.onchange = () => choose(withEnd(r, secondsOf(endInput.value)));
  playButton.onclick = play;

  const whole = el('button', { type: 'button', textContent: 'Whole file', onclick: () => choose({ ...r, start: 0, end: r.total }) });
  const zoomPart = el('button', { type: 'button', textContent: 'Zoom to part', title: 'Show just the chosen part', onclick: () => show(zoomedToPart(r)) });
  const zoomAll = el('button', { type: 'button', textContent: 'Show all', onclick: () => show({ ...r, viewStart: 0, viewEnd: r.total }) });
  const apply = el('button', { type: 'button', className: 'primary', textContent: 'Use this part' });
  const cancel = el('button', { type: 'button', textContent: 'Cancel' });
  dialog.append(
    el('h2', { id: 'clipper-title', textContent: 'Choose the part to use' }),
    el('p', { className: 'note', textContent: path }),
    canvas,
    el('div', { className: 'row' }, [el('label', {}, ['Start ', startInput, ' s']), el('label', {}, ['End ', endInput, ' s']), whole, zoomPart, zoomAll]),
    el('div', { className: 'row' }, [info]),
    el('div', { className: 'row' }, [playButton, el('label', {}, [repeat, ' repeat']), el('span', { className: 'sp' }), cancel, apply]),
  );
  document.body.append(dialog);
  sync();
  return new Promise((resolve) => {
    const close = (value) => { clearInterval(timer); audio.pause(); audio.removeAttribute('src'); URL.revokeObjectURL(soundAddress); dialog.close(); dialog.remove(); resolve(value); };
    apply.onclick = () => close({ total: r.total, start: Number(r.start.toFixed(2)), end: Number(r.end.toFixed(2)), whole: isWhole(r) });
    cancel.onclick = () => close(null);
    dialog.oncancel = (event) => { event.preventDefault(); close(null); };
    dialog.showModal();
  });
}
