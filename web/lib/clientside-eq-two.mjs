// The eq 2.0 in the browser (twin of Effects.EqWithSections, plan instrument-depth M13): a low shelf, a peak and a high shelf as biquads with a Q each, run as the bands of the
// peq 2.0. Gains and corners may follow curves. @ample:eq-two
import { curvePerSample } from './curve-reader.mjs';
import { readEq, sectionsOfText } from './effect-sections.mjs';
import { applyBands } from './clientside-peq-two.mjs';

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
// the leading number of a text, as ExtraEffect.NumberOf
const numberOf = (text, fallback) => {
  const m = /^[+-]?[0-9.]*/.exec(String(text ?? '').trim()), v = m && m[0] !== '' ? Number.parseFloat(m[0]) : NaN;
  return Number.isFinite(v) ? v : fallback;
};

/** The eq of a block with sections. options: { specs (the "sections" of the eq template), sections (read sections, else params.$sections as text) }. */
export async function eqWithSections(audio, params, signal, timing, options = {}) {
  const rate = audio.sampleRate, length = audio.channels[0]?.length ?? 0, stereo = audio.channels.length > 1;
  const samplesPerBar = Math.round(rate * 60 / (Number(timing?.tempo) || 120) * (Number(timing?.beatsPerBar) || 4)), firstBar = Number(timing?.firstBar) || 1;
  const patch = readEq('eq', options.sections ?? sectionsOfText(params.$sections), options.specs);
  const text = (name) => String(params[name] ?? '').trim().replace(/^"|"$/g, '').trim();
  const curve = (value, min, max) => curvePerSample(value, samplesPerBar, rate, firstBar, length, min, max);
  // the band section holds the value, else the flat option of the block (writing both is the error AMP2267)
  const pick = (written, flat) => (written.length > 0 ? written : text(flat));
  const fixed = (value, fallback, min, max) => clamp(numberOf(value, fallback), min, max);
  const lowHzText = pick(patch.low.hz, 'low_hz'), highHzText = pick(patch.high.hz, 'high_hz');
  const lowHzCurve = curve(lowHzText, 40, 2000), highHzCurve = curve(highHzText, 1000, 12000);
  let lowHz = fixed(lowHzText, 250, 40, 2000), highHz = fixed(highHzText, 3000, 1000, 12000);
  if (lowHz > highHz) [lowHz, highHz] = [highHz, lowHz];
  let midHzCurve = curve(patch.mid.hz, 20, 20000);
  const midHz = patch.mid.hz.length > 0 && !midHzCurve ? clamp(numberOf(patch.mid.hz, 1000), 20, 20000) : Math.sqrt(lowHz * highHz);
  if (!patch.mid.hz.length && (lowHzCurve || highHzCurve)) {
    midHzCurve = new Float64Array(length);
    for (let i = 0; i < length; i++) {
      const lo = lowHzCurve ? lowHzCurve[Math.min(i, lowHzCurve.length - 1)] : lowHz, hi = highHzCurve ? highHzCurve[Math.min(i, highHzCurve.length - 1)] : highHz;
      midHzCurve[i] = Math.sqrt(Math.max(1, lo) * Math.max(1, hi));
    }
  }
  const lowGain = pick(patch.low.gain, 'low'), midGain = pick(patch.mid.gain, 'mid'), highGain = pick(patch.high.gain, 'high');
  const lowCurve = curve(lowGain, -12, 12), midCurve = curve(midGain, -12, 12), highCurve = curve(highGain, -12, 12);
  const band = (type, hzCurve, hz, gainCurve, gain, section) => ({
    type, slope: 12, stereo: 'stereo', dynamic: 'off', thresholdDb: 0, ratio: 1, attackMs: 0, releaseMs: 0, hzCurve, hz, gainCurve, gain,
    qCurve: curve(section.q, 0.1, 18), q: section.qValue,
  });
  const bands = [
    band('lowshelf', lowHzCurve, lowHz, lowCurve, fixed(lowGain, 0, -12, 12), patch.low),
    band('peak', midHzCurve, midHz, midCurve, fixed(midGain, 0, -12, 12), patch.mid),
    band('highshelf', highHzCurve, highHz, highCurve, fixed(highGain, 0, -12, 12), patch.high),
  ].filter((b) => b.gainCurve || b.gain !== 0);
  const l = Float64Array.from(audio.channels[0]), r = stereo ? Float64Array.from(audio.channels[1]) : l;
  await applyBands(l, r, stereo, bands, patch.outputGainDb, rate, signal);
  return { sampleRate: rate, channels: stereo ? [Float32Array.from(l), Float32Array.from(r)] : [Float32Array.from(l)] };
}
