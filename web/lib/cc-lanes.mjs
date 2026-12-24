// The controllers of a midi-clip as one value per frame of the take, for the sources cc0 to cc127 of the sampler and the synth: the JavaScript twin of
// Ample.Audio.Engine.CcLanes. A controller is a number, on/off or an automation curve (auto, lfo, env); the value holds between two events. @ample:cc-lanes
import { curveAt } from './clientside-control-curves.mjs';
import { panPoints } from './live-pan-auto.mjs';
import { isRandomCurve, randomCurvePoints } from './random-curves.mjs';
import { requireMath } from './sample-math.mjs';

// the index of the event of a lane that holds at a frame (of two events at one frame the later one), or -1 before the first (twin of CcLanes.Lane.IndexAt)
function indexAt(lane, frame) {
  const { starts } = lane, i = lane.last;
  if (i < starts.length && starts[i] <= frame && (i + 1 === starts.length || starts[i + 1] > frame)) return i;
  let lo = 0, hi = starts.length - 1, found = -1;
  while (lo <= hi) {
    const mid = (lo + hi) >>> 1;
    if (starts[mid] <= frame) { found = mid; lo = mid + 1; } else hi = mid - 1;
  }
  if (found >= 0) lane.last = found;
  return found;
}
// the value without its dB unit (-6dB, auto(1:0dB, 2:-12dB)), as ClipControlSyntax.Plain
const plain = (text) => String(text ?? '').trim().replace(/^"|"$/g, '').replace(/dB/gi, '').trim();
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

// the SoundFont concave curve (Sf2Modulators.Concave, 0..32768), which gives the attenuation of a controller value 127 down to 0
const CONCAVE = [
  0, 47, 94, 142, 190, 238, 287, 336, 386, 436, 486, 537, 589, 640, 693, 745,
  798, 852, 906, 961, 1016, 1072, 1128, 1185, 1242, 1300, 1358, 1417, 1477, 1537, 1598, 1659,
  1721, 1784, 1848, 1912, 1976, 2042, 2108, 2175, 2243, 2312, 2381, 2451, 2522, 2594, 2667, 2740,
  2815, 2891, 2967, 3045, 3123, 3203, 3283, 3365, 3448, 3532, 3618, 3704, 3792, 3881, 3972, 4064,
  4157, 4252, 4348, 4446, 4546, 4647, 4750, 4855, 4962, 5071, 5182, 5295, 5410, 5527, 5647, 5769,
  5894, 6022, 6152, 6285, 6422, 6561, 6704, 6850, 7001, 7155, 7313, 7475, 7642, 7814, 7991, 8174,
  8362, 8556, 8757, 8965, 9181, 9405, 9637, 9879, 10132, 10395, 10671, 10961, 11265, 11585, 11924, 12284,
  12666, 13075, 13515, 13990, 14505, 15071, 15695, 16394, 17186, 18100, 19181, 20504, 22210, 24614, 28724, 32768,
];

// the controller value whose attenuation on the concave curve is closest to the centibels (twin of Sf2Modulators.ControllerForAttenuation)
function controllerForAttenuation(centibels) {
  let best = 127, bestError = Infinity;
  for (let value = 127; value >= 0; value--) {
    const error = Math.abs(Math.trunc(CONCAVE[127 - value] * 960 / 32768) - centibels);
    if (error < bestError) { bestError = error; best = value; }
  }
  return best;
}

// a value of the clip as a controller value 0..127 (twin of ClipControls.Raw)
const rawOf = (unit, value) => {
  if (unit === 'db') return controllerForAttenuation(-clamp(value, -96, 0) * 10);
  if (unit === 'percent') return Math.trunc(clamp(value, 0, 100) * 127 / 100);
  if (unit === 'pan') return 64 + Math.trunc(clamp(value, -100, 100) * 63 / 100);
  if (unit === 'onoff') return value >= 50 ? 127 : 0;
  return clamp(value, 0, 127);
};

// a level in dB with decimals (twin of ClipControls.RawCenti): hundredths of a dB, to the nearest tenth
const rawLevel = (db) => controllerForAttenuation(Math.floor((Math.round(-clamp(db, -96, 0) * 100) + 5) / 10));

/**
 * The events [{ sample, value }] of one controller over the take (twin of ClipControls.Events), or null for a form this port does not read.
 * ctlPoints: the points of the controls the song binds (`ctl:name` in the engine, ControlBinding.Points) as a Map or an object, name to [{ sample, value }], with the sample on the
 * timeline of the song. decimals: a dB value is read with its decimals (ample 4, ClipLevels in C#); without it such a number gives no event and such a curve is null.
 */
export function ccEvents(text, unit, firstBar, samplesPerBar, rate, length, ctlPoints = null, decimals = false) {
  const t = plain(Array.isArray(text) ? '' : text);
  if (unit === 'onoff' && (t === 'on' || t === 'off')) return [{ sample: 0, value: t === 'on' ? 127 : 0 }];
  if (/^[+-]?\d+$/.test(t)) return [{ sample: 0, value: rawOf(unit, Number(t)) }];
  const level = decimals && unit === 'db';
  if (level && /^[+-]?(\d+\.\d*|\.\d+)$/.test(t)) return [{ sample: 0, value: rawLevel(Number(t)) }];
  if (length <= 0) return [];
  // the points of a control (a ctl: binding in the engine), a random or walk curve, or auto, lfo and env
  const bound = /^ctl:/.test(t) ? (ctlPoints instanceof Map ? ctlPoints.get(t) : ctlPoints?.[t]) : null;
  const written = Array.isArray(text) ? text : bound;
  const points = written ? (written.length ? written : null)
    : isRandomCurve(t) ? randomCurvePoints(t, samplesPerBar, rate) : panPoints(t, samplesPerBar, rate, level);
  if (!points) return null;
  const curve = curveAt(points, firstBar, samplesPerBar, length, (v) => (level ? rawLevel(v) : rawOf(unit, v))), events = [{ sample: 0, value: curve[0] }];
  for (let i = 32; i < length; i += 32) if (curve[i] !== events[events.length - 1].value) events.push({ sample: i, value: curve[i] });
  return events;
}

/** The `cc "74=auto(1:20, 4:100) 67=127"` parameter of a clip as [{ cc, value, unit: 'raw' }] (twin of ClipControlSyntax.ParseCc for the forms above). */
export function parseCc(text) {
  const out = [];
  for (const m of plain(text).matchAll(/(\d+)\s*=\s*((?:auto|lfo|env|random|walk)\([^)]*\)|\S+)/g)) out.push({ cc: Number(m[1]), value: m[2], unit: 'raw' });
  return out;
}

/** The lanes of the controls [{ cc, value, unit }] of a clip (twin of CcLanes.Read): value(number, frame, fallback), or null when there is none. */
export function readCcLanes(controls, firstBar, samplesPerBar, rate, length, ctlPoints = null) {
  if (!controls?.length || length <= 0) return null;
  const lanes = new Map();
  for (const entry of controls) {
    if (!(entry.cc >= 0 && entry.cc <= 127)) continue;
    const events = ccEvents(entry.value, entry.unit ?? 'raw', firstBar, samplesPerBar, rate, length, ctlPoints, entry.decimals === true);
    if (!events?.length) continue;
    // the events, not a value per frame (a take of 5 minutes at 44.1 kHz would hold 13 MB per controller)
    lanes.set(entry.cc, { starts: Int32Array.from(events, (e) => clamp(e.sample, 0, length)), values: Uint8Array.from(events, (e) => clamp(e.value, 0, 127)), length, last: 0 });
  }
  if (!lanes.size) return null;
  return {
    value(number, frame, fallback) {
      const lane = lanes.get(number);
      if (!lane) return fallback;
      const at = indexAt(lane, clamp(frame, 0, lane.length - 1));
      return at < 0 ? fallback : lane.values[at] / 127;
    },
    /**
     * The value after a one-pole smoothing of ms (twin of CcLanes.Smoothed): the written values of the last eight time constants are run through the filter.
     * M: the maths of the block that reads it (sample-math.mjs, #2515), required (#2707).
     */
    smoothed(number, frame, fallback, ms, sampleRate, M) {
      requireMath(M);
      if (!(ms > 0) || !lanes.has(number)) return this.value(number, frame, fallback);
      const pole = M.exp(-1000 / (ms * sampleRate)), first = frame - Math.min(frame, Math.ceil(ms * sampleRate / 1000 * 8));
      let y = this.value(number, first, fallback);
      for (let i = first + 1; i <= frame; i++) y = pole * y + (1 - pole) * this.value(number, i, fallback);
      return y;
    },
  };
}
