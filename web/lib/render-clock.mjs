// How a block plays in a song with later tempos or meters, in the browser: the twin of src/Ample.Audio/Engine/RenderClock.cs, ClockNotes.cs and the span of Build.
// The bars of such a song have no one length, so a block that makes sound sees all its bars as ONE long bar: its length is the length of all the bars, its notes stand in
// it at the frames of the song clock (as beats of that bar), and what the twins count from a bar line (the beats, the steps) they count in that bar. The twins of the
// instruments then run unchanged, with firstBar 1, one bar, samplesPerBar = the frames and beatsPerBar = the beats of the span. A song of one tempo never comes here.

/**
 * The instruments whose browser twin equals the build on the clock of the song, sample for sample (tempo-map-clock.test.mjs): the plain synth, the bass, mda-dx10,
 * mda-epiano and modal (the piano twin is close, not equal, even in a song of one tempo; the others are listed in plan/tracker/LIVE-TEMPO.md), with the notes of a
 * clip as they are (no transform, no curve).
 */
export const CLOCK_INSTRUMENTS = new Set(['synth', 'bass', 'mda-dx10', 'mda-epiano', 'modal', 'macro', 'physical', 'opl', 'sampler']);
/** The blocks that make sound from their own text, not from a clip: the clicks of a metronome and the tone channels of a sequence. The tracker follows the clock itself (tracker-host/). */
export const CLOCK_SOURCES = new Set(['click', 'sequencer']);

const MICRO = 1_000_000;

/** Math.Round of C#: halves go to the even number. */
function roundHalfEven(x) {
  const r = Math.round(x);
  return Math.abs(x % 1) === 0.5 && r % 2 !== 0 ? r - 1 : r;
}

/** The frames of all the bars of a span and the beats it has as one bar (a whole number, at least 1): RenderClock.FramesOf and BeatsOf. */
export function spanOf(clock, bars) {
  const frames = clock.frames(1, bars);
  return { frames, beats: Math.max(1, roundHalfEven(frames / clock.framesPerQuarterAt(0))) };
}

/**
 * A number of frames as millionths of a beat of the span: a quarter of a millionth above the exact place, rounded up, so that a twin that rounds the place down and one that
 * rounds it to the nearest both find the frame (ClockNotes.OnSpan).
 */
export function onSpan(frame, frames, beats) {
  if (frame <= 0) return 0;
  const fourth = 4n * BigInt(frame) * BigInt(beats) * BigInt(MICRO) + BigInt(frames), whole = 4n * BigInt(frames);
  return Number((fourth + whole - 1n) / whole);
}

const micros = (value) => (typeof value === 'number' && Number.isFinite(value) && Math.abs(value) < MICRO ? roundHalfEven(value * MICRO) : null);

/**
 * The notes of a block on its span: { bar, beat, beats, ... } with the bars counted from the bar where the block starts (the clock is from that bar). A note outside the
 * bars is left out; a note with curves of its own is refused (null): the caller plays the built take.
 */
export function clockNotes(notes, clock, bars, span = spanOf(clock, bars)) {
  const made = [];
  for (const note of notes) {
    if (note.curves && Object.keys(note.curves).length) return null;
    const bar = Number.isInteger(note.bar) ? note.bar : 1;
    if (bar < 1 || bar > bars) continue;
    const at = Math.max(0, micros(note.beat) ?? 0);
    const length = micros(note.beats) ?? Math.max(0, roundHalfEven(clock.beatsInBar(bar) * MICRO) - at);
    const start = clock.frameOf(bar, at), end = Math.max(start + 1, clock.frameOf(bar, at + Math.max(0, length)));
    if (start >= span.frames) continue;
    const { bar: _bar, beat: _beat, beats: _beats, tick: _tick, ticks: _ticks, ppq: _ppq, ...rest } = note;
    made.push({ bar: 1, beat: onSpan(start, span.frames, span.beats) / MICRO, beats: onSpan(end - start, span.frames, span.beats) / MICRO, ...rest });
  }
  return made;
}

/** Whether a written value is a curve or an expression: its places are counted in bars, which the twins here do not follow, so such a block plays its built take. */
const hasCurve = (value) => typeof value === 'string' && value.includes('(');

/**
 * Whether the browser plays the instrument of a block on the clock: the plain synth or the bass with no curve, control or section in its parameters.
 * block: { tpl, params, hasSections, controlled }.
 */
export function playsOnClock(block) {
  if (!CLOCK_INSTRUMENTS.has(block?.tpl) || (block.hasSections && block.tpl !== 'sampler') || block.controlled) return false;   // a sampler 2.0 reads its sections (clock-instruments.mjs)
  // user data is read by the build only
  if (block.tpl === 'macro' && ['wavetable-bank', 'terrain', 'six-op-bank'].some((name) => String(block.params?.[name] ?? '').replace(/"/g, '').trim())) return false;
  const isObject = (value) => Array.isArray(value) || (typeof value === 'object' && value !== null);
  return !Object.entries(block.params ?? {}).some(([name, value]) => (name === '$sections' && block.tpl === 'sampler' ? false : isObject(value)) || hasCurve(value));
}

/**
 * Whether the browser plays a click or a sequencer on the clock: no control steers it, no curve moves a value (curves are in bars), a click that is on, and a sequence of its own
 * text (the tone channels the sequencer twin plays are checked where the sequence is read). block: { tpl, params, controlled }.
 */
export function playsOnClockSource(block) {
  if (!CLOCK_SOURCES.has(block?.tpl) || block.controlled) return false;
  const params = block.params ?? {};
  if (block.tpl === 'click' && String(params.enabled ?? 'on').trim() === 'off') return false;
  // a tracker does not come here: it follows the clock itself (tracker-host/)
  if (block.tpl === 'sequencer' && !String(params.sequence ?? '').trim()) return false;
  return !Object.entries(params).some(([name, value]) => name !== 'sequence' && (Array.isArray(value) || (typeof value === 'object' && value !== null) || hasCurve(value)));
}

/**
 * What an instrument renders for a block that starts at a bar of a song with later tempos or meters.
 * clock: the clock of the song (SongClock) from the bar where the block starts; bars: how many bars the block has; notes: its notes with bars counted from that bar.
 * Returns { samplesPerBar, beatsPerBar, firstBar: 1, bars: 1, frames, notes }, or null when its notes cannot be put on the clock.
 */
export function liveSpan(clock, bars, notes) {
  const span = spanOf(clock, Math.max(1, bars)), placed = clockNotes(notes, clock, Math.max(1, bars), span);
  return placed ? { samplesPerBar: span.frames, beatsPerBar: span.beats, firstBar: 1, bars: 1, frames: span.frames, notes: placed } : null;
}
