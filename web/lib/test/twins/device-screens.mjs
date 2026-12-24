import { PixelCanvas } from '../../pixel-canvas.mjs';
import { SIZE, drawText, shape, textWidth } from '../../pixel-font.mjs';
import { curveAt, findCurve } from '../../device-curves.mjs';
import { drawScreen, drawTextScreen, screenModel } from '../../device-screens.mjs';

const valuesOf = (all) => all.map(([name, norm, text]) => ({ name, norm, text }));
/** The model of a case: `curve` is written as the values of a block and the one that moves. */
export const modelOf = ({ curve, ...model }) => screenModel({ ...model, ...(curve ? { curve: findCurve(valuesOf(curve.all), curve.moving) } : {}) });
export default {
  canvas({ width, height, ops }) {
    const canvas = new PixelCanvas(width, height);
    for (const [what, ...a] of ops) canvas[what](...a);
    return canvas.rows();
  },
  text({ text, size, width, height, y, most }) {
    const canvas = new PixelCanvas(width, height);
    drawText(canvas, 0, y, shape(text), SIZE[size], most);
    return canvas.rows();
  },
  width: ({ text, size }) => textWidth(shape(text), SIZE[size]),
  curve({ all, moving, at }) { const curve = findCurve(valuesOf(all), moving); return { kind: curve.kind, mark: curve.mark, heights: at.map((place) => curveAt(curve, place)) }; },
  // a whole screen: its hash, and its rows where the case asks for them
  screen({ width, height, age, model, lines, rows }) {
    const canvas = new PixelCanvas(width, height);
    if (lines) drawTextScreen(canvas, ...lines); else drawScreen(canvas, modelOf(model), age ?? 0);
    return { hash: canvas.hash(), ...(rows ? { rows: canvas.rows() } : {}) };
  },
};
