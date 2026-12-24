// The twin of src/Ample.Tracker/Playing/VoiceReader.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Fastmix.cpp, IntMixer.h and Resampler.h (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { Quirk } from '../model/quirk.mjs';
import { Kernel } from './kernel.mjs';
import { G, V, W } from './layout.g.mjs';

// Moves a voice through its sample and reads it. Places are whole numbers of 1/2^32 frame, so the length of a block changes nothing, and a
// voice that only moves ends up exactly where one that sounds does.
export class VoiceReader {
  // The longest block.
  static mostFrames = 512;
  static one = 4294967296.0;
  // What was read: the left side, or both when the sample is mono.
  left = new Float64Array(VoiceReader.mostFrames);
  // The right side of a stereo sample.
  right = new Float64Array(VoiceReader.mostFrames);
  engine = null;
  score = null;
  vi = null;
  vd = null;
  near = new Int32Array(8);
  imprecise = false;
  old = false;
  edge = 0;
  // the lowest frame of the run that was made last

  // what the chip of the Amiga looks at: the place of this frame, and the step to the next in 1/2^32
  lookCopy = Int16Array.of();
  lookSample = null;
  lookVoice = 0;
  lookPlace = 0;
  lookPart = 0;
  lookStep = 0;

  constructor(engine) {
    this.engine = engine;
    this.score = engine.score;
    this.vi = engine.vi;
    this.vd = engine.vd;
    this.imprecise = this.score.quirks.bits[Quirk.ItPingpongMode] !== 0;
    this.old = this.score.quirks.bits[Quirk.ImprecisePingPongLoops] !== 0;
    this.lookSample = this.score.samples[0];
  }

  // Moves a voice without sound.
  skip(c, frames) { return this.run(c, frames, false); }

  // Reads the next frames of a voice into Left and Right, with silence after its end.
  read(c, frames) { return this.run(c, frames, true); }

  run(c, frames, sounds) {
    let v = c * V.Size, w = c * W.Size, done = 0;
    let still = this.vi[v + V.Inc] === 0 && this.vd[w + W.IncFrac] === 0;
    // no song brings a voice that goes on, or one that stands, outside its sample; a saved state that somebody changed can
    if (this.vi[v + V.Pos] < 0 && (still || this.vi[v + V.Backward] === 0)) this.vi[v + V.Pos] = 0;
    if (still && this.vi[v + V.Pos] >= this.vi[v + V.Length]) this.vi[v + V.Pos] = Math.max(0, this.vi[v + V.Length] - 1);
    while (done < frames && this.vi[v + V.Length] !== 0) {
      let left = frames - done, run = still ? left : this.framesToEdge(v, w, left);
      if (run > 0) {
        if (sounds) this.readRun(v, w, done, run);
        this.move(v, w, run);
        done += run;
      }

      // the end of a loop or a sample is met by the frame after it: until then the voice stands past it (GetSampleCount, Fastmix.cpp of OpenMPT)
      if (run > 0 && !still) this.atEnd(v);
      else if (!still) this.turn(v, w);
    }

    for (let i = done; sounds && i < frames; i++) {
      this.left[i] = 0;
      this.right[i] = 0;
    }

    return done;
  }

  // The lowest frame that the voice reaches when it goes back; one that starts before its loop turns at once (GetSampleCount, Fastmix.cpp 111-137 of
  // OpenMPT).
  lowEdge(v) { return this.vi[v + V.Loop] !== 0 ? this.vi[v + V.LoopStart] : 0; }

  // How many frames are read before the voice leaves its loop or its sample, at most a number.
  framesToEdge(v, w, most) {
    let position = this.vi[v + V.Pos], whole = this.vi[v + V.Inc];
    let part = this.vd[w + W.Frac], step = this.vd[w + W.IncFrac], size = whole + step / VoiceReader.one;
    let back = this.vi[v + V.Backward] !== 0;
    let low = this.lowEdge(v), high = this.vi[v + V.Length];
    this.edge = low;
    if (back ? position < low : position >= high) return 0;
    let way = back ? position - low + part / VoiceReader.one : high - position - part / VoiceReader.one;
    let run = (Math.max(0, Math.min(most, Math.floor(way / size) - 1)) | 0);
    while (run < most) {
      let inside = false;
      if (back) {
        inside = position - whole * run + Math.floor((part - step * run) / VoiceReader.one) >= low;
      } else {
        inside = position + whole * run + Math.floor((part + step * run) / VoiceReader.one) < high;
      }
      if (!inside) break;
      run++;
    }

    return run;
  }

  move(v, w, run) {
    let part = this.vd[w + W.Frac], way = this.vd[w + W.IncFrac] * run, whole = this.vi[v + V.Inc] * run;
    if (this.vi[v + V.Backward] !== 0) {
      way = -way;
      whole = -whole;
    }

    let sum = part + way, carry = Math.floor(sum / VoiceReader.one);
    this.vd[w + W.Frac] = sum - carry * VoiceReader.one;
    this.vi[v + V.Pos] = (Math.min(1073741823.0, Math.max(-1073741824.0, this.vi[v + V.Pos] + whole + carry)) | 0);
  }

  // What ProTracker does as soon as the last frame has sounded: the sample that waits takes over, and a loop from frame 0 starts anew at its first
  // frame, as a sample does (Fastmix.cpp 512-552 of OpenMPT).
  atEnd(v) {
    if (this.vi[v + V.Backward] !== 0 || this.vi[v + V.Pos] < this.vi[v + V.Length]) return;
    if (this.vi[v + V.Swap] !== 0) {
      this.swap(v);
      return;
    }

    if (this.score.quirks.bits[Quirk.ModOneShotLoops] === 0 || this.vi[v + V.Loop] === 0 || this.vi[v + V.LoopStart] !== 0) return;
    let end = this.score.samples[this.vi[v + V.Sample]].loopEnd;
    this.vi[v + V.LoopEnd] = end;
    this.vi[v + V.Length] = end;
    this.vi[v + V.Pos] = 0;
    this.vi[v + V.Wrapped] = 0;
  }

  // What happens at the end of a loop or a sample.
  turn(v, w) {
    let position = this.vi[v + V.Pos], start = this.vi[v + V.LoopStart], end = this.vi[v + V.Length];
    let loops = this.vi[v + V.Loop] !== 0;
    if (this.vi[v + V.Backward] === 0) {
      if (position < end) return;
      if (!loops) {
        this.finish(v);
        return;
      }

      if (this.vi[v + V.PingPong] !== 0 && this.old) this.oldMirror(v, w, end, start);
      else if (this.vi[v + V.PingPong] !== 0) {
        this.mirror(v, w, 2.0 * end - position - (this.imprecise ? 1 : 0) - (this.vd[w + W.Frac] === 0 ? 0 : 1), 1);
      }
      else {
        let real = this.score.samples[this.vi[v + V.Sample]].loopEnd, over = position - end;
        if (this.vi[v + V.Held] === 0 && real > 0 && real < end) {
          // the whole sample has sounded once; from now on only its loop
          end = real;
          this.vi[v + V.LoopEnd] = real;
          this.vi[v + V.Length] = real;
        }

        // a step longer than the loop ends the voice: the mixer goes back once (GetSampleCount, Fastmix.cpp 176-212 of OpenMPT)
        if (over >= end - start) {
          this.finish(v);
          return;
        }

        this.vi[v + V.Pos] = start + over;
      }

      this.vi[v + V.Wrapped] = 1;
      return;
    }

    if (position >= this.edge) return;
    if (!loops) {
      this.finish(v);
      return;
    }

    this.vi[v + V.Wrapped] = 1;
    let part = this.vd[w + W.Frac];
    if (this.vi[v + V.PingPong] !== 0 && this.old) this.oldMirror(v, w, end, start);
    else if (this.vi[v + V.PingPong] !== 0) this.mirror(v, w, 2.0 * start - position - (part === 0 ? 0 : 1), 0);
    else {
      // back at the end, whatever the step was: only the part of a frame is turned, and that is lost when the step was too long
      let ahead = 2 * start - position - (part === 0 ? 0 : 1);
      this.vd[w + W.Frac] = part === 0 || ahead >= Math.trunc((start + end) / 2) ? 0 : VoiceReader.one - part;
      this.vi[v + V.Pos] = end - 1;
    }
  }

  // The turn of ModPlug: one frame less exact, and a step that is longer than the loop starts at its edge.
  oldMirror(v, w, end, start) {
    let part = this.vd[w + W.Frac];
    let position = this.vi[v + V.Pos];
    this.vd[w + W.Frac] = part === 0 ? 0 : VoiceReader.one - part;
    if (this.vi[v + V.Backward] === 0) {
      let back = 2 * end - position;
      this.vi[v + V.Backward] = 1;
      this.vi[v + V.Pos] = back <= start || back >= end ? end - 1 : back;
      return;
    }

    let ahead = 2 * start - position - (part === 0 ? 0 : 1);
    this.vi[v + V.Backward] = 0;
    this.vi[v + V.Pos] = ahead < start || ahead >= Math.trunc((start + end) / 2) ? start : ahead;
  }

  // Turns round at an edge: the place on the other side of it, and the part of a frame turned as well. A step that is too long for the loop
  // goes to its start (GetSampleCount, Fastmix.cpp 109-172 of OpenMPT).
  mirror(v, w, wanted, back) {
    let place = wanted;
    let start = this.vi[v + V.LoopStart], end = this.vi[v + V.LoopEnd];
    let part = this.vd[w + W.Frac];
    if (part !== 0) this.vd[w + W.Frac] = VoiceReader.one - part;
    this.vi[v + V.Backward] = back;

    // back from the edge itself the voice stands just past the loop, where the readers find its last frame once more
    if (place < start || place >= (back !== 0 ? end + 1 : Math.max(start + 1, Math.trunc((start + end) / 2)))) {
      place = start;
      this.vd[w + W.Frac] = 0;
    }

    this.vi[v + V.Pos] = (place | 0);
  }

  finish(v) {
    this.vi[v + V.Length] = 0;
    this.vi[v + V.Pos] = 0;
    this.vd[Math.trunc(v / V.Size) * W.Size + W.Frac] = 0;
    this.vi[v + V.Backward] = 0;
    this.vi[v + V.Sounding] = 0;
  }

  // The sample that waited for the end of the loop takes over (ProTracker).
  swap(v) {
    let next = this.vi[v + V.Swap];
    this.vi[v + V.Swap] = 0;
    let sound = this.score.samples[next];
    this.vi[v + V.Sample] = next;
    if (!sound.hasSound || (sound.loopEnd === 0 && this.score.quirks.bits[Quirk.ModOneShotLoops] !== 0)) {
      this.finish(v);
      return;
    }

    this.engine.takeSample(v, sound);
    this.vi[v + V.Pos] = sound.loopStart;
    if (sound.loopEnd === 0) {
      // without a loop it plays once, from its start
      this.vi[v + V.Wrapped] = 0;
      return;
    }

    this.vi[v + V.Length] = sound.loopEnd;
    this.vi[v + V.LoopEnd] = sound.loopEnd;
    this.vi[v + V.Wrapped] = 1;
  }

  // The frame that the ear hears a number of frames away. Before its start and after its end a sample stays at its first and its last value, so that
  // the readers make no click there (PrecomputeLoopsImpl, ModSample.cpp 431-440 of OpenMPT).
  neighbour(v, at) {
    let start = this.vi[v + V.LoopStart], end = this.vi[v + V.Length], place = at;
    if (this.vi[v + V.Loop] === 0) return Math.min(end - 1, Math.max(0, place));
    let length = end - start;
    if (place >= end) {
      let over = place - end;
      if (this.vi[v + V.PingPong] === 0) return start + over % length;
      over = (over + (this.imprecise ? 1 : 0)) % (2 * length);
      return over < length ? end - 1 - over : start + over - length;
    }

    if (place >= start || this.vi[v + V.Wrapped] === 0) return Math.max(0, place);
    let under = start - 1 - place;
    if (this.vi[v + V.PingPong] === 0) return end - 1 - under % length;
    under %= 2 * length;
    return under < length ? start + under : end - 1 - (under - length);
  }

  readRun(v, w, first, run) {
    let number = this.vi[v + V.Sample], kernel = this.vi[v + V.Kernel];
    let sample = this.score.samples[number];
    let copy = this.engine.turned.copies[number];
    let data = copy.length > 0 ? copy : sample.data;
    if (data.length === 0) {
      for (let i = first; i < first + run; i++) {
        this.left[i] = 0;
        this.right[i] = 0;
      }

      return;
    }

    let scale = sample.scale;
    if (kernel === 5 && this.engine.paula !== null) {
      this.lookCopy = copy;
      this.lookSample = sample;
      this.lookVoice = v;
      this.lookPlace = this.vi[v + V.Pos];
      this.lookPart = this.vd[w + W.Frac];
      this.lookStep = this.vi[v + V.Inc] * VoiceReader.one + this.vd[w + W.IncFrac];
      this.engine.paula.read(this, Math.trunc(v / V.Size), first, run, this.engine.gi[G.Light] !== 0, scale);
      for (let i = first; sample.stereo && i < first + run; i++) this.right[i] = this.left[i];
      return;
    }

    if (kernel === 1) this.readLinear(v, w, first, run, data, sample.stereo, scale);
    else if (kernel === 2) this.readCubic(v, w, first, run, data, sample.stereo, scale);
    else if (kernel >= 3 && kernel !== 5) this.readSinc(v, w, first, run, data, sample.stereo, scale, kernel);
    else this.readNearest(v, w, first, run, data, sample.stereo, scale);
  }

  // The value of the sample at one of the looks of the chip inside a frame.
  look(look, looks) {
    let way = Math.floor(this.lookStep / looks) * look, sum = this.lookPart + (this.vi[this.lookVoice + V.Backward] !== 0 ? -way : way),
      over = Math.floor(sum / VoiceReader.one);
    let place = this.lookPlace + (over | 0);
    if (place < 0 || place >= this.vi[this.lookVoice + V.Length] || over < 0) place = this.neighbour(this.lookVoice, place);
    if (place < 0) return 0;
    let data = this.lookCopy.length > 0 ? this.lookCopy : this.lookSample.data;
    return this.lookSample.stereo ? Math.trunc((VoiceReader.value(data, place * 2) + VoiceReader.value(data,
      place * 2 + 1)) / 2) : VoiceReader.value(data, place);
  }

  // The next frame for the chip.
  stepOn() {
    let sum = this.lookPart + (this.vi[this.lookVoice + V.Backward] !== 0 ? -this.lookStep : this.lookStep),
      over = Math.floor(sum / VoiceReader.one);
    this.lookPart = sum - over * VoiceReader.one;
    this.lookPlace += (over | 0);
  }

  readNearest(v, w, first, run, data, stereo, scale) {
    let position = this.vi[v + V.Pos], way = this.vi[v + V.Backward] !== 0 ? -1 : 1, whole = this.vi[v + V.Inc] * way;
    let part = this.vd[w + W.Frac], step = this.vd[w + W.IncFrac] * way, high = this.vi[v + V.Length] - 1;
    for (let i = first; i < first + run; i++) {
      // the frame that is nearest, not the one before (NoInterpolation, MixerInterface.h 48-51 of OpenMPT)
      let at = part < VoiceReader.one / 2 ? position : position + 1;
      if (at > high) at = this.neighbour(v, at);
      if (stereo) {
        this.left[i] = data[at * 2] * scale;
        this.right[i] = data[at * 2 + 1] * scale;
      } else this.left[i] = data[at] * scale;

      position += whole;
      part += step;
      if (part >= VoiceReader.one) {
        part -= VoiceReader.one;
        position++;
      } else if (part < 0) {
        part += VoiceReader.one;
        position--;
      }
    }
  }

  static value(data, index) { return index < 0 || index >= data.length ? 0 : data[index]; }

  readLinear(v, w, first, run, data, stereo, scale) {
    let position = this.vi[v + V.Pos], way = this.vi[v + V.Backward] !== 0 ? -1 : 1, whole = this.vi[v + V.Inc] * way,
      high = this.vi[v + V.Length] - 1;
    let part = this.vd[w + W.Frac], step = this.vd[w + W.IncFrac] * way;
    for (let i = first; i < first + run; i++) {
      let here = position <= high ? position : this.neighbour(v, position), next = position < high ? position + 1 : this.neighbour(v, position + 1);
      let t = part / VoiceReader.one;
      if (stereo) {
        let a = data[here * 2], b = next < 0 ? 0 : data[next * 2], c = data[here * 2 + 1], d = next < 0 ? 0 : data[next * 2 + 1];
        this.left[i] = (a + (b - a) * t) * scale;
        this.right[i] = (c + (d - c) * t) * scale;
      } else {
        let a = data[here], b = next < 0 ? 0 : data[next];
        this.left[i] = (a + (b - a) * t) * scale;
      }

      position += whole;
      part += step;
      if (part >= VoiceReader.one) {
        part -= VoiceReader.one;
        position++;
      } else if (part < 0) {
        part += VoiceReader.one;
        position--;
      }
    }
  }

  readCubic(v, w, first, run, data, stereo, scale) {
    let position = this.vi[v + V.Pos], way = this.vi[v + V.Backward] !== 0 ? -1 : 1, whole = this.vi[v + V.Inc] * way,
      high = this.vi[v + V.Length] - 2;
    let part = this.vd[w + W.Frac], step = this.vd[w + W.IncFrac] * way;
    let weights = Kernel.Cubic;
    let low = this.lowSafe(v, 1);
    for (let i = first; i < first + run; i++) {
      let k = ((part / 16777216.0) | 0) * 4, n0 = position - 1, n1 = position, n2 = position + 1, n3 = position + 2;
      if (position < low || position >= high) {
        n0 = this.neighbour(v, n0);
        if (position > high + 1) n1 = this.neighbour(v, n1);
        n2 = this.neighbour(v, n2);
        n3 = this.neighbour(v, n3);
      }

      if (stereo) {
        this.left[i] = (VoiceReader.value(data, n0 * 2) * weights[k] + data[n1 * 2] * weights[k + 1] + VoiceReader.value(data,
          n2 * 2) * weights[k + 2] + VoiceReader.value(data, n3 * 2) * weights[k + 3]) * scale;
        this.right[i] = ((n0 < 0 ? 0 : VoiceReader.value(data,
          n0 * 2 + 1)) * weights[k] + data[n1 * 2 + 1] * weights[k + 1] + (n2 < 0 ? 0 : VoiceReader.value(data,
          n2 * 2 + 1)) * weights[k + 2] + (n3 < 0 ? 0 : VoiceReader.value(data, n3 * 2 + 1)) * weights[k + 3]) * scale;
      } else {
        this.left[i] = (VoiceReader.value(data, n0) * weights[k] + data[n1] * weights[k + 1] + VoiceReader.value(data,
          n2) * weights[k + 2] + VoiceReader.value(data, n3) * weights[k + 3]) * scale;
      }

      position += whole;
      part += step;
      if (part >= VoiceReader.one) {
        part -= VoiceReader.one;
        position++;
      } else if (part < 0) {
        part += VoiceReader.one;
        position--;
      }
    }
  }

  // The first frame whose neighbours to the left are simply the frames before it.
  lowSafe(v, taps) { return (this.vi[v + V.Wrapped] !== 0 ? this.vi[v + V.LoopStart] : 0) + taps; }

  readSinc(v, w, first, run, data, stereo, scale, kernel) {
    let position = this.vi[v + V.Pos], way = this.vi[v + V.Backward] !== 0 ? -1 : 1, whole = this.vi[v + V.Inc] * way,
      high = this.vi[v + V.Length] - 4;
    let part = this.vd[w + W.Frac], step = this.vd[w + W.IncFrac] * way,
      size = this.vi[v + V.Inc] + this.vd[w + W.IncFrac] / VoiceReader.one;
    let weights = kernel === 3 || size <= 1.1875 ? Kernel.Sinc : size > 1.5 ? Kernel.SincDownMore : Kernel.SincDown;
    let low = this.lowSafe(v, 3);
    for (let i = first; i < first + run; i++) {
      let k = ((part / 1048576.0) | 0) * 8;
      if (position >= low && position < high) {
        if (stereo) {
          let p = position * 2;
          this.left[i] = (data[p - 6] * weights[k] + data[p - 4] * weights[k
            + 1] + data[p - 2] * weights[k + 2] + data[p] * weights[k
            + 3] + data[p + 2] * weights[k + 4] + data[p + 4] * weights[k
            + 5] + data[p + 6] * weights[k + 6] + data[p + 8] * weights[k + 7]) * scale;
          this.right[i] = (data[p - 5] * weights[k] + data[p - 3] * weights[k
            + 1] + data[p - 1] * weights[k + 2] + data[p + 1] * weights[k
            + 3] + data[p + 3] * weights[k + 4] + data[p + 5] * weights[k
            + 5] + data[p + 7] * weights[k + 6] + data[p + 9] * weights[k + 7]) * scale;
        } else {
          let p = position;
          this.left[i] = (data[p - 3] * weights[k] + data[p - 2] * weights[k
            + 1] + data[p - 1] * weights[k + 2] + data[p] * weights[k
            + 3] + data[p + 1] * weights[k + 4] + data[p + 2] * weights[k
            + 5] + data[p + 3] * weights[k + 6] + data[p + 4] * weights[k + 7]) * scale;
        }
      } else {
        let one = 0, two = 0;
        for (let tap = 0; tap < 8; tap++) this.near[tap] = this.neighbour(v, position - 3 + tap);
        for (let tap = 0; tap < 8; tap++) {
          let at = this.near[tap];
          if (at < 0) continue;
          if (stereo) {
            one += data[at * 2] * weights[k + tap];
            two += data[at * 2 + 1] * weights[k + tap];
          } else one += data[at] * weights[k + tap];
        }

        this.left[i] = one * scale;
        this.right[i] = two * scale;
      }

      position += whole;
      part += step;
      if (part >= VoiceReader.one) {
        part -= VoiceReader.one;
        position++;
      } else if (part < 0) {
        part += VoiceReader.one;
        position--;
      }
    }
  }
}
