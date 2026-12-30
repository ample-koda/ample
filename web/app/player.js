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
let current = null;   // the sound that is in the element with its metadata: { takeId, filePath, songPreview, peaks }; never one that is only asked for
let asked = null;     // a file of the project or a preview that is on its way to the element: its path, or 'audition'
const listeners = new Set();
const peakCache = new Map();
let loadVersion = 0;
let loadingTake = null;
let cancelLoad = null;   // ends what the load of a sound waits for: its download, or its metadata (Stop, or a newer sound)
let playVersion = 0;
let pendingPlay = null;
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
  loading: pendingPlay?.takeId || asked || externalLoading(),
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

/** Takes the sound out of the element, and with it the name of what is there. */
function empty() {
  current = null;
  audio.pause(); audio.removeAttribute('src'); audio.load();
  if (transientUrl) URL.revokeObjectURL(transientUrl);
  transientUrl = null;
}

/**
 * Puts a sound in the element. From here on what was there is gone, and the new one has its name only when its metadata is in: a sound that fails, comes too late or is
 * ended by another one leaves the element empty. Gives whether it is there; throws when it cannot be loaded.
 */
async function putIn(url, what, sorry) {
  const old = transientUrl, wait = eventOrCancel(audio, ['loadedmetadata'], ['error'], () => new Error(sorry));
  let timer = 0;
  const limit = new Promise((_, reject) => { timer = setTimeout(() => reject(new Error('Loading this audio took too long. Try Play again.')), 15000); });
  current = null;
  transientUrl = url;
  cancelLoad = wait.cancel;
  audio.src = url;
  if (old) URL.revokeObjectURL(old);
  emit();
  let there = false;
  try { there = await Promise.race([wait.promise, limit]); } finally {
    clearTimeout(timer);
    wait.cancel();
    if (cancelLoad === wait.cancel) cancelLoad = null;
    if (transientUrl === url) {   // nothing else went in meanwhile
      if (there) current = what; else empty();
      emit();
    }
  }
  return there && transientUrl === url;
}

/** Reads a sound of the server; ends with null when it was ended by Stop or a newer sound. */
async function readFor(version, address) {
  const reading = new AbortController(), stopReading = () => reading.abort();
  cancelLoad = stopReading;
  try {
    const url = await soundUrl(address, { signal: reading.signal });
    if (version === loadVersion) return url;
    URL.revokeObjectURL(url);
    return null;
  } catch (error) {
    if (version !== loadVersion) return null;
    throw error;
  } finally { if (cancelLoad === stopReading) cancelLoad = null; }
}

async function selectTake(takeId) {
  if (loadingTake?.takeId === takeId) return loadingTake.promise;
  if (current?.takeId === takeId) {
    if (loadingTake) {   // another take was on its way: it may not take the place of this one when its answer comes
      loadVersion++;
      cancelLoad?.();
      loadingTake = null;
    }

    return true;
  }
  const version = ++loadVersion;
  cancelLoad?.();
  asked = null;
  const promise = (async () => {
    const dataId = await audioDataId(takeId);
    if (version !== loadVersion) return false;
    audio.pause();   // the sound that was there stays, with its name, until the new one is read
    const url = await readFor(version, `/api/data/${dataId}`);
    return url !== null && await putIn(url, { takeId }, 'The audio take could not be loaded.') && version === loadVersion;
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
    if (!await selectTake(takeId) || current?.takeId !== takeId || version !== playVersion) return false;
    audio.currentTime = Math.max(0, from);
    await prepareMeterAudio();
    if (meterContext?.state === 'suspended') await meterContext.resume();
    if (version !== playVersion || current?.takeId !== takeId) return false;
    await audio.play();
    return version === playVersion && current?.takeId === takeId;
  } catch (error) { if (version === playVersion) { toast(`Playback failed: ${error.message || error}`); try { error.toasted = true; } catch {} throw error; } }
  finally { if (pendingPlay?.version === version) { pendingPlay = null; emit(); } }
  return false;   // it failed after another play took over: that one tells its own outcome
}

/** Runs the load of a sound that is no take; until it ends the state says that it is on its way. */
async function onItsWay(what, load) {
  const version = loadVersion;
  asked = what;
  emit();
  try { return await load(); } finally { if (version === loadVersion) { asked = null; emit(); } }
}

export async function playProjectFile(path) {
  stop();
  const version = ++loadVersion, sorry = 'The project audio file could not be played.';
  const there = await onItsWay(path, async () => {
    let url;
    try { url = await readFor(version, `/api/project/audio?path=${encodeURIComponent(path)}`); } catch { throw new Error(sorry); }
    return url !== null && await putIn(url, { takeId: null, filePath: path }, sorry);
  });
  if (!there || version !== loadVersion) return;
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
  // putIn lets go of the URL of the preview before it: without that each render at a turn of a knob kept its memory
  const there = await onItsWay('audition', () => putIn(URL.createObjectURL(blob), { takeId: 'audition', songPreview: song, peaks }, 'The preview audio could not be loaded.'));
  // Stop or a newer preview settled the wait: nothing plays, and the caller is told so
  if (!there || version !== loadVersion) return false;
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
export const stop = () => {
  externals.forEach((player) => player.stop());
  clearLivePreview();
  playVersion++; pendingPlay = null;
  loadVersion++; cancelLoad?.(); cancelLoad = null; loadingTake = null; asked = null;
  loopRegion = null; audio.loop = false;
  empty();
  emit();
};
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
