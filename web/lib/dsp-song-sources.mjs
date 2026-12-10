// The sources of the conformance songs (click, import-audio, ambience): the block 'fx' of a vector song, one bar from bar 1, rendered with the browser's own
// code. The file is read as the build reads it (a 16-bit stereo WAV at the song's rate stays stereo, anything else is mixed to mono and resampled by the
// SampleSet twin), because the preview decodes with the browser at its own rate and only the placement, the loop and the stretches are the twin. Node-safe.
import { clickBars } from './clientside-click.mjs';
import { placeImportedPorts } from './clientside-import-audio.mjs';
import { processAmbienceBuffer } from './clientside-ambience.mjs';
import { readWav, keepsStereo } from './voice-sampler.mjs';
import { renderSeed } from './stable-rng.mjs';
import { songMasterSeed, songTempo } from './dsp-song-render.mjs';

/** The written values of the block `<type> fx` of a song (without `from` lines). */
export function fxValues(song, type) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => l.startsWith(`${type} fx `));
  if (header < 0) throw new Error(`the song has no ${type} block fx`);
  const end = lines.findIndex((l, i) => i > header && /^\}/.test(l));
  const body = lines.slice(header + 1, end < 0 ? lines.length : end);
  return Object.fromEntries(body.map((l) => /^\s*([a-z_-]+)\s+(.*?)\s*$/.exec(l)).filter((m) => m && m[1] !== 'from').map((m) => [m[1], m[2]]));
}

const barOf = (song, rate) => Math.floor(4 * 60 * rate * 1000 / Math.round(songTempo(song) * 1000));

/**
 * The channels of a WAV as the build reads it (ImportAudio.TakeOf, ExtraAmbience): a 16-bit stereo file at the song's rate keeps both channels, anything else
 * is one channel, mixed and resampled by the SampleSet twin. Floats of the 16-bit values.
 */
export function buildChannels(bytes, rate) {
  const stereo = keepsStereo(bytes, rate);
  const read = (channel) => Float32Array.from(readWav(bytes, rate, channel).samples, (v) => v / 32768);
  return stereo ? [read(1), read(2)] : [read(0)];
}

/** The click block 'fx' (one bar). */
export function renderSongClick(song, specs = null, files = null, rate = 44100, bars = 1) {
  return { sampleRate: rate, channels: [clickBars(fxValues(song, 'click'), bars, barOf(song, rate), rate)] };
}

/** The import-audio block 'fx' placed at bar 1 (one bar). */
export function renderSongImportAudio(song, specs = null, files = null, rate = 44100, bars = 1) {
  const values = fxValues(song, 'import-audio'), file = String(values.file ?? '').replace(/^"|"$/g, '');
  if (!files?.[file]) throw new Error(`no file ${file}`);
  const audio = { sampleRate: rate, channels: buildChannels(files[file], rate) };
  return placeImportedPorts(audio, values, barOf(song, rate), bars, { firstBar: 1, bars }, 1, rate).audio;
}

/** The ambience block 'fx' placed at bar 1 (one bar), with the seed the build gives it (BuildEngine.SongSeed of the block fx). */
export function renderSongAmbience(song, specs = null, files = null, rate = 44100, bars = 1) {
  const values = fxValues(song, 'ambience'), file = String(values.file ?? '').replace(/^"|"$/g, '');
  if (!files?.[file]) throw new Error(`no file ${file}`);
  const seed = renderSeed('ambience', songMasterSeed(song), 'fx', values.seed ?? null);
  const channels = processAmbienceBuffer(buildChannels(files[file], rate), values, seed, rate, bars * barOf(song, rate), 0);
  return { sampleRate: rate, channels };
}
