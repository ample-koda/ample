// The AudioWorklet of the live orbitkick: the core of the offline render (orbitkick-core.mjs, the engine's kick synth), a block of 128 samples at a time.
// The sound goes in and out on the 16-bit grid of the build. processorOptions { params }; messages { params } turn the knobs and keep the state. @ample:orbitkick
import { OrbitKickStage } from './orbitkick-core.mjs';
import { Silence } from './worklet-channels.mjs';

class OrbitKickProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.silence = new Silence();   // the channel and the lists of process() are made once: a block makes no garbage (#2744)
    // float: the song is ample 3 with float takes (the preview passes it; a 16-bit song keeps the grid)
    this.stage = new OrbitKickStage(sampleRate, options.processorOptions?.params || {}, options.processorOptions?.float === true);
    this.port.onmessage = ({ data }) => { if (data.params) this.stage.configure(data.params); };
  }

  process(inputs, outputs) {
    const out = outputs[0], input = inputs[0], n = out[0].length;
    // silence while nothing is connected
    const ins = input.length ? input : this.silence.of(n);
    this.stage.process(ins, out, 0, n);
    return true;
  }
}
registerProcessor('ample-orbitkick', OrbitKickProcessor);
