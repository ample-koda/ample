// The twin of src/Ample.Tracker/Formats/S3mPan.cs: the same names, the same order of work, the same bits.

// The 16 places of an S3M, and the one that a channel has without a place of its own.

// The pan of a channel by its type.
export function s3mPanDefault(type, stereo) {
  let kind = type & 127;
  return !stereo || kind >= 16 ? 128 : kind >= 8 ? 204 : 51;
}

// The pan of one of the 16 places.
export function s3mPanPlace(n) { return Math.trunc((n * 256 + 8) / 15); }

// The place next to a pan.
export function s3mPanNumber(pan) { return Math.trunc((Math.min(256, Math.max(0, pan)) * 15 + 128) / 256); }

// The pan that a file can say and that is nearest.
export function s3mPanNearest(pan, type, stereo) {
  let own = s3mPanDefault(type, stereo), place = s3mPanPlace(s3mPanNumber(pan));
  return Math.abs(own - pan) <= Math.abs(place - pan) ? own : place;
}
