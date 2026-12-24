// The value a curve has at a place. A parameter with a curve is no longer one number: a knob, a controller that has to take it over and a display ask here what holds where the song is.
// Twin of src/Ample.Serendipity/CurvePlace.cs; the shared cases are spec-tests/twins/curve-place.json. Pure.
import { panPoints } from './live-pan-auto.mjs';
import { valueNow } from './automation-model.mjs';
import { blockLate, blockOrigin, isArranged } from './range-take.mjs';
import { evenBeats } from './meter.mjs';

const BAR_SAMPLES = 1_000_000;   // a bar in steps fine enough for four decimals of a bar

/**
 * The value of an auto, lfo or env at a place, as the build joins its points: straight lines in the value, whatever the axis of the editor is. bar: in the bars of the block, 1 is its start;
 * barSeconds: the length of a bar, for points in seconds. Null when the text is no such curve (a number, a fade, a control, a malformed text).
 */
export function curveValueAtBar(text, bar, barSeconds = 2) {
  const curve = String(text ?? '').trim().replace(/^"|"$/g, '').trim().replace(/^(auto|lfo|env)\s+\(/, '$1(');
  if (!/^(auto|lfo|env)\(/.test(curve) || !Number.isFinite(bar)) return null;
  const points = panPoints(curve.replaceAll('%', ''), BAR_SAMPLES, Math.max(1, Math.round(BAR_SAMPLES / (barSeconds > 0 ? barSeconds : 2))), true);
  if (!points?.length) return null;
  const at = (bar - 1) * BAR_SAMPLES;
  if (at <= points[0].sample) return points[0].value;
  for (let i = 0; i + 1 < points.length; i++) {
    const a = points[i], b = points[i + 1];
    if (at < b.sample) return a.value + ((b.value - a.value) * (at - a.sample)) / Math.max(1, b.sample - a.sample);
  }
  return points.at(-1).value;
}

/** The value a parameter has where the song is: the curve there, else the plain value, else the default of its template. song: { blocks (of the document), barSeconds }; node: { id, params }. */
export function valueAtSongBar({ blocks = [], barSeconds = 2 } = {}, template, node, name, songBar) {
  const origin = (isArranged(blocks, node.id) ? 1 : blockOrigin(blocks, node.id)) + blockLate(blocks, node.id, evenBeats());   // a clip inside its bar is heard that much later
  return curveValueAtBar(node.params?.[name], songBar - origin + 1, barSeconds) ?? valueNow(template, node.params, name);
}
