// The reverb model alien-spaceship (room { model alien-spaceship }) in the browser: the Airwindows kAlienSpaceship (MIT, Chris Johnson) through the same
// translation of its double path as the engine (alien-spaceship-plugin.mjs, twin of AlienSpaceshipCore in ReverbAlienSpaceship.cs), so the render and the
// live room give the build's samples. Knobs { regen, derez, filter, early, position, wet }, 0..1 as the plugin's A to F.
import { floatAll } from './float-all.mjs';
import { makeAlienSpaceship } from './alien-spaceship-plugin.mjs';

const ORDER = ['regen', 'derez', 'filter', 'early', 'position', 'wet'];
const LETTERS = ['A', 'B', 'C', 'D', 'E', 'F'];

/** The plugin one frame at a time; configure() turns the knobs and keeps the room (the plugin reads its knobs per buffer the same way). */
export class AlienSpaceshipModel {
  constructor(rate, knobs) {
    this.plugin = makeAlienSpaceship(rate);
    this.configure(knobs);
  }

  configure(knobs) {
    ORDER.forEach((name, i) => { this.plugin.s[LETTERS[i]] = Math.fround(Number(knobs?.[name] ?? 0.5)); });
    this.plugin.setup();
  }

  /** Empties the room as a new model has it; the knobs stay. */
  clear() { this.plugin.start(); }

  /** One frame in (full scale 1.0), [left, right] out (the same array each time). */
  next(left, right) { return this.plugin.frame(left, right); }

  /** next() with the frame in this.inputs (the worklet: no number passed per frame, #2744); [left, right] out, the same array each time. */
  run() { return this.plugin.step(); }
  get inputs() { return this.plugin.inputs; }
}

/** A whole take, as AlienSpaceshipCore.Process: the 16-bit grid in, the model's doubles out (full scale 1.0). */
export function alienProcess(knobs, left, right, rate) {
  const model = new AlienSpaceshipModel(rate, knobs), n = left.length;
  const outL = new Float64Array(n), outR = new Float64Array(n);
  const grid = floatAll() ? (v) => v : (v) => Math.round(v * 32768) / 32768;   // float mode (ample 3): no 16-bit grid
  for (let i = 0; i < n; i++) {
    const out = model.next(grid(left[i]), grid(right.length === n ? right[i] : left[i]));
    outL[i] = out[0];
    outR[i] = out[1];
  }
  return [outL, outR];
}
