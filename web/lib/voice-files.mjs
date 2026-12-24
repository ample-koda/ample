// The files a synth 2.0 reads (a wavetable or a sample of an oscillator or an operator): the twin of ReadSamples and DecodeFile in Synth2.cs. The bytes come from the caller
// (a map of the path in the project to the bytes of the WAV), see previewSynth2. Table of cases: spec-tests/synth-files/cases.json. @ample:voice-files
import { wavetableFromSamples } from './voice-oscillators.mjs';
import { AmpleError } from './voice-synth-patch.mjs';
import { requireMath } from './sample-math.mjs';
import { tuningOfBytes } from './voice-tuning.mjs';

export const MAX_FILE_BYTES = 64 * 1024 * 1024;

/** The paths a patch reads: the wavetables and samples of its oscillators and operators and its Scala tuning. files is the files part of readSynthPatch. */
export function synthFileNames(files) {
  const values = (m) => Object.values(m ?? {});
  return [...new Set([...values(files.tables), ...values(files.samples), ...values(files.operatorTables), ...values(files.operatorSamples), files.tuning].filter(Boolean))];
}

/**
 * The samples of a WAV the way the engine reads them: 16-bit PCM, mono or stereo (the integer mean, rounded down), the data chunk found by walking the chunks,
 * as floats of -1 to 1. The size is counted before anything is decoded. Anything else is refused with the engine's words.
 */
export function decodeSynthSamples(bytes, name = 'the file', block = 'the block') {
  return decodeSynthSampleFile(bytes, name, block).frames;
}

/** As decodeSynthSamples, with the sample rate of the fmt chunk: { frames, rate } (twin of DecodeSampleRecording); a sample plays at the rate it was recorded at (#1839). */
export function decodeSynthSampleFile(bytes, name = 'the file', block = 'the block') {
  const refuse = (why) => new AmpleError(`${block}: the file ${name} ${why}`);
  if (bytes.length > MAX_FILE_BYTES) throw refuse('is larger than 64 MiB');
  const id = (at) => String.fromCharCode(bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3]);
  if (bytes.length < 12 || id(0) !== 'RIFF' || id(8) !== 'WAVE') throw refuse('is not a WAV file');
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  let channels = 0, dataAt = -1, dataLength = 0, rate = 0;
  for (let pos = 12; pos + 8 <= bytes.length;) {
    const size = view.getUint32(pos + 4, true), chunk = id(pos);
    if (chunk === 'fmt ') {
      if (size < 16 || pos + 24 > bytes.length) throw refuse('has a damaged fmt chunk');
      const format = view.getUint16(pos + 8, true), bits = view.getUint16(pos + 22, true);
      channels = view.getUint16(pos + 10, true);
      rate = view.getUint32(pos + 12, true);
      if (format !== 1 || bits !== 16) throw refuse(`is not 16-bit PCM (format ${format}, ${bits} bits)`);
      if (channels !== 1 && channels !== 2) throw refuse(`has ${channels} channels; mono or stereo is read`);
    } else if (chunk === 'data') {
      dataAt = pos + 8;
      dataLength = Math.min(size, bytes.length - dataAt);
      break;
    }
    const next = pos + 8 + size + (size & 1);
    if (next > bytes.length) break;
    pos = next;
  }
  if (channels === 0) throw refuse('has no fmt chunk before its data');
  if (dataAt < 0) throw refuse('has no data chunk');
  const frames = Math.floor(dataLength / (2 * channels)), out = new Float64Array(frames);
  for (let i = 0; i < frames; i++) {
    const left = view.getInt16(dataAt + i * 2 * channels, true);
    out[i] = (channels === 2 ? (left + view.getInt16(dataAt + i * 4 + 2, true)) >> 1 : left) / 32768;
  }
  return { frames: out, rate: rate > 2147483647 ? 0 : rate };
}

/** The tables (by name), the oscillator samples and the operator samples (by index) and the tuning (cents per key, or null) of the files of a patch, ready for
 * renderSynth; the tables made in M (#2515). */
export function loadedSynthFiles(files, bytes, block, M) {
  requireMath(M);
  block ??= 'the block';
  const get = (name) => {
    const b = bytes?.[name];
    if (!b) throw new AmpleError(`${block}: the file ${name} was not found in the project`);
    return decodeSynthSampleFile(b, name, block);
  };
  const tables = {}, samples = {}, operatorSamples = {};
  for (const name of [...Object.values(files.tables ?? {}), ...Object.values(files.operatorTables ?? {})]) tables[name] ??= wavetableFromSamples(get(name).frames, M);
  for (const [i, name] of Object.entries(files.samples ?? {})) samples[i] = get(name);
  for (const [i, name] of Object.entries(files.operatorSamples ?? {})) operatorSamples[i] = get(name);
  return { tables, samples, operatorSamples, tuning: tuningOfBytes(block, files.tuning, bytes?.[files.tuning], files.tuningRoot ?? 60) };
}
