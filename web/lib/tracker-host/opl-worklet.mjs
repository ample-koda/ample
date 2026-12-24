// The AudioWorklet of the live opl block: the engine of the build (opl-engine.mjs) with no notes of its own, played by messages
// { type: 'settings', sound, gain } and { type: 'on' | 'off' | 'all-off', pitch, velocity, at } (at is on the clock of the audio context). A note starts at its own frame:
// the block of 128 is split there. A new sound starts a new chip; the same sound keeps ringing. @ample:opl
import { OplEngine } from './opl-engine.mjs';

const MOST = 256;

class OplProcessor extends AudioWorkletProcessor {
  constructor() {
    super();
    this.engine = null;
    this.gain = new Float64Array(1);
    // the keys that wait, in the order of their frames
    this.frames = new Float64Array(MOST);
    this.keys = new Int32Array(MOST * 2);
    this.count = 0;
    this.port.onmessage = ({ data }) => {
      if (data.type === 'settings') {
        this.gain[0] = data.gain;
        if (data.sound) this.engine = new OplEngine(data.sound, [], sampleRate);
      } else if (data.type === 'all-off') { this.count = 0; this.engine?.allOff(); }
      else if (data.type === 'on') this.wait(data.at, data.pitch, Math.max(1, data.velocity ?? 96));
      else if (data.type === 'off') this.wait(data.at, data.pitch, 0);
    };
  }

  wait(at, pitch, velocity) {
    if (this.count === MOST) return;
    const frame = Math.max(currentFrame, Math.round((at || 0) * sampleRate));
    let place = this.count++;
    for (; place > 0 && this.frames[place - 1] > frame; place--) {
      this.frames[place] = this.frames[place - 1];
      this.keys[place * 2] = this.keys[place * 2 - 2];
      this.keys[place * 2 + 1] = this.keys[place * 2 - 1];
    }
    this.frames[place] = frame;
    this.keys[place * 2] = pitch;
    this.keys[place * 2 + 1] = velocity;
  }

  process(_inputs, outputs) {
    const left = outputs[0][0], right = outputs[0][1], n = left.length;
    if (!this.engine) return true;
    let at = 0;
    while (at < n) {
      let due = 0;
      while (due < this.count && this.frames[due] <= currentFrame + at) {
        this.engine.live(this.keys[due * 2], this.keys[due * 2 + 1]);
        due++;
      }
      if (due > 0) {
        this.frames.copyWithin(0, due, this.count);
        this.keys.copyWithin(0, due * 2, this.count * 2);
        this.count -= due;
      }
      const next = this.count > 0 ? Math.min(n, this.frames[0] - currentFrame) : n;
      this.engine.render(left, right, next - at, at);
      at = next;
    }
    for (let i = 0; i < n; i++) {
      left[i] *= this.gain[0];
      if (right) right[i] *= this.gain[0];
    }
    return true;
  }
}
registerProcessor('ample-opl', OplProcessor);
