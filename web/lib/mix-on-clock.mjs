// The mixer and the master of the preview on the clock of a song with later tempos or meters (OD-11). A mix there is one long bar: its length is the frames of all the bars of the song
// (and the tail bars after them), and every input stands in it where its block starts, at the frame of that bar (BarStart: the placement of Renderers.Mixer, Overlap). The sum is the
// integer sum of the build (a long per sample: left x gain / 32768, then the soft knee), so it equals the build, where the float mix of clientside-mix.mjs is close to it.
// Only what the clock changes is done here: a mixer with pan, channels, a fader or a curve plays the built take. Node-safe.
import { audibleLanes } from './live-mixer.mjs';
import { LISTED_INPUTS, channelList, channelOf } from './mix-channels.mjs';
import { gainFromCentiDb, hundredths } from './fixed-math.mjs';
import { masterHoldsTruePeak, wholeMasterAudio } from './clientside-mix.mjs';
import { serverDb } from './server-int.mjs';
import { floatAll } from './float-all.mjs';
import { cutTail } from './master-tail.mjs';

const CAP_SECONDS = 30;   // MasterTail.CapSeconds

/** The bars after the song that hold the longest tail, on the clock of the song (MasterTail.Bars). */
export function tailBarsOnClock(clock, songBars) {
  const end = clock.barStart(songBars + 1) + Math.ceil(CAP_SECONDS * clock.rate);
  let bars = 1;
  while (clock.barStart(songBars + bars + 1) < end) bars++;
  return bars;
}

/** Soft knee of the build's 16-bit output (FixedAudio.Limit with the knee on). */
function limit(value) {
  const magnitude = Math.min(Math.abs(value), 1_000_000_000), knee = 30_000, range = 32767 - knee;
  const limited = magnitude > knee ? knee + Math.trunc(((magnitude - knee) * range) / ((magnitude - knee) + range)) : magnitude;
  return value < 0 ? -limited : limited;
}

const mono = (audio) => (audio.channels.length === 1 || audio.channels[0] === audio.channels[1] || audio.channels[0].every((v, i) => v === audio.channels[1][i]) ? audio.channels[0] : null);

/** Whether the browser sums this mixer on the clock: gains, mutes and solos only; no pan, channels, fader, bus gain or curve. params: the written parameters. */
export function mixesOnClock(tpl, params) {
  if (tpl !== 'mixer' && tpl !== 'bus') return false;
  const written = (name) => String(params?.[name] ?? '').trim().replace(/^"|"$/g, '').trim();
  // a bus has one more gain for the whole sum, and a mute (a gain with a curve plays the take: it is the check for '(' below)
  if (['pan', 'channels', 'fader', 'fader-curve',
    ...(tpl === 'mixer' ? ['gain'] : [])].some((name) => written(name) !== '' && !(name === 'pan' && /^(c|centre|center|\s)*$/i.test(written(name))))) return false;
  if (Object.keys(params ?? {}).some((name) => channelOf(name)?.kind === 'pan' && !/^(c|centre|center|)$/i.test(written(name)))) return false;   // pan2: placed, so the take plays
  return !Object.values(params ?? {}).some((value) => typeof value !== 'string' || value.includes('('));
}

/**
 * The mix of a mixer on the clock. inputs: [{ audio: { sampleRate, channels }, index, offset }]: the take of a block, which input of the mixer (from 0) and the frame of the mix where
 * the take starts (clock.barStart of its bar). frames: the length of the mix. Returns { sampleRate, channels }: one, or two when an input is stereo.
 */
export function mixOnClock(inputs, params, frames, tpl = 'mixer') {
  const sampleRate = inputs[0].audio.sampleRate, levels = channelList(params, 'gain');   // gain2 goes before the second item of the list
  const audible = audibleLanes(params, inputs.reduce((most, { index }) => Math.max(most, index + 1), LISTED_INPUTS)), sum = new Float64Array(frames);
  const written = (name) => String(params?.[name] ?? '').trim().replace(/^"|"$/g, '').trim();
  const busGain = tpl === 'bus' ? (written('mute') === 'on' ? 0 : gainFromCentiDb(hundredths(written('gain'), 0))) : 32768;
  // as in the build, one stereo input makes the mix stereo, and an input of one channel then stands in the middle: the same on both sides
  // (audio.stereo: a take of two channels, also when both sides are the same)
  const stereo = inputs.some(({ audio }) => audio.stereo || !mono(audio)), sums = stereo ? [sum, new Float64Array(frames)] : [sum], float = floatAll();
  for (const { audio, index, offset = 0 } of inputs) {
    if (audible[index] === false) continue;
    const gain = gainFromCentiDb(hundredths(levels[index] ?? '0', 0)), one = mono(audio);
    sums.forEach((to, side) => {
      const from = one ?? audio.channels[side], end = Math.min(frames, offset + from.length);
      // ample 3: the takes are float and the mix is their sum times the gains, no rounding and no soft knee (Renderers.Mixer.FloatMix)
      if (float) for (let i = Math.max(0, offset); i < end; i++) to[i] += from[i - offset] * (gain / 32768);
      else for (let i = Math.max(0, offset); i < end; i++) to[i] += Math.trunc((Math.round(from[i - offset] * 32768) * gain) / 32768);
    });
  }
  const whole = float ? (v) => (tpl === 'bus' ? v * (busGain / 32768) : v) : (v) => limit(tpl === 'bus' ? Math.trunc(v * busGain / 32768) : v) / 32768;
  return { sampleRate, channels: sums.map((side) => Float32Array.from(side, whole)), ...(stereo ? { stereo } : {}) };
}

/**
 * The master on the clock: the limiter of the build on the mix, and where the tail ends (MasterTail), when the master has one. songEnd: the first frame after the last bar of the song
 * (clock.barStart(songBars + 1)). Returns null for what is not done here (a slice, a float take).
 */
export async function masterOnClock(audio, params, songEnd, signal) {
  const written = (name) => String(params?.[name] ?? '').trim().replace(/^"|"$/g, '').trim();
  if (written('enabled') === 'off') return audio;
  if (written('slice_from') !== '' || written('slice_to') !== '') return null;
  const limited = await wholeMasterAudio(audio, Math.max(-12, Math.min(0, serverDb(params.limiter, -1))), masterHoldsTruePeak(params), signal);
  return written('tail') === 'off' ? limited : cutTail(limited, songEnd);
}
