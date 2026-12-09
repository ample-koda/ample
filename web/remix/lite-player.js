// The sound strip and the player controls of the transport bar: the waveform of the built sound (click or drag in it to jump), the play button, the time, loop, volume and meter.
// It drives the <audio> element of the page (which stays in the page, hidden): the page keeps calling audio.play() and audio.src, this only shows it.
import { clock, lcdTime, lcdInfo } from './studio.mjs';

const BARS = 3;   // pixels between two bars of the waveform

const ICON_PLAY = 'M8 5v14l11-7z', ICON_PAUSE = 'M7 5h3v14H7zM14 5h3v14h-3z';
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
  let peaks = null, frame = 0, dragging = false, token = 0, analyser = null, levels = null, meterFrame = 0;

  const duration = () => (Number.isFinite(audio.duration) && audio.duration > 0 ? audio.duration : 0);
  const position = () => (duration() ? Math.min(1, audio.currentTime / duration()) : 0);
  const playing = () => !audio.paused && !audio.ended;

  function draw() {
    const style = getComputedStyle(document.documentElement);
    const base = color(style, '--rx-wave', '#888'), played = color(style, '--rx-wave-played', '#fff'), head = color(style, '--rx-playhead', '#0ff');
    const ratio = window.devicePixelRatio || 1, width = canvas.width = Math.max(1, Math.round(canvas.clientWidth * ratio)), height = canvas.height = Math.max(1, Math.round(canvas.clientHeight * ratio));
    const ctx = canvas.getContext('2d'), at = position();
    ctx.clearRect(0, 0, width, height);
    if (!peaks) { ctx.fillStyle = base; ctx.fillRect(0, height / 2 - 1, width, 2); }
    else {
      const count = Math.floor(width / (BARS * ratio));
      for (let k = 0; k < count; k++) {
        const x = k * BARS * ratio, from = Math.floor((k / count) * peaks.length), to = Math.max(from + 1, Math.floor(((k + 1) / count) * peaks.length));
        let top = 0; for (let i = from; i < to && i < peaks.length; i++) top = Math.max(top, peaks[i]);
        const bar = Math.min(height, Math.max(2 * ratio, top * height * 0.9));
        ctx.fillStyle = x / width <= at ? played : base;
        ctx.fillRect(x, (height - bar) / 2, 2 * ratio, bar);
      }
    }
    ctx.fillStyle = head;
    if (duration()) ctx.fillRect(Math.min(width - 2 * ratio, at * width), 0, 2 * ratio, height);
    time.textContent = lcdTime(audio.currentTime);
    info.textContent = lcdInfo(duration(), options.songText?.() ?? '');
    canvas.setAttribute('aria-valuenow', String(Math.round(at * 100)));
    if (playing() || dragging) frame = requestAnimationFrame(draw);
  }
  const redraw = () => { cancelAnimationFrame(frame); draw(); };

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
      const left = buffer.getChannelData(0), right = buffer.numberOfChannels > 1 ? buffer.getChannelData(1) : left, count = 1200, step = Math.max(1, Math.floor(left.length / count));
      const found = new Float32Array(count); let top = 0;
      for (let k = 0; k < count; k++) { let m = 0; for (let i = k * step; i < (k + 1) * step && i < left.length; i += 4) m = Math.max(m, Math.abs(left[i]), Math.abs(right[i])); found[k] = m; top = Math.max(top, m); }
      if (top > 0) for (let k = 0; k < count; k++) found[k] /= top;
      peaks = found;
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
    icon.setAttribute('d', playing() ? ICON_PAUSE : ICON_PLAY);
    play.setAttribute('aria-label', playing() ? 'Pause' : 'Play');
    play.dataset.hint = playing() ? 'Pause the sound' : hasSound() ? 'Play the sound (Ctrl+Enter builds it again)' : 'Build the song and play it (Ctrl+Enter)';
    play.classList.toggle('on', playing());
    if (playing()) startMeter();
    redraw();
  };
  const seek = (event) => { const box = canvas.getBoundingClientRect(); if (duration()) audio.currentTime = Math.max(0, Math.min(1, (event.clientX - box.left) / box.width)) * duration(); redraw(); };

  canvas.onpointerdown = (event) => { dragging = true; canvas.setPointerCapture(event.pointerId); seek(event); };
  canvas.onpointermove = (event) => { if (dragging) seek(event); };
  canvas.onpointerup = () => { dragging = false; redraw(); };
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
