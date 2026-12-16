// Channel lists for an AudioWorklet's process() made once, so a block makes no garbage (#2744): input.slice(0, n), [input[0]] and
// [new Float32Array(n)] made new arrays on every block, and a young-generation collection on the audio thread is a click.

/** The first `count` channels of a list in an array of its own that is used again on the next block (one ChannelList per place it is passed). */
export class ChannelList {
  constructor() { this.byCount = [[], [null], [null, null]]; }
  of(list, count) {
    if (count > 2) return list.slice(0, count);   // a node made with more channels than 2 (none is): a copy, as before
    const held = this.byCount[count];
    for (let c = 0; c < count; c++) held[c] = list[c];
    return held;
  }
}

/** One silent channel (as a list of one) of at least n frames, for an input that nothing is connected to. */
export class Silence {
  constructor() { this.channel = new Float32Array(128); this.list = [this.channel]; }
  of(n) {
    if (this.channel.length < n) { this.channel = new Float32Array(n); this.list = [this.channel]; }
    return this.list;
  }
}
