// The twin of src/Ample.Tracker/Formats/VorbisSample.cs: the same names, the same order of work, the same bits.

// A sample that a decoder unpacked.
export class VorbisSample {
  // The values, the channels next to each other.
  data = null;
  // One or two.
  channels = 0;

  // Makes it.
  constructor(data, channels) {
    this.data = data;
    this.channels = channels;
  }
}
