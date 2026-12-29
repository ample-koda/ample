// The opl block in the browser: its sound from the sections of the song (the twin of OplPatchReader and OplRenderer in C#), and the render of a range as the
// build's take from bar 1 cut to the range. The voices are in opl-engine.mjs, the presets in opl-sound.mjs. @ample:opl
import { gainFactor } from '../mda-dx10-core.mjs';
import { instrumentFloatOut } from '../instrument-float.mjs';
import { CURVE_LANES, parseCurve } from '../note-curves.mjs';
import { synthOneVoices } from '../synth-one.mjs';
import { oplPatchesParse, oplPatchesWith } from '../tracker/foundations/opl-patch.mjs';
import { renderFramesFromBarOne } from '../twin-data.mjs';
import { AmpleError, forKind, indexOf, one } from '../voice-synth-patch.mjs';
import { tuningOfBytes } from '../voice-tuning.mjs';
import { OplEngine } from './opl-engine.mjs';
import { OPL_CONNECTIONS, OPL_FLAGS, OPL_NUMBERS, oplConnectionOf, oplFromHex, oplPart, oplPreset, oplSized } from './opl-sound.mjs';

export const MAX_OPL_FILE_BYTES = 64 * 1024;

const textOf = (params) => (name) => String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, '').trim();
const whole = (r, name) => {
  const value = r.num(name);
  if (value !== Math.floor(value)) throw r.fail(`${name} ${r.text(name)} is not a whole number`);
  return value;
};

/** SynthPatchReader.ReadOpl: { bytes, voices, deepTremolo, deepVibrato, tuning, tuningRoot }; every option that is written goes over the sound it starts from. */
export function readOpl(block, sections, specs, basis) {
  if (sections.filter((s) => s.kind === 'voice').length > 1) throw new AmpleError(`${block}: there is more than one voice section`);
  const v = forKind(block, specs, 'voice', one(sections, 'voice'));
  const word = v.written('connection') ? v.choice('connection') : oplConnectionOf(basis);
  const [, four, first, second] = OPL_CONNECTIONS.find(([name]) => name === word);
  let patch = oplPatchesWith(oplSized(basis, four), 'additive', first);
  if (four) patch = oplPatchesWith(patch, 'additive2', second);
  if (v.written('feedback')) patch = oplPatchesWith(patch, 'feedback', whole(v, 'feedback'));
  const seen = new Set();
  for (const s of sections.filter((x) => x.kind === 'op')) {
    const n = indexOf(block, s, 4, 'op');
    if (seen.has(n)) throw new AmpleError(`${block}: op ${n} is there twice`);
    seen.add(n);
    if (n > 2 && !four) throw new AmpleError(`${block}: op ${n} needs a connection with four operators (4op-fm-fm and so on)`);
    const o = forKind(block, specs, 'op', s), part = oplPart(n);
    for (const [option, field] of OPL_NUMBERS) if (o.written(option)) patch = oplPatchesWith(patch, part + field, whole(o, option));
    for (const flag of OPL_FLAGS) if (o.written(flag)) patch = oplPatchesWith(patch, part + flag, o.flag(flag) ? 1 : 0);
  }
  const most = four ? 9 : 18, voices = v.written('voices') ? whole(v, 'voices') : most;
  if (voices > most) throw v.fail(`voices ${voices}: with four operators the chip has ${most} voices`);
  return {
    bytes: Uint8Array.from(patch.bytes), voices, deepTremolo: v.choice('tremolo-depth') === 'high', deepVibrato: v.choice('vibrato-depth') === 'high',
    tuning: v.text('tuning'), tuningRoot: whole(v, 'tuning-root'),
  };
}

/** The files a block reads: its instrument file (not when `file` holds the bytes as text) and its tuning. */
export function oplFileNames(params, sections, specs) {
  const file = textOf(params)('file'), tuning = forKind('opl', specs, 'voice', one(sections, 'voice')).text('tuning');
  return [...(file && !oplFromHex(file) ? [file] : []), ...(tuning ? [tuning] : [])];
}

/** The patch a block starts from: its file, its bytes as text or its preset. files is an object of the path to the bytes. */
export function oplBasis(block, params, sections, files = {}) {
  const read = textOf(params), file = read('file'), preset = read('preset');
  if (!file) {
    const found = oplPreset(preset);
    if (!found) throw new AmpleError(`${block}: there is no preset ${preset}`);
    return found;
  }
  if (preset && preset !== 'none') throw new AmpleError(`${block}: the sound is given twice, by a file and by a preset (AMP7134)`);
  if (sections.some((s) => s.kind === 'op')) throw new AmpleError(`${block}: the sound is given twice, by a file and by op sections (AMP7134)`);
  const bytes = oplFromHex(file);
  if (bytes) return bytes;
  const data = files[file];
  if (!data) throw new AmpleError(`${block}: the file ${file} was not found in the project`);
  if (data.length > MAX_OPL_FILE_BYTES) throw new AmpleError(`${block}: ${file} is not an FM instrument (${data.length} bytes)`);
  const named = oplPatchesParse(data);
  if (!named) {
    throw new AmpleError(`${block}: ${file} is not an FM instrument: an .sbi or .s3i file, or a text of 12 bytes such as 21 31 4F 00 F2 D2 52 73 00 00 0C 00`);
  }
  return { bytes: Uint8Array.from(named.patch.bytes) };
}

/** OplRenderer.SoundOf with its tuning: what OplEngine takes. */
export function oplSoundOf(block, params, sections, specs, files = {}) {
  const sound = readOpl(block, sections, specs, oplBasis(block, params, sections, files));
  return { ...sound, cents: tuningOfBytes(block, sound.tuning, files[sound.tuning], sound.tuningRoot) };
}

/** OplRenderer.Level: a note of the chip is about 20 dB softer than one of the other instruments. */
export const OPL_LEVEL = 10;
/** The gain of a block as a factor on -1..1. */
export const oplGain = (params) => gainFactor(textOf(params)('gain')) * OPL_LEVEL / 32768;

/**
 * Seconds of render per second of the take. The chip works at 49,716 Hz on all its 36 operators, whether they sound or not; the first measurement is to be made at the
 * first build (tracker-matrix), so the numbers are high on purpose.
 */
export const OPL_COSTS = { margin: 1.5, chip: 0.06 };

/** The estimated render time (seconds), from bar 1 to the end of the range. */
export function oplCost({ params, sound, rate, firstBar, bars, samplesPerBar, songBars = null }) {
  if (textOf(params)('enabled') === 'off') return 0;
  const chips = sound.bytes.length >= 24 && sound.voices > 6 ? 2 : 1;
  return renderFramesFromBarOne({ firstBar, bars, samplesPerBar, songBars }) / rate * chips * OPL_COSTS.chip * OPL_COSTS.margin;
}

/** The notes of the engine from the notes of a clip. */
export function oplNotes(notes, { barCount, samplesPerBar, beatsPerBar, rate, tieFrames }) {
  const { voices, paths } = synthOneVoices(notes, { firstBar: 1, barCount, samplesPerBar, beatsPerBar, rate, ...(Number.isInteger(tieFrames) ? { tieFrames } : {}) });
  const lane = CURVE_LANES.find((l) => l.lane === 'pitch');
  return voices.map((n, i) => ({
    start: n.start, held: n.held, pitch: n.pitch, velocity: n.velocity, pan: n.pan, fine: n.fine, gain: n.gain ?? 0,
    path: paths.get(i) ?? null, curve: n.pitchCurve ? parseCurve(n.pitchCurve, lane.min, lane.max) : null,
  }));
}

/**
 * Renders the range of an opl block as the build's float take from bar 1 cut to the range: { sampleRate, channels: [left, right] }.
 * job: { params, sound, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar, tieFrames, songBars }.
 */
export function renderOplRange(job) {
  const { params, sound, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar = 4, tieFrames, songBars = null } = job;
  const from = (firstBar - 1) * samplesPerBar, length = bars * samplesPerBar;
  if (textOf(params)('enabled') === 'off') return { sampleRate: rate, channels: [new Float32Array(length), new Float32Array(length)] };
  const total = renderFramesFromBarOne({ firstBar, bars, samplesPerBar, songBars }), barCount = Math.ceil(total / samplesPerBar);
  const bpm = rate * 60 * beatsPerBar / samplesPerBar;
  const engine = new OplEngine(sound, oplNotes(notes, { barCount, samplesPerBar, beatsPerBar, rate, tieFrames }), rate, bpm, barCount * samplesPerBar);
  // only the range is kept: a long song needs no memory for the bars before it
  const spill = new Float32Array(4096), other = new Float32Array(4096), left = new Float32Array(length), right = new Float32Array(length);
  for (let at = 0; at < from; at += spill.length) engine.render(spill, other, Math.min(spill.length, from - at));
  engine.render(left, right, length);
  const gain = gainFactor(textOf(params)('gain')) * OPL_LEVEL;
  if (job.float === true) return { sampleRate: rate, channels: instrumentFloatOut(left, right, gain) };
  // a 16-bit take is rounded here, from the exact product as the build does it: rounding a 32-bit float again is one step off now and then
  const cut = (channel) => channel.map((v) => { const x = v * gain; return Math.max(-32768, Math.min(32767, Math.sign(x) * Math.floor(Math.abs(x) + 0.5))) / 32768; });
  return { sampleRate: rate, channels: [cut(left), cut(right)] };
}

/** The browser path: the job goes to a worker (opl-worker.js), which renders renderOplRange. */
export async function oplAudio(job, signal) {
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./opl-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local OPL preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      worker.onmessage = ({ data }) => (data.error ? reject(new Error(data.error)) : resolve(data));
      worker.onerror = (event) => reject(new Error(event.message || 'The local OPL preview failed.'));
      worker.postMessage({ job });
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}
