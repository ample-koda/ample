// The twin of src/Ample.Tracker/Contract/TrackerLimits.cs,
// src/Ample.Tracker/Model/ModelLimits.cs: the same names, the same order of work, the same bits.

// What a module may cost. Every reader, parser, edit and render checks against these before it allocates.
export function trackerLimits(init = {}) {
  return {
    // The largest file that is read, in bytes.
    maxFileBytes: 256 * 2 ** 20,
    // The decoded samples together, in bytes.
    maxSampleBytes: 512 * 2 ** 20,
    // Rows times channels, summed over all patterns.
    maxCells: 16_777_216,
    // Voices that sound at once, 1 to 1024.
    maxVoices: 256,
    // Ticks of one scan or render. A module of a few KB can ask for tens of millions of them. A million is 5.5 hours at 125 bpm
    // and 2.7 hours at 255 bpm, the fastest tempo of MOD, S3M and XM: longer than the frames that a block plays.
    maxTicks: 1_000_000,
    // One saved state, in bytes.
    maxStateBytes: 64 * 2 ** 20,
    // Copied sample pages of one player (inverted loops), in bytes.
    maxMutatedBytes: 32 * 2 ** 20,
    // Issues of one call; one more says that there were more.
    maxIssues: 200,
    ...init,
  };
}

export const TrackerLimitsK = {
  Default: trackerLimits(),
  Server: trackerLimits(),
};

// What a module can hold at most, for the readers, the text and the edits alike.
export const ModelLimits = {
  // Patterns.
  Patterns: 4000,
  // Orders of one sequence.
  Orders: 4000,
  // Sequences.
  Sequences: 50,
  // Rows of a pattern.
  Rows: 1024,
  // Channels.
  Channels: 128,
  // Samples.
  Samples: 3999,
  // Instruments.
  Instruments: 255,
  // Plugin slots.
  Plugins: 250,
  // Points of an envelope.
  Points: 240,
  // The highest tick of an envelope point.
  EnvelopeTicks: 16383,
  // The lowest tempo, in 1/10000 BPM.
  MinTempo: 10_000,
  // The highest tempo, in 1/10000 BPM.
  MaxTempo: 10_000_000,
  // Frames of a sample.
  Frames: 1 * 2 ** 28,
  // The highest rate of a sample.
  Rate: 16_777_215,
  // Tunings.
  Tunings: 1000,
};

// What a file or a text claims, against the limits: the sentence for the person, or null when it fits.
export function modelLimitsOver(patterns, orders, channels, samples, instruments, cells, sampleBytes, limits) {
  if (patterns > ModelLimits.Patterns) return modelLimitsSentence(patterns, 'patterns', ModelLimits.Patterns);
  if (orders > 65536) return modelLimitsSentence(orders, 'orders', ModelLimits.Orders);
  if (channels > ModelLimits.Channels) return modelLimitsSentence(channels, 'channels', ModelLimits.Channels);
  if (samples > ModelLimits.Samples) return modelLimitsSentence(samples, 'samples', ModelLimits.Samples);
  if (instruments > ModelLimits.Instruments) return modelLimitsSentence(instruments, 'instruments', ModelLimits.Instruments);
  if (cells > limits.maxCells) return modelLimitsSentence(cells, 'cells', limits.maxCells);
  if (sampleBytes > limits.maxSampleBytes) return modelLimitsSentence(sampleBytes, 'bytes of samples', limits.maxSampleBytes);
  return null;
}

export function modelLimitsSentence(count, what, most) { return `${count} ${what} are more than AMPLE reads: at most ${most}.`; }
