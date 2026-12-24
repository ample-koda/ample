// The clips in which no note falls, out of the diagnostics of the song: the server works them out (L015, src/Ample.Language/ClipSilence.cs) and says the block and the bars in its sentence,
// so the page needs no rules of its own about notes. spec-tests/nectar/silent-clips.json holds the sentence. Pure. @ample:playlist

const SENTENCE = /^"([^"]+)" has no notes in bars (\d+) to \d+: ([^[]+?)(?:\s+\[[\w-]+\])?$/;

/** The silent clips of a document: "block@first bar" to the reason in words. */
export function silentClips(doc) {
  const found = new Map();
  for (const d of doc?.diagnostics ?? []) {
    const m = d.code === 'L015' ? SENTENCE.exec(d.message) : null;
    if (m) found.set(`${m[1]}@${m[2]}`, m[3].charAt(0).toUpperCase() + m[3].slice(1));
  }
  return found;
}
