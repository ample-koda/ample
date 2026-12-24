// A Scala file as the pitch of every key (voice { tuning "19-tone.scl"  tuning-root 60 } of synth, sampler and opl): the twin of VoiceTuning in
// src/Ample.Audio/Voice/VoiceTuning.cs. The root key keeps the pitch it has in equal temperament, every other key gets the step of the scale. @ample:voice-tuning
import { AmpleError } from './voice-synth-patch.mjs';
import { TuningTable } from './tracker/foundations/tuning-table.mjs';

export const MAX_TUNING_BYTES = 1024 * 1024;

/** The cents to add to equal temperament for each of the 128 keys (a Float64Array). */
export function centsOfTable(table, root) {
  const cents = new Float64Array(128), kept = Math.max(0, Math.min(127, root));
  for (let key = 0; key < 128; key++) cents[key] = key === kept ? 0 : table.cents(key - kept) - 100 * (key - kept);
  return cents;
}

/** The keys of a Scala file given as text; the message of an error names the line. */
export function readTuning(block, name, text, root) {
  const read = TuningTable.parseScala(text);
  if (!read.table) throw new AmpleError(`${block}: the tuning ${name}, line ${read.line}: ${read.error}`);
  return centsOfTable(read.table, root);
}

/** The same from the bytes of the file, or null for equal temperament (no name). */
export function tuningOfBytes(block, name, bytes, root) {
  if (!name) return null;
  if (!bytes) throw new AmpleError(`${block}: the tuning ${name} was not found in the project`);
  if (bytes.length > MAX_TUNING_BYTES) throw new AmpleError(`${block}: the tuning ${name} is larger than 1 MiB`);
  return readTuning(block, name, new TextDecoder().decode(bytes), root);
}

/** The cents of a key: outside 0 to 127 those of the nearest one, without a tuning 0. */
export const tuningCents = (cents, key) => (cents ? cents[Math.max(0, Math.min(127, key))] : 0);

/** The cents at a place between two keys (a glide on its way): the straight line between those of the two keys (twin of VoiceTuning.CentsAt). */
export function tuningCentsAt(cents, pitch) {
  const low = Math.floor(pitch), part = pitch - low, at = tuningCents(cents, low);
  return part === 0 ? at : at + (tuningCents(cents, low + 1) - at) * part;
}
