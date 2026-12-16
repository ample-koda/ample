// The AudioWorklet of the live macro block (Plaits): the MacroStage of macro-core.mjs, the class whose samples equal the build's take, played at the rate of the
// context. Messages: { type: 'init', tables, knobs, notes, seed, length, gain } (tables: the bytes of PlaitsTables.bin; seed as a decimal text; knobs as knobsOf makes
// them, notes as { start, held, pitch, velocity } in frames of the take), { type: 'seek', frame }, { type: 'play', on }. It sounds nothing before 'init' and 'play'. @ample:macro
import { MacroStage } from './macro-core.mjs';
import { setTables } from './macro-tables.mjs';

class MacroProcessor extends AudioWorkletProcessor {
  constructor() {
    super();
    this.stage = null; this.playing = false; this.left = new Float32Array(128); this.right = new Float32Array(128);
    this.port.onmessage = ({ data }) => this.message(data);
  }

  message(data) {
    if (data.type === 'init') {
      setTables(new Uint8Array(data.tables));
      this.stage = new MacroStage(data.knobs, data.notes, sampleRate, BigInt.asUintN(64, BigInt(data.seed)), data.length, data.gain);
      this.stage.float = data.float === true;   // ample 3
    } else if (data.type === 'seek' && this.stage) this.stage.skipTo(data.frame);
    else if (data.type === 'play') this.playing = data.on === true;
  }

  process(_inputs, outputs) {
    const out = outputs[0], n = out[0].length;
    if (!this.stage || !this.playing) return true;
    for (let at = 0; at < n;) {
      const got = this.stage.render(n - at);
      for (let i = 0; i < got; i++) {
        out[0][at + i] = this.stage.float ? this.stage.floatLeft[i] : this.stage.outLeft[i] / 32768;
        out[1 % out.length][at + i] = this.stage.float ? this.stage.floatRight[i] : this.stage.outRight[i] / 32768;
      }
      at += got;
    }
    return true;
  }
}
registerProcessor('ample-macro', MacroProcessor);
