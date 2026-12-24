// The public calls for module files: the twin of src/Ample.Tracker/Formats/TrackerFormats.cs, written by hand.
import { TrackerFormats, trackerWriteOptions } from '../model/enums.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { formatReaderRead, formatReaderSniff } from './format-reader.mjs';
import { writePlannerPlan, writePlannerWrite } from './write-planner.mjs';

const optionsOf = ({ target, flavour = 'auto', sequence = 0 }) => trackerWriteOptions(target, flavour, sequence);

export const trackerFormats = Object.freeze({
  // The file name extensions of modules, with the dot.
  extensions: TrackerFormats.Extensions,
  // { format, dialect, profile, madeWith, certain, title }, or null when it is no module.
  sniff: (bytes) => formatReaderSniff(bytes),
  // { module, issues }; module is null when the file was refused. codecs is { decodeVorbis(ogg, maxFrames) } or null.
  read: (bytes, limits = TrackerLimitsK.Default, signal = null, codecs = null) => formatReaderRead(bytes, limits, signal, codecs),
  // What an export would lose or refuse. options: { target, flavour, sequence }, target is a number of TrackerFormat.
  planWrite: (module, options, signal = null) => writePlannerPlan(module, optionsOf(options), signal),
  // The bytes of the file. acceptedPlanId is the planId of the plan whose losses a person accepted; another one throws a RangeError.
  write: (module, options, acceptedPlanId, signal = null) => writePlannerWrite(module, optionsOf(options), acceptedPlanId, signal),
});
