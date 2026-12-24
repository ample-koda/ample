// The twin of src/Ample.Tracker/Formats/FormatReader.cs: the same names, the same order of work, the same bits.
import { Bytes } from './bytes.mjs';
import { itReaderRead } from './it-reader.mjs';
import { modReaderRead } from './mod-reader.mjs';
import { ReadContext } from './read-context.mjs';
import { s3mReaderRead } from './s3m-reader.mjs';
import { Sniffer, snifferLook, snifferLookalike } from './sniffer.mjs';
import { xmReaderRead } from './xm-reader.mjs';
import { TrackerFormat, TrackerPlaceK, TrackerSeverity, trackerIssue, trackerPlace, trackerReadResult } from '../model/enums.mjs';
import { hashingHex } from '../model/hashing.mjs';
import { ExtraPlace, trackerExtra, trackerProvenance } from '../model/plugin.mjs';

// Reads a file of any of the five formats.

// What a file is, from its first megabyte.
export function formatReaderSniff(bytes) { return snifferLook(new Bytes(bytes.subarray(0, Math.min(bytes.length, Sniffer.Head)).slice(),
  bytes.length)); }

// The module and what was found.
export function formatReaderRead(bytes, limits, token, codecs) {
  if (bytes.length > limits.maxFileBytes) {
    let size = `The file is ${bytes.length} bytes; AMPLE reads at most ${limits.maxFileBytes}.`;
    return trackerReadResult(null, [trackerIssue('AMP7047', TrackerSeverity.Error, size, TrackerPlaceK.None)]);
  }

  let file = new Bytes(bytes, bytes.length);
  let sniff = snifferLook(file);
  if (sniff === null) {
    let what = `This is no MOD, S3M, XM, IT or MPTM file: ${snifferLookalike(file)}.`;
    return trackerReadResult(null, [trackerIssue('AMP7040', TrackerSeverity.Error, what, TrackerPlaceK.None)]);
  }

  let r = new ReadContext(file, sniff, limits, token, codecs);
  let module = (sniff.format === TrackerFormat.Mod ? modReaderRead(r)
    : sniff.format === TrackerFormat.S3m ? s3mReaderRead(r) : sniff.format === TrackerFormat.Xm ? xmReaderRead(r) : itReaderRead(r));
  if (module === null) return trackerReadResult(null, r.issues.items);
  let extras = [...module.extras];
  if (r.end < bytes.length) {
    r.issues.note('AMP7055', `The file goes on for ${bytes.length - r.end} bytes after its last part: they are kept.`,
      trackerPlace(undefined, undefined, undefined, r.end));
    extras.push(trackerExtra('tail', ExtraPlace.End, 0, file.take(r.end, bytes.length - r.end)));
  }

  let from = trackerProvenance('', hashingHex(bytes), bytes.length, r.dialect, false);
  return trackerReadResult(({ ...module, extras: [...extras], provenance: from, original: bytes }), r.issues.items);
}
