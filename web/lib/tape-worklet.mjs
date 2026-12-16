// The AudioWorklet of the live tape: the core of the offline render (tape-core.mjs, the engine's ToTape9 and TapeDust sample for sample), a block
// of 128 samples at a time on the 16-bit grid of the build. processorOptions { params }; messages { params } turn the knobs and keep the state
// (flutter, head bump and grain go on). @ample:tape
import { setFloatAll } from './float-all.mjs';
import { TapeStage } from './tape-core.mjs';
import { Silence } from './worklet-channels.mjs';

class TapeProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.float = options?.processorOptions?.floatAll === true;   // ample 3: the cores leave their 16-bit steps out
    this.silence = new Silence();   // the channel and the lists of process() are made once: a block makes no garbage (#2744)
    this.stage = new TapeStage(sampleRate, options.processorOptions?.params || {});
    this.port.onmessage = ({ data }) => {
      if (data.floatAll !== undefined) this.float = data.floatAll === true; if (data.params) this.stage.configure(data.params); };
  }

  process(inputs, outputs) {
    setFloatAll(this.float);
    const out = outputs[0], input = inputs[0], n = out[0].length;
    const ins = input.length ? input : this.silence.of(n);
    this.stage.process(ins, out, 0, n);
    return true;
  }
}
registerProcessor('ample-tape', TapeProcessor);
