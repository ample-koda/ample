// The twin of src/Ample.Tracker/Playing/OuterClock.cs: the same whole numbers, so the same frames.

// The tempo of the song around a module when it changes later. The engine counts its ticks at one tempo (TickClock), and this says at which frame each of them is played.
export class OuterClock {
  // The longest stretch between two points, in frames: products stay below 2^53.
  static longest = 2 ** 26;

  // The frames of the steady clock up to the next tick; part of the state only when there is a map.
  steady = 0;

  constructor(points) { this.points = points ?? []; }

  // Whether there is a map at all.
  get runs() { return this.points.length > 0; }

  // Whether points can be a map; no points are no map.
  static isPossible(points) {
    if (!points || points.length === 0) return true;
    if (points.length < 2 || points[0].steady > 0) return false;
    for (let i = 1; i < points.length; i++) {
      const steady = points[i].steady - points[i - 1].steady, frames = points[i].frame - points[i - 1].frame;
      if (steady < 1 || frames < 1 || steady > OuterClock.longest || frames > OuterClock.longest) return false;
    }
    return true;
  }

  // The frames of a tick that has so many at one tempo and starts at a frame.
  next(frames, frame) {
    if (!this.runs) return frames;
    this.steady += frames;
    return Math.min(2 ** 30, Math.max(1, this.at(this.steady) - frame));
  }

  // How much faster than at the start the song is at a frame.
  ratioAt(frame) {
    if (!this.runs) return 1;
    let low = 0, high = this.points.length - 2;
    while (low < high) {
      const middle = Math.trunc((low + high + 1) / 2);
      if (this.points[middle].frame <= frame) low = middle;
      else high = middle - 1;
    }
    const a = this.points[low], b = this.points[low + 1];
    return (b.steady - a.steady) / (b.frame - a.frame);
  }

  // The frame where a frame of the steady clock is played.
  at(steady) {
    let low = 0, high = this.points.length - 2;
    while (low < high) {
      const middle = Math.trunc((low + high + 1) / 2);
      if (this.points[middle].steady <= steady) low = middle;
      else high = middle - 1;
    }
    const a = this.points[low], b = this.points[low + 1], wide = b.steady - a.steady, frames = b.frame - a.frame;
    const past = steady - a.steady, whole = Math.trunc(past / wide);
    return a.frame + whole * frames + Math.trunc((past - whole * wide) * frames / wide);
  }
}
