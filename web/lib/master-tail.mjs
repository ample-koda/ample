// The master's tail (twin of MasterTail.cs): with tail on the mixers, buses, the effects after them and the master run on after the last bar, at most
// TAIL_CAP_SECONDS, and the master is cut where every channel stays below TAIL_QUIET_DB (RMS) for TAIL_QUIET_SECONDS. A master without tail has it on from
// ample 2; the step of ample 1 writes tail off (stepParams). A slice says where the sound ends, so a sliced master has no tail. Samples are read in 16-bit units,
// as the build reads its take. spec-tests/master-tail/cases.json is run by this file's node test and by MasterTailTwinTests.cs.
import { playedParams } from './ample-steps.mjs';
import { barBeats } from './meter.mjs';
import { floatAll } from './float-all.mjs';

/** The longest tail, in seconds (MasterTail.CapSeconds). */
export const TAIL_CAP_SECONDS = 30;
/** How long the sound must stay quiet before it is cut, in seconds (MasterTail.QuietSeconds). */
export const TAIL_QUIET_SECONDS = 0.3;
/** The level under which the sound counts as quiet, in dBFS RMS (MasterTail.QuietDb). */
export const TAIL_QUIET_DB = -90;

// Math.Round of .NET: a half goes to the even neighbour
const roundEven = (x) => {
  const r = Math.round(x);
  return Math.abs(x % 1) === 0.5 && r % 2 !== 0 ? r - 1 : r;
};

// a parameter value as MasterTail.IsOn reads it: trimmed, then the quotes taken off; undefined when it is not written
const text = (value) => (value === undefined || value === null ? undefined : String(value).trim().replace(/^"+|"+$/g, ''));

/** Whether the parameters of a master (read through the steps) ask for the tail: tail on or no tail, and no slice (MasterTail.IsOn). */
export function tailOn(params) {
  return (text(params?.tail) ?? 'on') === 'on' && !text(params?.slice_from) && !text(params?.slice_to);
}

/** Whether a master graph node ({ tpl, params, hasSections, ampleVersion }) of a song of `version` has its tail, as the build reads the block. */
export const tailPlays = (node, version) => node?.tpl === 'master' && tailOn(playedParams(node, {}, version));

/** The bars made after the last bar: enough for TAIL_CAP_SECONDS (MasterTail.Bars). */
export const tailBars = (sampleRate, samplesPerBar) => Math.ceil((TAIL_CAP_SECONDS * sampleRate) / Math.max(1, samplesPerBar));

/** The frames of one bar at a sample rate, as the preview and the build count them (whole milli-BPM, rounded down). */
export const barFrames = (sampleRate, tempo) => Math.floor((barBeats() * 60 * sampleRate * 1000) / Math.round((Number(tempo) || 120) * 1000));

/** The song's bars as the preview counts them: the end of the last placement, else the largest bars value, else 8. */
export const previewSongBars = (nodes) =>
  Math.max(0, ...nodes.flatMap((node) => (node.parts?.length ? node.parts.map((part) => part.at + part.length - 1) : [Number(node.params?.bars) || node.openBars || 0]))) || 8;

/**
 * Where the sound ends (MasterTail.End): the first sample at or after songEnd from which every channel stays quiet for TAIL_QUIET_SECONDS, never more than
 * TAIL_CAP_SECONDS after the song end, never past the audio. channels hold 16-bit sample values (one or two arrays); past the audio counts as quiet.
 */
export function tailEnd(channels, songEnd, sampleRate) {
  const length = channels.length === 0 ? 0 : Math.min(...channels.map((channel) => channel.length));
  const cap = Math.min(length, songEnd + roundEven(TAIL_CAP_SECONDS * sampleRate));
  if (songEnd >= cap) return Math.min(songEnd, length);
  const window = Math.max(1, roundEven(TAIL_QUIET_SECONDS * sampleRate));
  const full = 32768 * 0.000031622776601683795;   // 10^(TAIL_QUIET_DB / 20) as 0.2.2 gave it on x64: the same cut on every machine (#2515)
  const limit = full * full * window;   // a sum of squares under this over the window: the RMS is under TAIL_QUIET_DB
  const sums = new Float64Array(channels.length);
  for (let p = songEnd; p < cap; p++) {
    // the window is p .. p + window, slid one sample at a time
    if (p === songEnd) {
      for (let c = 0; c < channels.length; c++) for (let i = p; i < Math.min(length, p + window); i++) sums[c] += channels[c][i] * channels[c][i];
    } else {
      for (let c = 0; c < channels.length; c++) {
        const gone = channels[c][p - 1], added = p + window - 1 < length ? channels[c][p + window - 1] : 0;
        sums[c] += added * added - gone * gone;
      }
    }
    if (sums.every((sum) => sum < limit)) return p;
  }
  return cap;
}

/** The 16-bit value of a float sample of the preview (a float take is k / 32768 exactly). */
const sixteen = (value) => Math.max(-32768, Math.min(32767, Math.round(value * 32768)));

/** Cuts float audio ({ sampleRate, channels }) where its tail ends; songEnd is the first frame after the last bar (MasterTail.Cut). */
export function cutTail(audio, songEnd) {
  // ample 3: the samples are read as they are (MasterTail.EndFloat), x 32768 with no rounding; else as 16-bit values
  const ints = audio.channels.map((channel) => (floatAll() ? Float64Array.from(channel, (v) => v * 32768) : Int16Array.from(channel, sixteen)));
  const end = tailEnd(ints, songEnd, audio.sampleRate);
  if (end >= audio.channels[0].length) return audio;
  return { sampleRate: audio.sampleRate, channels: audio.channels.map((channel) => channel.slice(0, end)) };
}
