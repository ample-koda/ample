// The delay 2.0 in the browser (twin of Effects.DelayWithSections and DelayTwo.Process, plan instrument-depth M13): up to two echo lines with their own time, a count of
// stages, filters and saturation on what goes round again, a wobble of the time, ducking and a freeze. Deterministic. @ample:delay-two
import { pause } from './yield-slice.mjs';
import { PLATFORM } from './sample-math.mjs';
import { serverDb } from './server-int.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { readDelay, sectionsOfText, roundHalfEven, MAX_ECHO_MS, MAX_TAP_SPAN_MS } from './effect-sections.mjs';
import { AmpleError } from './voice-synth-patch.mjs';
import { delayTimeSamples, readsOldDelayTime } from './delay-time.mjs';
import { syncedSeconds } from './voice-modulators.mjs';

// Effects.DelayWithSections reads `sync` and the echo times with 4 beats a bar in every meter (SyncedSeconds(sync, bpm), ReadDelay without a meter), so "1 bar"
// is 4 quarter notes in 3/4 too; the twin counts the same (#2018 review 3; the engine rule is an open question in plan/findings.md)
const ENGINE_DELAY_BEATS = 4;
import { createEnvelopeFollower } from './voice-modmatrix.mjs';
import { cos, exp, exp10, exp2, sin } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)

const hundredths = (text, fallback) => Math.round(serverDb(text, fallback / 100) * 100);
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const isCurve = (text) => /^\s*"?\s*(auto|lfo|env)\(/.test(String(text ?? ''));

/** A level 0..1 per frame for a mix: a curve (percent) or the fixed value. */
export function mixLane(text, samplesPerBar, rate, firstBar, length, fallback) {
  const curve = isCurve(text) ? curvePerSample(text, samplesPerBar, rate, firstBar, length, 0, 100) : null;
  if (curve) return (i) => curve[Math.min(i, curve.length - 1)] / 100;
  const fixed = clamp(hundredths(text, fallback), 0, 10000) / 10000;
  return () => fixed;
}

/** freeze: off, on, a percent or a curve, as a level 0..1 per frame. */
export function freezeLane(text, samplesPerBar, rate, firstBar, length) {
  const t = String(text ?? '').trim();
  if (t.length === 0 || t === 'off') return () => 0;
  if (t === 'on') return () => 1;
  const curve = curvePerSample(t, samplesPerBar, rate, firstBar, length, 0, 100);
  const fixed = clamp(hundredths(t, 0), 0, 10000) / 10000;
  return curve ? (i) => curve[Math.min(i, curve.length - 1)] / 100 : () => fixed;
}

/**
 * The delay of a block with sections. options: { specs (the "sections" of the delay template), sections (read sections, else params.$sections as text), beatsPerBar,
 *   block (the block's name, for the messages, as the server) }.
 * Returns { sampleRate, channels }: stereo unless the input is mono and the mode keeps it mono.
 */
export async function delayWithSections(audio, params, signal, tempo, firstBar, options = {}) {
  const rate = audio.sampleRate, length = audio.channels[0].length, beatsPerBar = options.beatsPerBar || 4;
  const samplesPerBar = Math.floor(beatsPerBar * 60 * rate * 1000 / Math.round((Number(tempo) || 120) * 1000)), bpm = rate * 60 * beatsPerBar / samplesPerBar;
  const name = options.block ?? 'delay';
  const sections = options.sections ?? sectionsOfText(params.$sections), s = readDelay(name, sections, options.specs, bpm, ENGINE_DELAY_BEATS);
  const stereoIn = audio.channels.length > 1, left = audio.channels[0], right = audio.channels[1] ?? left;
  const sync = String(params.sync ?? '').trim().replace(/ step$/, '').trimEnd();
  let timeCurve = null, shared;
  if (sync.length > 0 && sync !== 'off') {
    shared = roundHalfEven(Math.min(MAX_ECHO_MS, syncedSeconds(sync, bpm, ENGINE_DELAY_BEATS) * 1000) * rate / 1000);
  } else {
    timeCurve = isCurve(params.time) ? curvePerSample(params.time, samplesPerBar, rate, firstBar, length, 1, 2000) : null;
    shared = delayTimeSamples(clamp(hundredths(params.time ?? '250 ms', 25000), 100, 200000), rate, readsOldDelayTime(params));
  }
  if (s.taps) {
    // the taps section: a fixed number of copies, no feedback (DelayTwo.Taps)
    if (params.feedback !== undefined) throw new AmpleError(`${name}: taps: taps has no feedback (each echo is gain-step below the one before): leave feedback out`);
    if (s.taps.timeMs <= 0 && timeCurve) throw new AmpleError(`${name}: taps: the time of the taps is fixed: write time in the taps section`);
    const every = s.taps.timeMs > 0 ? roundHalfEven(s.taps.timeMs * rate / 1000) : shared;
    if (every * s.taps.count * 1000 / rate > MAX_TAP_SPAN_MS) throw new AmpleError(`${name}: taps: count x time is longer than ${MAX_TAP_SPAN_MS} ms`);
    const out = await processTaps(s.taps, s.dry, left, right, mixLane(params.mix ?? '30', samplesPerBar, rate, firstBar, length, 3000), rate, every,
      (firstBar - 1) * samplesPerBar, signal);
    return { sampleRate: rate, channels: out };
  }
  const longest = Math.max(timeCurve ? 2000 * rate / 1000 : shared, Math.max(s.leftMs, s.rightMs) * rate / 1000);
  const side = (ms) => {
    if (ms > 0) { const own = roundHalfEven(ms * rate / 1000); return () => own; }
    return timeCurve ? (i) => timeCurve[Math.min(i, timeCurve.length - 1)] * rate / 1000 : () => shared;
  };
  const feedbackCurve = isCurve(params.feedback) ? curvePerSample(params.feedback, samplesPerBar, rate, firstBar, length, 0, 90) : null;
  const feedbackFixed = clamp(hundredths(params.feedback ?? '35', 3500), 0, 9000) / 10000;
  const lanes = {
    left: side(s.leftMs), right: side(s.rightMs), feedback: feedbackCurve ? (i) => feedbackCurve[Math.min(i, feedbackCurve.length - 1)] / 100 : () => feedbackFixed,
    mix: mixLane(params.mix ?? '30', samplesPerBar, rate, firstBar, length, 3000), freeze: freezeLane(s.freeze, samplesPerBar, rate, firstBar, length),
  };
  const out = await processDelay(s, left, right, lanes, rate, longest, (firstBar - 1) * samplesPerBar, signal);
  return { sampleRate: rate, channels: stereoIn || s.mode !== 'mono' || s.pan !== 0 ? out : [out[0]] };
}

/** Where a tap sits: equal power, left sqrt2 cos t, right sqrt2 sin t, t = (pan + 1) / 2 x pi / 2; the centre is exactly 1 on both sides. */
function tapPlace(pan) {
  if (pan === 0) return [1, 1];
  const t = (clamp(pan, -1, 1) + 1) / 2 * (Math.PI / 2);
  return [Math.SQRT2 * cos(t), Math.SQRT2 * sin(t)];
}

/** The longest window of the pitch of a tap, in seconds (DelayTwo.TapWindowSeconds). */
const TAP_WINDOW_SECONDS = 0.05;

// twin of DelayTwo.Taps: count echoes, echo k at k x gain-step dB, at pan + k x pan-step (clamped), k x pitch-step cents higher; the sound itself sits at pan
async function processTaps(taps, dry, left, right, mix, rate, time, songStart, signal) {
  const length = left.length, outL = new Float64Array(length), outR = new Float64Array(length);
  const [dryL, dryR] = tapPlace(taps.pan);
  for (let i = 0; i < length; i++) { outL[i] = left[i] * dry * dryL; outR[i] = right[i] * dry * dryR; }
  const window = Math.max(1, Math.min(Math.round(TAP_WINDOW_SECONDS * rate), time));
  // the sound before the block's first frame is silence (as in a full build whose earlier bars are silent), also between it and frame 0
  const read = (side, at) => {
    if (at <= -1 || at > length - 1) return 0;
    const whole = Math.floor(at), part = at - whole, a = whole < 0 ? 0 : side[whole];
    return part === 0 ? a : a + (side[whole + 1] - a) * part;
  };
  for (let k = 1; k <= taps.count; k++) {
    signal?.throwIfAborted();
    const gain = exp10(k * taps.gainStepDb / 20), lag = k * time;
    let [gainL, gainR] = tapPlace(taps.pan + k * taps.panStep);
    gainL *= gain; gainR *= gain;
    const cents = k * taps.pitchStepCents;
    if (cents === 0) {
      for (let i = lag; i < length; i++) { const level = mix(i); outL[i] += left[i - lag] * gainL * level; outR[i] += right[i - lag] * gainR * level; }
    } else {
      // two reads whose delay slides by 1 - ratio per sample across one window around k x the time, faded by sin squared
      const slide = (1 - exp2(cents / 1200)) / window;
      for (let i = 0; i < length; i++) {
        let phase = (songStart + i) * slide;
        phase -= Math.floor(phase);
        let other = phase + 0.5;
        if (other >= 1) other -= 1;
        const first = sin(Math.PI * phase), second = sin(Math.PI * other);
        const at1 = i - Math.max(1, lag - window / 2 + window * phase), at2 = i - Math.max(1, lag - window / 2 + window * other);
        const w1 = first * first, w2 = second * second, level = mix(i);
        outL[i] += (read(left, at1) * w1 + read(left, at2) * w2) * gainL * level;
        outR[i] += (read(right, at1) * w1 + read(right, at2) * w2) * gainR * level;
      }
    }
    await pause();
  }
  return [Float32Array.from(outL, (v) => clamp(v, -1, 1)), Float32Array.from(outR, (v) => clamp(v, -1, 1))];
}

async function processDelay(s, left, right, lanes, rate, maxSamples, songStart, signal) {
  const length = left.length, stages = Math.max(1, s.count), wobble = s.wobbleHz > 0 ? s.wobbleMs * rate / 1000 : 0;
  const size = Math.ceil(maxSamples + wobble) + 2;
  const lineL = Array.from({ length: stages }, () => new Float64Array(size)), lineR = Array.from({ length: stages }, () => new Float64Array(size));
  const state = () => Array.from({ length: stages }, () => [0, 0]), low = state(), high = state();
  const cutOf = (hz) => (hz > 0 ? 1 - exp(-2 * Math.PI * Math.min(hz, rate * 0.49) / rate) : 0);
  const lowCut = cutOf(s.lowCutHz), highCut = cutOf(s.highCutHz);
  // delay 2.0 has no math word: its follower keeps the platform's maths, as the preview played it (#2515)
  const follower = s.duck > 0 ? createEnvelopeFollower(5, s.duckReleaseMs, rate, PLATFORM) : null;
  const mono = s.mode === 'mono', swaps = s.mode === 'pingpong' || s.mode === 'cross' || s.mode === 'alternate';
  const panL = s.pan > 0 ? 1 - s.pan : 1, panR = s.pan < 0 ? 1 + s.pan : 1;
  const outL = new Float32Array(length), outR = new Float32Array(length), readL = new Float64Array(stages), readR = new Float64Array(stages);
  const read = (ring, i, time) => {
    const at = i - time;
    if (at < 0) return 0;
    const whole = Math.floor(at), part = at - whole, a = ring[whole % size];
    return part === 0 ? a : a + (ring[(whole + 1) % size] - a) * part;
  };
  // what goes round again: filtered, saturated and scaled by the feedback
  const again = (v, stage, sideIndex, feedback, freeze) => {
    const kept = v;
    if (lowCut > 0) { const st = low[stage]; st[sideIndex] += lowCut * (v - st[sideIndex]); v -= st[sideIndex]; }
    if (highCut > 0) { const st = high[stage]; st[sideIndex] += highCut * (v - st[sideIndex]); v = st[sideIndex]; }
    if (s.saturation > 0) v += s.saturation * (v / Math.sqrt(1 + v * v) - v);
    return (freeze > 0 ? v * (1 - freeze) + kept * freeze : v) * feedback;   // a frozen loop (freeze 1) takes none of the filters and holds the sound as it is
  };
  for (let start = 0; start < length; start += 32768) {
    signal?.throwIfAborted();
    const end = Math.min(length, start + 32768);
    for (let i = start; i < end; i++) {
      const freeze = lanes.freeze(i);
      let move = wobble > 0 ? wobble * sin(2 * Math.PI * s.wobbleHz * ((songStart + i) / rate)) : 0;
      if (freeze > 0) move *= 1 - freeze;   // a frozen loop does not wobble
      let timeL = Math.max(1, lanes.left(i) + move), timeR = Math.max(1, lanes.right(i) + move);
      // a whole number of samples reads without interpolation, which is a loss each time round: a frozen loop reads whole samples
      if (freeze > 0) { timeL += (Math.floor(timeL + 0.5) - timeL) * freeze; timeR += (Math.floor(timeR + 0.5) - timeR) * freeze; }
      let feedback = lanes.feedback(i);
      // freeze: no new sound goes in and the feedback rises to 1, so what is in the lines keeps going round
      if (freeze > 0) feedback = freeze >= 1 ? 1 : feedback + (1 - feedback) * freeze;
      let wetL = 0, wetR = 0;
      for (let g = 0; g < stages; g++) {
        readL[g] = read(lineL[g], i, timeL);
        readR[g] = mono ? 0 : read(lineR[g], i, timeR);
        wetL += readL[g]; wetR += readR[g];
      }
      if (mono) wetR = wetL;
      const inL = left[i], inR = right[i];
      let firstL = inL, firstR = inR;
      if (s.mode === 'mono' || s.mode === 'pingpong') { firstL = (inL + inR) / 2; firstR = 0; } else if (s.mode === 'inverted' || s.mode === 'alternate') { firstL = inR; firstR = inL; }
      for (let g = 0; g < stages; g++) {
        const entry = s.input * (1 - freeze);
        let toL = g === 0 ? firstL * entry : 0, toR = g === 0 ? firstR * entry : 0;
        let from = s.count === 0 ? g : g - 1, closing = 1;   // without a count the one stage feeds itself
        if (s.count > 0 && g === 0 && freeze > 0) { from = stages - 1; closing = freeze; }   // frozen: the last stage feeds the first, so the echoes go round in a ring
        if (from >= 0) {
          const backL = swaps ? readR[from] : readL[from], backR = swaps ? readL[from] : readR[from];
          toL += closing * again(backL, g, 0, feedback, freeze);
          if (!mono) toR += closing * again(backR, g, 1, feedback, freeze);
        }
        lineL[g][i % size] = toL; lineR[g][i % size] = toR;
      }
      let level = lanes.mix(i);
      if (follower) level *= 1 - s.duck * Math.min(1, follower.process(Math.max(Math.abs(inL), Math.abs(inR))));
      outL[i] = clamp(inL * s.dry + wetL * level * panL, -1, 1);
      outR[i] = clamp(inR * s.dry + wetR * level * panR, -1, 1);
    }
    await pause();
  }
  return [outL, outR];
}
