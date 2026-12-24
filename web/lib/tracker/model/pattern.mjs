// The twin of src/Ample.Tracker/Model/TrackerPattern.cs: the same names, the same order of work, the same bits.

// A grid of cells, row by row.
export function trackerPattern(rows, channels, cells, init = {}) {
  return {
    rows, channels, cells,
    // The name.
    name: '',
    // 0xRRGGBB, or null.
    color: null,
    // Rows of a beat; 0 is the song's.
    rowsPerBeat: 0,
    // Rows of a measure; 0 is the song's.
    rowsPerMeasure: 0,
    // The weight of each row of a beat (2^24 is one); empty is the song's.
    swing: [],
    // False: the file has no such pattern and it plays as empty rows.
    exists: true,
    ...init,
  };
}

// A list of patterns to play. Tempo is in 1/10000 beats per minute; Restart is an order, or -1.
export function trackerSequence(name, orders, restart, tempo, speed) {
  return { name, orders, restart, tempo, speed };
}

export const TrackerSequenceK = {
  Skip: 0xFFFE,
  End: 0xFFFF,
};

// A channel: pan 0 to 256 (128 is the middle), volume 0 to 64, plugin slot or 0, colour, and the raw channel byte of an S3M (255 when
// there is none).
export function trackerChannel(name = '', pan = 128, volume = 64, surround = false, muted = false, plugin = 0, color = null,
  s3mType = 255) {
  return { name, pan, volume, surround, muted, plugin, color, s3mType };
}
