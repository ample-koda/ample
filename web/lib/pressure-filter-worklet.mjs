// The one-pole low pass of the pressure on a pad (M25, LK5): `open` is the coefficient of live-expression.mjs (1 lets everything through). Two channels. The
// native Studio does the same per hit (LiveKit.Add). @ample:virtual-keyboard
class PressureFilterProcessor extends AudioWorkletProcessor {
  static get parameterDescriptors() { return [{ name: 'open', defaultValue: 1, minValue: 0, maxValue: 1, automationRate: 'k-rate' }]; }

  constructor() { super(); this.low = new Float64Array(2); }

  process(inputs, outputs, parameters) {
    const input = inputs[0], output = outputs[0], open = parameters.open[0], low = this.low;
    for (let c = 0; c < output.length; c++) {
      const from = input[c] ?? input[0], to = output[c];
      if (!from) { to.fill(0); low[c] = 0; continue; }
      for (let i = 0; i < to.length; i++) { low[c] += (from[i] - low[c]) * open; to[i] = low[c]; }
    }
    return true;
  }
}
registerProcessor('ample-pressure-filter', PressureFilterProcessor);
