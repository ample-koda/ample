// The twin of src/Ample.Tracker/Playing/Rests.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Fastmix.cpp and MixerLoops.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).

// What voices leave behind that ended away from silence: their last value, which loses 1/256 in every frame, so that the end is no click
// (nROfs and nLOfs, CSoundFile::MixChannel and EndChannelOfs of OpenMPT). They stand in the order in which they began, and at one frame in that of the
// voices, so the length of the pieces changes nothing.
export class Rests {
  // The most that sound at once; one more takes the place of the oldest.
  static most = 256;
  // What is left after each frame.
  static keep = 255.0 / 256;
  // Below this it is over.
  static least = 1.0 / 1048576;
  // How many there are.
  count = 0;
  // The first frame of each, its voice, its channel from 1 (0 is a note from outside, -1 one for the ear), its sound and its plugin slot.
  frame = new Float64Array(Rests.most);
  voice = new Int32Array(Rests.most);
  channel = new Int32Array(Rests.most);
  sound = new Int32Array(Rests.most);
  effect = new Int32Array(Rests.most);
  // The value now; 0 on both sides is one that is over.
  left = new Float64Array(Rests.most);
  right = new Float64Array(Rests.most);

  // Puts one in its place.
  add(frame, voice, channel, sound, effect, left, right) {
    if (this.count === Rests.most) {
      this.left[0] = 0;
      this.right[0] = 0;
      this.sweep();
    }

    let at = this.count++;
    for (; at > 0 && (this.frame[at - 1] > frame || (this.frame[at - 1] === frame && this.voice[at - 1] > voice)); at--) this.copy(at - 1, at);
    this.frame[at] = frame;
    this.voice[at] = voice;
    this.channel[at] = channel;
    this.sound[at] = sound;
    this.effect[at] = effect;
    this.left[at] = left;
    this.right[at] = right;
  }

  // Takes away those that are over.
  sweep() {
    let kept = 0;
    for (let i = 0; i < this.count; i++) {
      if (this.left[i] === 0 && this.right[i] === 0) continue;
      if (kept < i) this.copy(i, kept);
      kept++;
    }

    this.count = kept;
  }

  copy(from, to) {
    this.frame[to] = this.frame[from];
    this.voice[to] = this.voice[from];
    this.channel[to] = this.channel[from];
    this.sound[to] = this.sound[from];
    this.effect[to] = this.effect[from];
    this.left[to] = this.left[from];
    this.right[to] = this.right[from];
  }

  // Writes them, without those of notes for the ear.
  save(to) {
    let count = 0;
    for (let i = 0; i < this.count; i++) count += this.channel[i] >= 0 ? 1 : 0;
    to.put(count);
    for (let i = 0; i < this.count; i++) {
      if (this.channel[i] < 0) continue;
      to.put(this.frame[i]);
      to.put(this.voice[i]);
      to.put(this.channel[i]);
      to.put(this.sound[i]);
      to.put(this.effect[i]);
      to.putDouble(this.left[i]);
      to.putDouble(this.right[i]);
    }
  }

  // Reads them into a list that is empty.
  load(from, now, voices, channels) {
    let count = from.takeInt(0, Rests.most);
    for (let i = 0; i < count && from.good; i++) {
      this.frame[i] = from.take(0, now);
      this.voice[i] = from.takeInt(0, voices - 1);
      this.channel[i] = from.takeInt(0, channels);
      this.sound[i] = from.takeInt(0, 255);
      this.effect[i] = from.takeInt(0, 255);
      this.left[i] = from.takeDouble();
      this.right[i] = from.takeDouble();
      this.count = i + 1;
    }
  }
}
