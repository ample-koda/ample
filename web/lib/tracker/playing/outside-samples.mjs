// The twin of src/Ample.Tracker/Contract/TrackerOutsideSamples.cs: the same names, the same order of work, the same bits.
import { sampleCodingFit } from '../formats/sample-coding.mjs';
import { hashingOfSamples } from '../model/hashing.mjs';
import { modelLimitsOver } from '../model/limits.mjs';
import { SampleEncoding } from '../model/sample.mjs';
import { trackerSampleBytesOf } from '../text/options.mjs';
import { wavFileRead } from '../text/wav-file.mjs';

// Puts the sample files that lie outside a module into it. A file that many samples name is read once and its sound is shared; all samples of the
// module together, each counted for itself as a reader counts them, stay under the limit.
export class TrackerOutsideSamples {
  #sounds = new Map(); #limits; #bytes = 0;

  constructor(module, limits) {
    this.module = module;
    this.#limits = limits;
    for (const s of module.samples) this.#bytes += s.data.length * 2;
  }

  // The same name is the same sound: its bytes are looked at once. Throws when there is no such sample, the file cannot be read, or the samples
  // together pass the limit.
  put(sample, name, file) {
    if (sample < 1 || sample > this.module.samples.length) throw new RangeError(`There is no sample ${sample}.`);
    let old = this.module.samples[sample - 1], known = this.#sounds.get(name);
    if (known === undefined) {
      let wav = wavFileRead(trackerSampleBytesOf(file).wav.slice());
      known = { wav, error: wav.error.length > 0 ? `The file cannot be used: ${wav.error}.` : '', cuts: new Map() };
      this.#sounds.set(name, known);
    }

    if (known.error.length > 0) throw new RangeError(known.error);
    let wav = known.wav, frames = Math.trunc(wav.data.length / wav.channels);
    if (old.frames > 0 && old.frames < frames) frames = old.frames;
    let after = this.#bytes - old.data.length * 2 + frames * wav.channels * 2;
    let much = modelLimitsOver(0, 0, 0, 0, 0, 0, after, this.#limits);
    if (much !== null) {
      // what did not fit is let go of, and is not read again for the next sample that names it
      known.wav = null;
      known.error = much;
      throw new RangeError(much);
    }

    let cut = known.cuts.get(frames);
    if (cut === undefined) {
      let count = frames * wav.channels, data = count === wav.data.length ? wav.data : wav.data.subarray(0, count).slice();
      cut = { data, sha256: hashingOfSamples(data) };
      known.cuts.set(frames, cut);
    }

    this.#bytes = after;
    let made = ({ ...old, encoding: wav.wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8, channels: wav.channels, frames, data: cut.data,
      sha256: cut.sha256, missing: false, loop: inside(old.loop, frames), sustain: inside(old.sustain, frames) });
    this.module = { ...this.module, samples: this.module.samples.with(sample - 1, made) };
  }
}

function inside(loop, frames) {
  if (loop === null) return null;
  return sampleCodingFit(loop.start, loop.end, frames, loop.kind);
}
