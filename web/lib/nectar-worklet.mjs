// The AudioWorklet of the live measured reverb (room { model nectar }): the rooms of the offline render (nectar-stage.mjs, twin of the engine's ReverbNectar), a block of 128 samples
// at a time. The sound goes in and out on the 16-bit grid of the build. processorOptions { nectar, origin }; messages { nectar } turn the knobs (a changed knob makes the rooms again). @ample:nectar
import { setFloatAll } from './float-all.mjs';
import { NectarStage } from './nectar-stage.mjs';
import { Silence } from './worklet-channels.mjs';

class NectarProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.float = options?.processorOptions?.floatAll === true;   // ample 3: the cores leave their 16-bit steps out
    const { nectar, origin } = options.processorOptions;
    this.silence = new Silence();   // the channel and the lists of process() are made once: a block makes no garbage (#2744)
    this.stage = new NectarStage(sampleRate, nectar, origin || 0);
    this.port.onmessage = ({ data }) => {
      if (data.floatAll !== undefined) this.float = data.floatAll === true; if (data.nectar) this.stage.configure(data.nectar); };
  }

  process(inputs, outputs) {
    setFloatAll(this.float);
    const out = outputs[0], input = inputs[0], n = out[0].length;
    // silence while nothing is connected: the tail rings on
    const ins = input.length ? input : this.silence.of(n);
    this.stage.process(ins, out, 0, n);
    return true;
  }
}
registerProcessor('ample-nectar', NectarProcessor);
