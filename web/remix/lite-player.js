// The sound strip and the player controls of the transport bar: the waveform of the built sound (click or drag in it to jump), the play button, the time, loop, volume and meter.
// It drives the <audio> element of the page (which stays in the page, hidden): the page keeps calling audio.play() and audio.src, this only shows it.
// On a phone the strip is a band at the bottom: a drag seeks at once, pulling the thumb up grows the band over the editor and shows fewer bars around the thumb
// (a finer seek), release seeks there, and dragging down out of the band goes back to where the sound was (seek-view.mjs has the numbers).
import { COMPACT_QUERY, clock, lcdTime, lcdInfo } from './studio.mjs';
import { SEEK_MAX, barAt, barCount, barSeconds, moveTime, seekSpan, seekWindow } from './seek-view.mjs';

const BARS = 3;   // pixels between two bars of the waveform

const ICON_PLAY = 'M8 5v14l11-7z', ICON_PAUSE = 'M7 5h3v14H7zM14 5h3v14h-3z', ICON_STOP = 'M6 6h12v12H6z';
const color = (style, name, fallback) => style.getPropertyValue(name).trim() || fallback;

/**
 * Wires the player elements of the page to an audio element.
 * @param {HTMLAudioElement} audio the element of the page
 * @param {{ songText?: () => string }} [options] songText: the text of the song, for the tempo and meter of the display
 */
export function createPlayer(audio, options = {}) {
  audio.controls = false;
  audio.style.display = 'none';
  const $ = (id) => document.getElementById(id);
  const play = $('rx-play'), canvas = $('rx-wave'), time = $('rx-time'), info = $('rx-lcd-info'), loopBtn = $('rx-loop'), mute = $('rx-mute');
  const volume = $('rx-vol'), meter = $('rx-meter-fill'), download = $('rx-download'), stop = $('lite-stop'), icon = $('rx-play-icon');
  let view = { peaks: null, total: 0 }, live = { buffer: null, peaks: null };
  let peaks = null, frame = 0, dragging = false, token = 0, analyser = null, levels = null, meterFrame = 0;
  const strip = canvas.parentElement, empty = $('rx-wave-empty'), bubble = $('rx-seek-bubble'), compact = matchMedia(COMPACT_QUERY);
  let gesture = null;   // a drag in the strip: { start, time, x, y, base, height, bottom, left, width, grow, cancel, bar, lastBar }
  const GROWN = 2;   // pixels above its own height from which the band counts as pulled up

  const duration = () => (Number.isFinite(audio.duration) && audio.duration > 0 ? audio.duration : 0);
  const position = () => (duration() ? Math.min(1, audio.currentTime / duration()) : 0);
  const playing = () => !audio.paused && !audio.ended;

  /** Bars of the waveform for the seconds from..to of the sound, in the box x, y, w, h (device pixels); played up to the time at. */
  function wave(ctx, box, from, to, at, colors, ratio) {
    const { total, peaks } = view, count = Math.max(1, Math.floor(box.w / (BARS * ratio)));
    for (let k = 0; k < count; k++) {
      const t0 = from + (k / count) * (to - from), t1 = from + ((k + 1) / count) * (to - from);
      const i0 = Math.floor((t0 / total) * peaks.length), i1 = Math.max(i0 + 1, Math.floor((t1 / total) * peaks.length));
      let top = 0; for (let i = i0; i < i1 && i < peaks.length; i++) top = Math.max(top, peaks[i]);
      const bar = Math.min(box.h, Math.max(2 * ratio, top * box.h * 0.9));
      ctx.fillStyle = t0 <= at ? colors.played : colors.base;
      ctx.fillRect(box.x + k * BARS * ratio, box.y + (box.h - bar) / 2, 2 * ratio, bar);
    }
  }

  function draw() {
    const style = getComputedStyle(document.documentElement);
    const colors = {
      base: color(style, '--rx-wave', '#888'), played: color(style, '--rx-wave-played', '#fff'), head: color(style, '--rx-playhead', '#0ff'),
      dim: color(style, '--rx-dim2', '#aaa'), line: color(style, '--rx-edge-hi', '#666'), frame: color(style, '--rx-text', '#eee'),
    };
    const ratio = window.devicePixelRatio || 1, width = canvas.width = Math.max(1, Math.round(canvas.clientWidth * ratio)), height = canvas.height = Math.max(1, Math.round(canvas.clientHeight * ratio));
    // Live: the loop that plays, with the waveform of its own sound
    const lv = options.live?.() ?? null;
    if (lv && live.buffer !== lv.buffer) live = { buffer: lv.buffer, peaks: peaksOf(lv.buffer) };
    view = lv ? { peaks: live.peaks, total: lv.duration } : { peaks, total: duration() };
    const ctx = canvas.getContext('2d'), total = view.total, at = lv ? lv.time : gesture ? gesture.time : audio.currentTime;
    ctx.clearRect(0, 0, width, height);
    empty.hidden = !!view.peaks;   // one band: the word "No waveform" until there is a sound to draw
    if (view.peaks && total) {
      const g = gesture;
      if (!g || g.height <= g.base + GROWN) {
        wave(ctx, { x: 0, y: 0, w: width, h: height }, 0, total, at, colors, ratio);
        ctx.fillStyle = colors.head;
        ctx.fillRect(Math.min(width - 2 * ratio, (at / total) * width), 0, 2 * ratio, height);
      } else drawZoom(ctx, g, { width, height, ratio, total, at, colors });
    }
    time.textContent = lcdTime(at);
    info.textContent = lcdInfo(total);
    canvas.setAttribute('aria-valuenow', String(Math.round(position() * 100)));
    if (playing() || dragging || lv) frame = requestAnimationFrame(draw);
  }

  /** The band pulled up: fewer bars around the thumb, bar lines, and at full height the bar numbers, the bar of the thumb and a small overview of the whole song. */
  function drawZoom(ctx, g, { width, height, ratio, total, at, colors }) {
    const span = seekSpan({ height: g.height, base: g.base, duration: total, bar: g.bar });
    const view = seekWindow({ time: at, span, duration: total, x: g.x - g.left, width: g.width });
    const full = height / ratio >= 120;   // room for the overview, the bar line and the numbers
    const px = (t) => ((t - view.from) / (view.to - view.from)) * width;
    const font = (size, weight = 400) => `${weight} ${Math.round(size * ratio)}px system-ui, sans-serif`;
    const main = full ? { x: 0, y: 64 * ratio, w: width, h: height - 72 * ratio } : { x: 0, y: 4 * ratio, w: width, h: height - 8 * ratio };
    if (full) {
      const over = { x: 8 * ratio, y: 8 * ratio, w: width - 16 * ratio, h: 14 * ratio };
      wave(ctx, over, 0, total, at, colors, ratio);
      ctx.strokeStyle = colors.frame; ctx.lineWidth = ratio;
      ctx.strokeRect(over.x + (view.from / total) * over.w, over.y - ratio, Math.max(2 * ratio, ((view.to - view.from) / total) * over.w), over.h + 2 * ratio);
      if (g.bar > 0) {
        ctx.fillStyle = colors.dim; ctx.font = font(13); ctx.textBaseline = 'top';
        const count = barCount(total, g.bar);
        ctx.fillText(`bar ${Math.min(count, barAt(at, g.bar))} of ${count}`, 8 * ratio, 28 * ratio);
      }
    }
    if (g.bar > 0 && span / g.bar <= 64) {
      const numbers = full && span / g.bar <= 16;
      ctx.font = font(12); ctx.textBaseline = 'top'; ctx.textAlign = 'center';
      for (let b = Math.floor(view.from / g.bar); b * g.bar <= view.to; b++) {
        const x = px(b * g.bar);
        ctx.fillStyle = colors.line; ctx.fillRect(x, main.y, ratio, main.h);
        if (numbers) { ctx.fillStyle = colors.dim; ctx.fillText(String(b + 1), x + (g.bar / span) * width / 2, 46 * ratio); }
      }
      ctx.textAlign = 'start';
    }
    wave(ctx, main, view.from, view.to, at, colors, ratio);
    ctx.fillStyle = colors.head;
    ctx.fillRect(Math.max(0, Math.min(width - 2 * ratio, px(at))), full ? 60 * ratio : 0, 2 * ratio, height);
  }
  const redraw = () => { cancelAnimationFrame(frame); draw(); };

  /** The loudest sample per slice of a sound, 4000 slices, scaled to 1. */
  function peaksOf(buffer) {
    const left = buffer.getChannelData(0), right = buffer.numberOfChannels > 1 ? buffer.getChannelData(1) : left;
    const count = 4000, step = Math.max(1, Math.floor(left.length / count));
    const found = new Float32Array(count); let top = 0;
    for (let k = 0; k < count; k++) {
      let m = 0;
      for (let i = k * step; i < (k + 1) * step && i < left.length; i += 4) m = Math.max(m, Math.abs(left[i]), Math.abs(right[i]));
      found[k] = m; top = Math.max(top, m);
    }
    if (top > 0) for (let k = 0; k < count; k++) found[k] /= top;
    return found;
  }

  async function readPeaks() {
    const mine = ++token;
    peaks = null; redraw();
    if (!audio.currentSrc && !audio.src) return;
    try {
      const data = await (audio.ampleBlob ? audio.ampleBlob.arrayBuffer() : (await fetch(audio.currentSrc || audio.src)).arrayBuffer());
      const context = new (window.AudioContext || window.webkitAudioContext)();
      const buffer = await context.decodeAudioData(data);
      context.close?.();
      if (mine !== token) return;
      peaks = peaksOf(buffer);
    } catch { peaks = null; }
    redraw();
  }

  // the level meter: an analyser on the element, made at the first play (a browser needs a click for it); a page without one just shows no level
  function startMeter() {
    if (!analyser) {
      try {
        const context = new (window.AudioContext || window.webkitAudioContext)();
        const source = context.createMediaElementSource(audio);
        analyser = context.createAnalyser(); analyser.fftSize = 512;
        levels = new Float32Array(analyser.fftSize);
        source.connect(analyser); analyser.connect(context.destination);
        analyser.context = context;
      } catch { analyser = null; return; }
    }
    analyser.context.resume?.().catch(() => {});
    cancelAnimationFrame(meterFrame);
    const tick = () => {
      analyser.getFloatTimeDomainData(levels);
      let peak = 0; for (const v of levels) peak = Math.max(peak, Math.abs(v));
      meter.style.width = `${Math.round(Math.min(1, peak) * 100)}%`;
      if (playing()) meterFrame = requestAnimationFrame(tick); else meter.style.width = '0%';
    };
    tick();
  }

  const hasSound = () => !!(audio.currentSrc || audio.src);
  const sync = () => {
    download.disabled = !hasSound();
    if (!hasSound()) stop.disabled = true;
    const looping = !!options.live?.();   // the loop of Listen plays: Play stops it
    if (looping) stop.disabled = false;
    icon.setAttribute('d', looping ? ICON_STOP : playing() ? ICON_PAUSE : ICON_PLAY);
    play.setAttribute('aria-label', looping ? 'Stop' : playing() ? 'Pause' : 'Play');
    play.dataset.hint = looping ? 'Stop the loop of Listen' : playing() ? 'Pause the sound' : hasSound() ? 'Play the sound (Ctrl+Enter builds it again)' : 'Build the song and play it (Ctrl+Enter)';
    play.classList.toggle('on', playing());
    if (playing()) startMeter();
    redraw();
  };
  // the time over the thumb while it pulls the band up (never under it: the thumb covers that)
  const showBubble = (event) => {
    const g = gesture;
    if (!g?.grow) return;
    bubble.hidden = false;
    bubble.textContent = g.cancel ? 'Cancel' : lcdTime(g.time);
    bubble.style.left = `${Math.max(48, Math.min(innerWidth - 48, event.clientX))}px`;
    bubble.style.top = `${Math.max(4, Math.min(event.clientY, g.bottom - g.height) - 64)}px`;
  };
  canvas.onpointerdown = (event) => {
    if (event.button > 0 || gesture || options.live?.()) return;   // no seeking in the loop of Live
    const box = strip.getBoundingClientRect(), total = duration();
    dragging = true;
    canvas.setPointerCapture?.(event.pointerId);
    event.preventDefault();
    if (!total) { gesture = null; return; }
    const time = Math.max(0, Math.min(1, (event.clientX - box.left) / box.width)) * total, bar = barSeconds(options.songText?.() ?? '');
    gesture = {
      start: audio.currentTime, time, x: event.clientX, y: event.clientY, base: box.height, height: box.height, bottom: box.bottom, left: box.left, width: box.width,
      grow: compact.matches, cancel: false, bar, lastBar: barAt(time, bar),
    };
    audio.currentTime = time;   // a touch seeks at once, at the scale of the whole song
    showBubble(event);
    redraw();
  };
  canvas.onpointermove = (event) => {
    const g = gesture;
    if (!g) return;
    if (g.grow) {
      g.height = Math.max(g.base, Math.min(SEEK_MAX, g.base + (g.y - event.clientY)));   // the band grows with the thumb, over the editor
      canvas.style.height = `${g.height}px`;
      strip.classList.toggle('rx-grown', g.height > g.base + GROWN);
      g.cancel = event.clientY > g.bottom + 6;   // down out of the band: back to where the sound was
    }
    const span = seekSpan({ height: g.height, base: g.base, duration: duration(), bar: g.bar });
    g.time = moveTime({ time: g.time, dx: event.clientX - g.x, span, width: g.width, duration: duration() });
    g.x = event.clientX;
    const bar = barAt(g.time, g.bar);
    if (bar !== g.lastBar) {
      g.lastBar = bar;
      if (event.pointerType !== 'mouse' && g.height > g.base + GROWN && typeof navigator.vibrate === 'function') navigator.vibrate(8);   // a tick on each bar line
    }
    if (!g.cancel && g.height <= g.base + GROWN) audio.currentTime = g.time;   // at the band's own height a drag seeks at once; pulled up it seeks on release
    showBubble(event);
    redraw();
  };
  const finish = (keep) => {
    const g = gesture;
    dragging = false;
    gesture = null;
    if (g) {
      audio.currentTime = keep && !g.cancel ? g.time : g.start;   // a sound that played keeps playing from there
      canvas.style.height = '';
      strip.classList.remove('rx-grown');
      bubble.hidden = true;
    }
    redraw();
  };
  canvas.onpointerup = () => finish(true);
  canvas.onpointercancel = () => finish(false);
  canvas.onkeydown = (event) => {
    const step = event.key === 'ArrowRight' ? 2 : event.key === 'ArrowLeft' ? -2 : 0;
    if (step) { event.preventDefault(); audio.currentTime = Math.max(0, Math.min(duration(), audio.currentTime + step)); redraw(); }
  };
  volume.oninput = () => { audio.volume = Number(volume.value); audio.muted = audio.volume === 0; };
  mute.onclick = () => { audio.muted = !audio.muted; };
  loopBtn.onclick = () => { audio.loop = !audio.loop; loopBtn.setAttribute('aria-pressed', String(audio.loop)); loopBtn.classList.toggle('on', audio.loop); };
  for (const type of ['play', 'pause', 'ended', 'emptied', 'loadedmetadata', 'durationchange', 'seeked', 'timeupdate']) audio.addEventListener(type, sync);
  audio.addEventListener('loadstart', () => { setTimeout(readPeaks, 0); sync(); });   // after the page has set the blob of the new sound
  window.addEventListener('resize', redraw);
  readPeaks(); sync();
  return { redraw, sync, clock };
}
