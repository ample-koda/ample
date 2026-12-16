// The AudioWorklet of the live StereoEnsemble (a chorus with voices { model stereo-ensemble }): the core of the offline render
// (stereo-ensemble-core.mjs, the engine's StereoEnsembleCore sample for sample), 128 samples at a time on the 16-bit grid of the build.
// processorOptions { ensemble: { depth, level } }; messages { ensemble } turn the knobs and keep the lines. @ample:chorus
import { setFloatAll } from './float-all.mjs';
import { StereoEnsembleStage } from './stereo-ensemble-core.mjs';
import { Silence } from './worklet-channels.mjs';

class EnsembleProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.float = options?.processorOptions?.floatAll === true;   // ample 3: the cores leave their 16-bit steps out
    this.silence = new Silence();   // the channel and the lists of process() are made once: a block makes no garbage (#2744)
    this.stage = new StereoEnsembleStage(sampleRate, options.processorOptions?.ensemble || {});
    this.port.onmessage = ({ data }) => {
      if (data.floatAll !== undefined) this.float = data.floatAll === true; if (data.ensemble) this.stage.configure(data.ensemble); };
  }

  process(inputs, outputs) {
    setFloatAll(this.float);
    const out = outputs[0], input = inputs[0], n = out[0].length;
    this.stage.process(input.length ? input : this.silence.of(n), out, 0, n);
    return true;
  }
}
registerProcessor('ample-ensemble', EnsembleProcessor);
