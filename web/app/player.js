// Playback: one audio element plays the take; it is read with the token of the tab (sound-source.js) and held as one object URL at a time;
// peaks for the waveform come from the server. @ample:preview-playback

import { api, getToken } from './api.js';
import { eventOrCancel } from '../lib/settle.mjs';
import { toast } from './ui.js';
import { playbackOutput } from './playback-volume.js';
import { getContext } from '../lib/audio-engine.mjs';
import { prepareWorklets } from './studio/preview/audio.js';
import { drawWave } from './wave-draw.js';
import { pairsOf } from '../lib/wave-shape.mjs';
import { soundUrl } from './sound-source.js';

const audio = new Audio();
audio.preload = 'metadata';
let current = null;
const listeners = new Set();
const peakCache = new Map();
let loadVersion = 0;
let loadingTake = null;
let cancelTakeLoad = null;
let playVersion = 0;
let pendingPlay = null;
let cancelTransientLoad = null;   // ends the wait of a preview that is still loading its audio (Stop, or a newer preview)
let transientUrl = null;   // the object URL that the element plays
let loopRegion = null;
let meterAnalyser = null;
let meterData = null;
let meterSpectrum = null;
let meterSampleRate = 0;
let meterReady = false;
let meterContext = null;
let meterSource = null;
let channelAnalysers = [];
let channelData = [];
const loudnessLast = { momentary: -Infinity, shortTerm: -Infinity, integrated: -Infinity };   // BS.1770 loudness of what plays (an AudioWorklet next to the meters), LUFS
let loudnessNode = null;
let liveEffect = null;
let auditionBlock = null;
const externals = new Set();   // other players that share the Stop button (the looping player of the sequencer, the Fuse chain): { playing(), take(), stop(), loading?() }
const externalPlaying = () => [...externals].find((player) => player.playing());
const externalLoading = () => [...externals].map((player) => player.loading?.()).find(Boolean) || null;   // an external player that is still preparing (Playlist Hear it while its takes load)

/** Lets a second player (gapless looping with Web Audio) take part: it shows in playerState, stops with Stop and is stopped when a take plays here. */
export const setExternalPlayer = (player) => { externals.add(player); };
/** An external player tells the transport that it started, ended or began preparing, so the header (Stop) and the meters follow it. */
export const notifyPlayer = () => emit();

async function prepareMeterAudio() {
  if (meterReady || (!window.AudioContext && !window.webkitAudioContext)) return;
  meterReady = true;
  try {
    const context = getContext();
    const source = context.createMediaElementSource(audio);
    meterContext = context; meterSource = source;
    meterAnalyser = context.createAnalyser(); meterAnalyser.fftSize = 2048; meterAnalyser.channelCount = 2; meterAnalyser.channelCountMode = 'explicit';
    meterSampleRate = context.sampleRate; meterSpectrum = new Float32Array(meterAnalyser.frequencyBinCount);
    meterData = new Float32Array(meterAnalyser.fftSize);
    source.connect(meterAnalyser).connect(playbackOutput(context));
    const splitter = context.createChannelSplitter(2);
    meterAnalyser.connect(splitter);
    channelAnalysers = Array.from({ length: 2 }, (_, channel) => { const analyser = context.createAnalyser(); analyser.fftSize = 2048; splitter.connect(analyser, channel); return analyser; });
    channelData = channelAnalysers.map((analyser) => new Float32Array(analyser.fftSize));
    if (context.state === 'suspended') await context.resume();
    try {   // loudness: a worklet next to the meters; without it the song plays on and only the LUFS readout stays empty
      await context.audioWorklet.addModule(new URL('../lib/lufs-worklet.mjs', import.meta.url));
      const meter = new AudioWorkletNode(context, 'ample-lufs', { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit' });
      const silent = context.createGain(); silent.gain.value = 0;
      meterAnalyser.connect(meter).connect(silent).connect(context.destination);   // a worklet without a path to the destination may not be run
      meter.port.onmessage = ({ data }) => Object.assign(loudnessLast, data);
      loudnessNode = meter;
      audio.addEventListener('play', () => { if (audio.currentTime < 0.3) resetPlayerLoudness(); });   // a new run from the start measures anew
    } catch { loudnessNode = null; }
  } catch {
    meterAnalyser = null; meterData = null; meterSpectrum = null; meterSampleRate = 0;
  }
}

function meterLevel() {
  if (!meterAnalyser || !meterData) return { level: 0, peak: 0 };
  meterAnalyser.getFloatTimeDomainData(meterData);
  let sum = 0, peak = 0;
  for (const sample of meterData) { sum += sample * sample; peak = Math.max(peak, Math.abs(sample)); }
  return { level: Math.sqrt(sum / meterData.length), peak };
}

function stereoMeterLevel() {
  const levels = channelAnalysers.map((analyser, channel) => {
    const data = channelData[channel]; analyser.getFloatTimeDomainData(data);
    let sum = 0, peak = 0;
    for (const sample of data) { sum += sample * sample; peak = Math.max(peak, Math.abs(sample)); }
    return { level: Math.sqrt(sum / data.length), peak };
  });
  return { leftLevel: levels[0]?.level || 0, leftPeak: levels[0]?.peak || 0, rightLevel: levels[1]?.level || 0, rightPeak: levels[1]?.peak || 0 };
}

/** Momentary, short-term and integrated loudness of the song that plays, in LUFS (-Infinity while silent or when the worklet is not available). */
export const playerLoudness = () => ({ ...loudnessLast });
export function resetPlayerLoudness() { loudnessNode?.port.postMessage({ reset: true }); Object.assign(loudnessLast, { momentary: -Infinity, shortTerm: -Infinity, integrated: -Infinity }); }
export const onPlayer = (f) => { listeners.add(f); return () => listeners.delete(f); };
export function playerSpectrum(count) {
  if (!meterAnalyser || !meterSpectrum || !(meterSampleRate > 0)) return [];
  meterAnalyser.getFloatFrequencyData(meterSpectrum);
  return Array.from({ length: count }, (_, index) => {
    const frequency = 20 * (1000 ** (index / Math.max(1, count - 1))), bin = Math.min(meterSpectrum.length - 1, Math.max(0, Math.round(frequency / meterSampleRate * meterAnalyser.fftSize)));
    return { frequency, db: Math.max(-72, Math.min(6, meterSpectrum[bin])) };
  });
}
export const playerState = () => ({
  take: externalPlaying() ? externalPlaying().take() : current ? current.takeId : null,
  auditionBlock,
  songPreview: Boolean(current?.songPreview) && !externalPlaying(),   // the song, made by the browser and not by the build
  peaks: externalPlaying() ? null : current?.peaks ?? null,
  source: current?.filePath || null,
  playing: (!audio.paused && !audio.ended) || !!externalPlaying(),
  timed: !externalPlaying() || Boolean(externalPlaying().time),   // whether `time` is the place of what plays
  loading: pendingPlay?.takeId || externalLoading(),
  time: externalPlaying()?.time ? externalPlaying().time() : audio.currentTime || 0,   // an external player (the Fuse chain) may tell where its loop is, so the step-pattern effects follow it
  duration: externalPlaying()?.duration ? externalPlaying().duration() : Number.isFinite(audio.duration) ? audio.duration : 0,
  loop: audio.loop || Boolean(loopRegion), loopRegion: loopRegion ? [...loopRegion] : null,
  ...meterLevel(),
  ...stereoMeterLevel(),
});
const emit = () => { const st = playerState(); listeners.forEach((f) => f(st)); };
let meterFrame = 0;
const animateMeters = () => { emit(); meterFrame = !audio.paused && !audio.ended ? requestAnimationFrame(animateMeters) : 0; };
audio.addEventListener('play', () => { if (!meterFrame) meterFrame = requestAnimationFrame(animateMeters); });
['pause', 'ended'].forEach((event) => audio.addEventListener(event, () => { if (meterFrame) cancelAnimationFrame(meterFrame); meterFrame = 0; }));
['play', 'pause', 'ended', 'loadedmetadata', 'seeked'].forEach((e) => audio.addEventListener(e, emit));
audio.addEventListener('timeupdate', () => {
  if (loopRegion && Number.isFinite(audio.duration) && audio.currentTime >= loopRegion[1] * audio.duration) audio.currentTime = loopRegion[0] * audio.duration;
  emit();
});

export async function audioDataId(takeId) {
  const r = await api.get(`/api/takes/${encodeURIComponent(takeId)}`);
  if (!r.audioDataId) throw new Error('This take has no audio.');
  return r.audioDataId;
}

export async function peaksOf(takeId, points = 600, role = '') {
  const key = `${takeId}:${points}:${role}`;
  if (!peakCache.has(key)) peakCache.set(key, api.get(`/api/takes/${encodeURIComponent(takeId)}/peaks?points=${points}${role ? `&role=${encodeURIComponent(role)}` : ''}`).then((r) => r.peaks));
  return peakCache.get(key);
}

async function selectTake(takeId) {
  if (loadingTake?.takeId === takeId) return loadingTake.promise;
  if (current?.takeId === takeId && audio.readyState >= 1) return true;
  cancelTakeLoad?.();
  const version = ++loadVersion;
  const promise = (async () => {
    const dataId = await audioDataId(takeId);
    if (version !== loadVersion) return false;
    audio.pause();
    current = { takeId, dataId };
    const stop = new AbortController();
    const stopRead = () => stop.abort();
    cancelTakeLoad = stopRead;
    let url;
    try { url = await soundUrl(`/api/data/${dataId}`, { signal: stop.signal }); } catch (error) {
      if (stop.signal.aborted || version !== loadVersion) return false;
      throw error;
    } finally { if (cancelTakeLoad === stopRead) cancelTakeLoad = null; }
    if (version !== loadVersion) { URL.revokeObjectURL(url); return false; }
    const ready = new Promise((resolve, reject) => {
      const cleanup = () => { clearTimeout(timeout); if (cancelTakeLoad === cancelled) cancelTakeLoad = null; audio.removeEventListener('loadedmetadata', loaded); audio.removeEventListener('error', failed); };
      const loaded = () => { cleanup(); resolve(true); };
      const failed = () => { cleanup(); reject(new Error('The audio take could not be loaded.')); };
      const cancelled = () => { cleanup(); resolve(false); };
      const timeout = setTimeout(() => { cleanup(); reject(new Error('Loading this audio took too long. Try Play again.')); }, 15000);
      cancelTakeLoad = cancelled;
      audio.addEventListener('loadedmetadata', loaded, { once: true });
      audio.addEventListener('error', failed, { once: true });
      if (transientUrl) URL.revokeObjectURL(transientUrl);
      transientUrl = url;
      audio.src = url;
      if (audio.readyState >= 1) loaded();
    });
    await ready;
    return version === loadVersion;
  })();
  loadingTake = { takeId, promise };
  try { return await promise; } finally { if (loadingTake?.promise === promise) loadingTake = null; }
}

export async function play(takeId, from = 0) {
  window.dispatchEvent(new Event('ample:song-plays'));   // the hover of a value stops what it plays (one sound at a time)
  const version = ++playVersion;
  pendingPlay = { takeId, version };
  emit();
  externals.forEach((player) => player.stop());
  auditionBlock = null;
  clearLivePreview();
  try {
    if (!await selectTake(takeId) || current?.takeId !== takeId || version !== playVersion) return;
    audio.currentTime = Math.max(0, from);
    await prepareMeterAudio();
    if (meterContext?.state === 'suspended') await meterContext.resume();
    if (version !== playVersion || current?.takeId !== takeId) return;
    await audio.play();
  } catch (error) { if (version === playVersion) { toast(`Playback failed: ${error.message || error}`); try { error.toasted = true; } catch {} throw error; } }
  finally { if (pendingPlay?.version === version) { pendingPlay = null; emit(); } }
}

export async function playProjectFile(path) {
  stop();
  const version = ++loadVersion;
  current = { takeId: null, dataId: null, filePath: path };
  let url;
  try { url = await soundUrl(`/api/project/audio?path=${encodeURIComponent(path)}`); } catch {
    if (version !== loadVersion) return;
    current = null;
    throw new Error('The project audio file could not be played.');
  }
  if (version !== loadVersion) { URL.revokeObjectURL(url); return; }
  await new Promise((resolve, reject) => {
    const loaded = () => { audio.removeEventListener('error', failed); resolve(); };
    const failed = () => { audio.removeEventListener('loadedmetadata', loaded); if (version === loadVersion) current = null; reject(new Error('The project audio file could not be played.')); };
    audio.addEventListener('loadedmetadata', loaded, { once: true });
    audio.addEventListener('error', failed, { once: true });
    if (transientUrl) URL.revokeObjectURL(transientUrl);
    transientUrl = url;
    audio.src = url;
    if (audio.readyState >= 1) loaded();
  });
  if (version !== loadVersion) return;
  await prepareMeterAudio();
  if (version !== loadVersion) return;
  try { await audio.play(); } catch (error) { toast(`Playback failed: ${error.message || error}`); try { error.toasted = true; } catch {} throw error; }
}

/**
 * Plays a sound that is no take. from: the second it starts at; song: it is the whole song as the browser made it (a preview, not the build); peaks: the loudness of every block in it, by its
 * name (soundPeaks), for the meters of the mixer.
 */
export async function playTransient(blob, from = 0, { song = false, peaks = null } = {}) {
  const activeLoopRegion = loopRegion;
  const activeLoop = audio.loop;
  stop();
  loopRegion = activeLoopRegion;
  audio.loop = activeLoop;
  const version = ++loadVersion;
  if (transientUrl) URL.revokeObjectURL(transientUrl);   // each local preview re-render makes a new blob; without this the old one leaked every time a slider changed
  transientUrl = URL.createObjectURL(blob);
  current = { takeId: 'audition', dataId: null, songPreview: song, peaks };
  const wait = eventOrCancel(audio, ['loadedmetadata'], ['error'], () => new Error('The preview audio could not be loaded.'));
  cancelTransientLoad = wait.cancel;
  audio.src = transientUrl;
  let loaded = false;
  try { loaded = await wait.promise; } finally { if (cancelTransientLoad === wait.cancel) cancelTransientLoad = null; }
  // Stop or a newer preview settled the wait: nothing plays, and the caller is told so
  if (!loaded || version !== loadVersion) return false;
  await prepareMeterAudio();
  if (version !== loadVersion) return false;
  if (from > 0) audio.currentTime = Number.isFinite(audio.duration) ? Math.min(from, audio.duration) : from;
  await audio.play();
  return true;
}

export async function playLivePreview(blob, createEffect) {
  if (!await playTransient(blob)) return;
  if (!meterContext || !meterSource || !meterAnalyser) throw new Error('Live effects are unavailable in this browser.');
  const version = playVersion;
  await prepareWorklets(meterContext);   // the exact reverb is a worklet: ready before the chain is built
  if (version !== playVersion) return;   // stopped meanwhile
  meterSource.disconnect();
  liveEffect = createEffect(meterContext, meterSource, meterAnalyser);
}

export function updateLivePreview(params) { liveEffect?.update(params); }
export function replaceLivePreviewImpulse(impulse, params) { liveEffect?.replaceImpulse?.(impulse, params); }
export function setAuditionBlock(block) { auditionBlock = block; emit(); }

function clearLivePreview() {
  auditionBlock = null;
  if (!liveEffect) return;
  meterSource.disconnect(); liveEffect.dispose(); liveEffect = null;
  meterSource.connect(meterAnalyser);
}

export async function seekTake(takeId, fraction) {
  if (!await selectTake(takeId) || current?.takeId !== takeId || !audio.duration) return;
  seekFraction(fraction);
}

export function toggle(takeId) {
  if (pendingPlay?.takeId === takeId) { stop(); return Promise.resolve(); }
  if (current && current.takeId === takeId && !audio.paused) { audio.pause(); return Promise.resolve(); }
  const resume = current && current.takeId === takeId && audio.currentTime < (audio.duration || 0) - 0.05 ? audio.currentTime : 0;
  return play(takeId, resume);
}

export const pause = () => audio.pause();
export const stop = () => { externals.forEach((player) => player.stop()); clearLivePreview(); playVersion++; pendingPlay = null; loadVersion++; cancelTakeLoad?.(); cancelTransientLoad?.(); loadingTake = null; loopRegion = null; audio.loop = false; audio.pause(); audio.removeAttribute('src'); audio.load(); current = null; if (transientUrl) { URL.revokeObjectURL(transientUrl); transientUrl = null; } emit(); };
export const seekFraction = (f) => { if (audio.duration) audio.currentTime = Math.max(0, Math.min(1, f)) * audio.duration; };
export const setLoop = (on) => { loopRegion = null; audio.loop = on; emit(); };
export const setLoopRegion = (region) => {
  loopRegion = region && region.length === 2 ? [...region].sort((a, b) => a - b).map((value) => Math.max(0, Math.min(1, Number(value)))) : null;
  if (loopRegion && loopRegion[1] - loopRegion[0] < .005) loopRegion = null;
  audio.loop = false; emit();
};
export const currentTake = () => (current ? current.takeId : null);

/** Downloads a take. A fetch (not a plain link) so that a refusal, like a missing ffmpeg for MP3, is shown as a message instead of the browser's "no file". */
/** Hands a take to the browser as a file; gives whether that worked (the reason is said here). */
export async function download(takeId, format, name = takeId) {
  try {
    const r = await fetch(`/api/takes/${encodeURIComponent(takeId)}/download?format=${encodeURIComponent(format)}`, { headers: { 'X-Ample-Token': getToken() } });
    if (!r.ok) {
      let p = {};
      try { p = await r.json(); } catch { /* not JSON */ }
      toast(p.detail || p.title || `The download failed (${r.status}).`);
      return false;
    }
    const url = URL.createObjectURL(await r.blob());
    const link = document.createElement('a');
    link.href = url;
    link.download = `${name}.${format}`;
    document.body.append(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10000);
    return true;
  } catch (e) {
    toast(`The download failed: ${e.message}`);
    return false;
  }
}

// For the browser tests.
window.AMPLE_PLAYER = { state: playerState };

/** Draws min/max pairs into a canvas (values -1 to 1). */
export function drawPeaks(canvas, peaks, color, overlay = false) {
  if (!overlay) { drawWave(canvas, peaks, { color }); return; }   // every waveform has the one look (wave-draw.js)
  const ctx = canvas.getContext('2d');
  const w = canvas.width, h = canvas.height;
  ctx.fillStyle = color;
  const list = pairsOf(peaks), n = list.length / 2;
  for (let x = 0; x < w; x++) {
    const i = Math.min(n - 1, Math.floor((x / w) * n));
    const lo = list[i * 2], hi = list[i * 2 + 1];
    if (Math.abs(lo) < 1e-4 && Math.abs(hi) < 1e-4) continue;   // overlay: drawn on top of what is there, and silence is left out
    const y0 = h / 2 - hi * (h / 2), y1 = h / 2 - lo * (h / 2);
    ctx.fillRect(x, y0, 1, Math.max(1, y1 - y0));
  }
}
