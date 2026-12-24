// The tempo in the composition line, as the tempo box shows and checks it, and the taps on "Tap". The song is written by the edit song.tempo (docs/song-edits.md); this makes no text. Pure.
// The Studio has the same rules in TempoTyping.cs; the shared cases are spec-tests/nectar/tempo.json.

/** The number after `tempo` of the header, the one without a place (`tempo 140 at 17` is a later one). */
export const TEMPO_LINE = /^((?:composition|project)\s+"(?:[^"\\]|\\.)*"\s*\{(?:[^}\n]*?[\s;])?tempo\s+)(\d+(?:\.\d+)?)(?!\s+at\b)(?=[\s;}])/m;
export const MIN_TEMPO = 20, MAX_TEMPO = 300;

/** The tempo written in the header of a song text, or null. */
export function tempoOfText(text) { const match = TEMPO_LINE.exec(String(text ?? '')); return match ? Number(match[2]) : null; }

/** A tempo as the song writes it: at most four decimals and no zeros behind them. */
export const tempoText = (tempo) => String(Number(Number(tempo).toFixed(4)));

/** What somebody typed: { tempo } or { error }, the reason in a sentence. A comma is a point; "bpm" behind it is fine. */
export function readTempo(typed) {
  const text = String(typed ?? '').trim().replace(/\s*bpm$/i, '').replace(',', '.');
  if (!/^\d+(?:\.\d+)?$/.test(text)) return { error: `"${String(typed ?? '').trim()}" is no tempo: type a number from ${MIN_TEMPO} to ${MAX_TEMPO}.` };
  const tempo = Number(Number(text).toFixed(4));
  return tempo < MIN_TEMPO || tempo > MAX_TEMPO ? { error: `The tempo must be between ${MIN_TEMPO} and ${MAX_TEMPO}.` } : { tempo };
}

/** The tempo after a drag: 1 BPM for every 4 pixels up, a tenth of that when fine. */
export function draggedTempo(from, pixelsUp, fine = false) {
  const step = fine ? 0.1 : 1, steps = Math.trunc(pixelsUp / 4);
  return Math.max(MIN_TEMPO, Math.min(MAX_TEMPO, Number((from + steps * step).toFixed(4))));
}

/** Taps on a beat: hear(ms) gives the tempo of the last eight taps, or null before the second one. Two seconds of silence start again. */
export function createTap({ most = 8, silence = 2000 } = {}) {
  let taps = [];
  return {
    hear(ms) {
      if (taps.length && ms - taps.at(-1) > silence) taps = [];
      taps.push(ms);
      if (taps.length > most) taps.shift();
      if (taps.length < 2) return null;
      const every = (taps.at(-1) - taps[0]) / (taps.length - 1);
      return every > 0 ? Math.max(MIN_TEMPO, Math.min(MAX_TEMPO, Math.round(600000 / every) / 10)) : null;
    },
    reset() { taps = []; },
  };
}
