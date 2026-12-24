// The garbage gate of the live AudioWorklets (#2744), shared by the worklet-gates-*.test.mjs files: the AudioWorklet globals are stood in for, a processor is
// made as the page makes it, its process() runs block by block on a fixed input (a tone with a little noise, a voice for a key, a slow sweep for an lfo
// input), and heapGrowth (heap-growth.mjs) measures a quiet second once it is warm. Each test file imports this once: the globals belong to its own process.
import { heapGrowth } from './heap-growth.mjs';

export const RATE = 44100, BLOCK = 128, BOUND = 4096;
// up to this many seconds are measured until one is quiet: V8 compiles a hot path on a thread of its own, and on a loaded machine that comes late (a
// second of a block costs some 20 ms here, so a path that is still made in boxes after 40 seconds is garbage, not a slow compiler)
export const WINDOWS = 40;
const made = new Map();
globalThis.sampleRate = RATE;
globalThis.currentFrame = 0;
globalThis.currentTime = 0;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = { onmessage: null, postMessage() {} }; } };
globalThis.registerProcessor = (name, cls) => { made.set(name, cls); };

/** The class a worklet file registers under `name` (the file is loaded once). */
export async function processorOf(file, name) {
  if (!made.has(name)) await import(new URL(`../${file}`, import.meta.url).href);
  const P = made.get(name);
  if (!P) throw new Error(`${file} registered no processor ${name}`);
  return P;
}

// one second of the inputs: a tone (110 Hz and 1234 Hz with a little noise), a voice for a key input (220 Hz, moved at 3 Hz), an lfo (0.5 Hz)
const tone = new Float32Array(RATE), voice = new Float32Array(RATE), lfo = new Float32Array(RATE);
let seed = 1;
for (let i = 0; i < RATE; i++) {
  seed = (Math.imul(seed, 1103515245) + 12345) >>> 0;
  tone[i] = 0.4 * Math.sin(2 * Math.PI * 110 * i / RATE) + 0.2 * Math.sin(2 * Math.PI * 1234 * i / RATE) + 0.05 * ((seed / 4294967296) - 0.5);
  voice[i] = 0.5 * Math.sin(2 * Math.PI * 220 * i / RATE) * (1 + Math.sin(2 * Math.PI * 3 * i / RATE));
  lfo[i] = Math.sin(2 * Math.PI * 0.5 * i / RATE);
}
// the blocks of each input as views made once: a block is copied in with TypedArray set, which reads no sample into a number. The loop of
// the gate is shared by every processor a test file plays, so it deoptimizes when it meets a new one, and a loop that copied sample by
// sample then boxed every sample until V8 compiled it again: the ensemble went red beside the other effects with 2818304 bytes a second,
// 64 a sample of 44032, which is that copy run in the interpreter (#2744)
const blocksOf = (samples) => Array.from({ length: Math.floor(RATE / BLOCK) }, (_, b) => samples.subarray(b * BLOCK, (b + 1) * BLOCK));
const TONE = blocksOf(tone), VOICE = blocksOf(voice), LFO = blocksOf(lfo);

/**
 * Plays a processor for the gate. kind: 'instrument' (no input), 'effect' (the tone in), 'unconnected' (an effect whose input has no channels, as Web Audio
 * hands an input that nothing feeds); key: a second input with the voice; lfo: a second input of one channel with the sweep.
 * parameters: the AudioParams of the processor, { name: Float32Array }, as Web Audio hands them; without them none.
 * Returns { heard, grown, collections }: heard counts the samples of the left output that are not 0 in the first second.
 */
export async function gate(processor, { kind = 'effect', key = false, lfo: sweep = false, warm = 2, windows = WINDOWS, parameters } = {}) {
  const input = kind === 'effect' ? [new Float32Array(BLOCK), new Float32Array(BLOCK)] : [];
  const inputs = kind === 'instrument' ? [] : [input];
  if (key) inputs.push([new Float32Array(BLOCK), new Float32Array(BLOCK)]);
  else if (sweep) inputs.push([new Float32Array(BLOCK)]);
  const outputs = [[new Float32Array(BLOCK), new Float32Array(BLOCK)]];
  // [counting, heard, the frame]; the clock is set from a typed array: `currentFrame += ...` on the global object made garbage of its own,
  // which an AudioWorklet does not (the audio thread moves its clocks); currentTime stays where it is, as the notes are all on
  const counted = new Int32Array(3);
  counted[2] = globalThis.currentFrame;
  const second = () => {
    for (let at = 0, b = 0; at + BLOCK <= RATE; at += BLOCK, b++) {
      if (kind === 'effect') { input[0].set(TONE[b]); input[1].set(TONE[b]); }
      if (key) { inputs[1][0].set(VOICE[b]); inputs[1][1].set(VOICE[b]); }
      else if (sweep) inputs[1][0].set(LFO[b]);
      processor.process(inputs, outputs, parameters);
      if (counted[0] === 1) for (let i = 0; i < BLOCK; i++) if (outputs[0][0][i] !== 0) counted[1]++;
      counted[2] += BLOCK;
      globalThis.currentFrame = counted[2];
    }
  };
  counted[0] = 1;
  second();
  counted[0] = 0;
  const { grown, collections } = await heapGrowth(second, warm, 1, BOUND, windows);
  return { heard: counted[1], grown, collections };
}
