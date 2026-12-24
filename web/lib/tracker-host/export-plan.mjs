// What an export of a module writes and loses: the twin of src/Ample.Engine/Tracker/TrackerExporter.cs, for the Studio page and for Remix. Nothing is lost without a word: an
// export with losses needs the plan that a person has seen.
import { trackerFormats, trackerImport } from '../tracker/index.mjs';
import { safeStem } from './paths.mjs';

/** The targets, as a menu shows them. format is a number of TrackerFormat. */
export const TARGETS = Object.freeze([
  { id: 'original', title: 'The original file' },
  { id: 'ampletracker', title: 'AMPLE tracker text with its samples' },
  { id: 'mod', title: 'Amiga module (MOD)', format: 0 },
  { id: 's3m', title: 'Scream Tracker 3 (S3M)', format: 1 },
  { id: 'xm', title: 'FastTracker 2 (XM)', format: 2 },
  { id: 'it', title: 'Impulse Tracker (IT)', format: 3 },
  { id: 'mptm', title: 'OpenMPT (MPTM)', format: 4 },
]);

const stemOf = (name) => safeStem(name.slice(name.lastIndexOf('/') + 1).replace(/\.[^.]+$/, ''));
const NO_ORIGINAL = 'This is a text, so there is no original file. The module it came from was not changed: it is still where it was.';

/**
 * Works out an export of { module, missing } (missing: [{ sentence }]). original: { bytes, extension } of the module file, or null for a text; name: with or without an
 * extension; subsong: from 1. Gives { target, fileName, losses, refusals: [text], planId, subsong }.
 */
export function planExport({ module, missing = [] }, original, name, target, subsong = 1, signal = null) {
  const known = TARGETS.find((t) => t.id === target), stem = stemOf(name);
  if (!known) throw new Error(`There is no export "${target}". Choose from: ${TARGETS.map((t) => t.id).join(', ')}.`);
  if (target === 'original') {
    return { target, fileName: stem + (original?.extension ?? ''), losses: [], refusals: original ? [] : [NO_ORIGINAL], planId: 'original', subsong };
  }
  if (target === 'ampletracker') return { target, fileName: `${stem}.ampletracker`, losses: [], refusals: [], planId: 'ampletracker', subsong };
  const plan = trackerFormats.planWrite(module, { target: known.format, sequence: Math.max(1, subsong) - 1 }, signal);
  return {
    target, fileName: `${stem}.${target}`, losses: plan.losses, refusals: [...missing.map((m) => m.sentence), ...plan.refusals.map((r) => r.message)], planId: plan.planId, subsong,
  };
}

/** Makes the files of a plan that a person has seen: [{ path, bytes }], the main one first. It throws when the module is another one than the plan was made for. */
export function writeExport({ module }, original, plan, signal = null) {
  if (plan.refusals.length > 0) throw new Error(plan.refusals[0]);
  if (plan.target === 'original') return [{ path: plan.fileName, bytes: original.bytes }];
  if (plan.target === 'ampletracker') {
    const made = trackerImport.toText(module, stemOf(plan.fileName));
    return [{ path: plan.fileName, bytes: new TextEncoder().encode(made.text) }, ...made.files];
  }
  const { format } = TARGETS.find((t) => t.id === plan.target);
  try {
    return [{ path: plan.fileName, bytes: trackerFormats.write(module, { target: format, sequence: Math.max(1, plan.subsong) - 1 }, plan.planId, signal) }];
  } catch (error) {
    if (error instanceof RangeError) throw new Error('The module changed after the losses were accepted. Look at the new list first (AMP7122).');
    throw error;
  }
}

/** The losses in one line: how many kinds, and how many of them are heard. */
export function lossCount({ losses }) {
  const heard = losses.filter((l) => l.changesSound).length;
  return `${losses.length} kind${losses.length === 1 ? '' : 's'} of information, ${heard} of them can be heard`;
}

/** One loss as a line: what, how often, and where first. */
export function lossLine({ what, count, first, changesSound }) {
  const at = [];
  if (first?.pattern >= 0) at.push(`pattern ${first.pattern}`);
  if (first?.row >= 0) at.push(`row ${first.row}`);
  if (first?.channel > 0) at.push(`channel ${first.channel}`);
  if (at.length === 0 && first?.field) at.push(first.field);
  return `${what.replace(/\.+$/, '')}: ${count} time${count === 1 ? '' : 's'}${at.length > 0 ? `, first at ${at.join(', ')}` : ''}${changesSound ? ' (can be heard)' : ''}`;
}
