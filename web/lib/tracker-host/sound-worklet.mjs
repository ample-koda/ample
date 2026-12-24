// The audio side of the tracker in the browser: it only copies the pieces that sound-worker.js makes, up to nine stereo outputs (the mix and eight lanes).
// The pieces come over a port that the page hands over, straight from the worker, so a busy page is not heard.
import { PieceRing } from './ring.mjs';

const REPORT = 2048, GIVE_BACK = 2;

class TrackerSound extends AudioWorkletProcessor {
  #ring; #maker = null; #said = 0; #short = 0; #open = true;
  // what is sent again and again is made once: the audio thread makes no garbage while it plays
  #pair = new Array(GIVE_BACK).fill(null); #buffers; #back = { back: this.#pair, short: 0 };
  #numbers = new Float64Array(5); #report = { said: this.#numbers, levels: null };

  constructor(options) {
    super();
    const outputs = options.numberOfOutputs ?? 1;
    this.#ring = new PieceRing(outputs);
    this.#buffers = new Array(GIVE_BACK * outputs).fill(null);
    this.port.onmessage = ({ data }) => {
      if (data.close) this.#open = false;
      if (!data.port) return;
      this.#maker = data.port;
      this.#maker.onmessage = (e) => this.#take(e.data);
    };
  }

  #take(message) {
    if (message.flush) this.#ring.flush();
    if (message.cut !== undefined) this.#ring.cut(message.cut);
    if (message.sounds) this.#ring.push(message);
    if (message.close) this.#open = false;
  }

  process(inputs, outputs) {
    const ring = this.#ring;
    ring.pull(outputs, currentFrame);
    if (this.#maker) {
      if (ring.usedCount >= GIVE_BACK) this.#giveBack();
      if ((ring.usedCount > 0 && ring.waiting === 0) || ring.short !== this.#short) this.#giveRest();
    }
    if (ring.ended) { ring.ended = false; this.port.postMessage({ ended: ring.heard?.turn ?? 0 }); }
    this.#said += outputs[0][0].length;
    if (this.#said >= REPORT && ring.heard && !ring.idle) {
      this.#said = 0;
      const { heard } = ring, said = this.#numbers;   // the place in the music, the version of it, the frame of the context, how many frames this block has, and the number of the Play
      said[0] = heard.place < 0 ? -1 : heard.place + ring.into;
      said[1] = heard.version;
      said[2] = currentFrame;
      said[3] = outputs[0][0].length;
      said[4] = heard.turn ?? 0;
      this.#report.levels = heard.levels;
      this.port.postMessage(this.#report);
    }
    return this.#open;
  }

  #giveBack() {
    const pair = this.#pair, buffers = this.#buffers;
    this.#ring.takeSounds(pair);
    for (let i = 0, n = 0; i < pair.length; i++) for (let o = 0; o < pair[i].length; o++) buffers[n++] = pair[i][o].buffer;
    this.#maker.postMessage(this.#back, buffers);
  }

  // now and then: the last pieces of a stretch, or pieces that came too late
  #giveRest() {
    const back = this.#ring.takeUsed().map((piece) => piece.sounds);
    this.#maker.postMessage({ back, short: this.#ring.short - this.#short }, back.flat().map((sound) => sound.buffer));
    this.#short = this.#ring.short;
  }
}

registerProcessor('ample-tracker-sound', TrackerSound);
