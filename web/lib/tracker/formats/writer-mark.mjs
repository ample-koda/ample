// The twin of src/Ample.Tracker/Formats/WriterMark.cs: the same names, the same order of work, the same bits.
import { TrackerFormat } from '../model/enums.mjs';
import { ExtraPlace } from '../model/plugin.mjs';
import { profilesFormatOf, profilesOf } from '../model/profiles.mjs';

// What AMPLE writes in the bytes that a format keeps free for the program that made a file: that it was AMPLE, and by which program's
// rules the module has to be played.
export const WriterMark = {
  // The start of the 8 reserved bytes of an S3M.
  S3m: 'AMPLE',
  // The start of the 4 reserved bytes of an IT or MPTM.
  It: 'AMP',
  // The version of OpenMPT that the list behind a file names: no song of ours has to be put right for an older one. No OpenMPT has this
  // number, so that a reader of ours knows it.
  Version: 0x013210FF,
  S3mProfiles: ['scream-tracker-3-sb', 'scream-tracker-3-gus', 's3m-openmpt'],
  // The field for the program has 20 bytes: too few for the whole name of this profile.
  ShortFt2: 'fasttracker-2',
  ItProfiles: ['impulse-tracker-2.14', 'schism', 'it-openmpt', 'openmpt', 'openmpt-legacy'],
};

// The profile that an S3M of AMPLE names, or nothing.
export function writerMarkS3mProfile(b) {
  let n = b.u8(0x36 + 5) - '1'.charCodeAt(0);
  return b.is(0x36, WriterMark.S3m) && n >= 0 && n < WriterMark.S3mProfiles.length ? WriterMark.S3mProfiles[n] : '';
}

// The profile that an IT or MPTM of AMPLE names, or nothing.
export function writerMarkItProfile(b) {
  let n = b.u8(0x3C + 3) - '1'.charCodeAt(0);
  return b.is(0x3C, WriterMark.It) && n >= 0 && n < WriterMark.ItProfiles.length ? WriterMark.ItProfiles[n] : '';
}

// The profile in the name of the program that made an XM, or nothing.
export function writerMarkXmProfile(maker) {
  if (!maker.startsWith('AMPLE ')) return '';
  let name = maker.slice(6);
  if (name === WriterMark.ShortFt2) name = 'fasttracker-2.09';
  return profilesOf(name) !== null && profilesFormatOf(name) === TrackerFormat.Xm ? name : '';
}

// Whether a reader would not find the profile without the mark: the others need the free bytes for what stood there.
export function writerMarkIsNeeded(profile) { return (profile.format === TrackerFormat.S3m
  ? profile.name !== WriterMark.S3mProfiles[0] : profile.format === TrackerFormat.It
  ? profile.name !== WriterMark.ItProfiles[0] : profile.name !== 'openmpt'); }

// What stood in the free bytes of the file that a module came from, or null when they are for the mark.
export function writerMarkKept(m) {
  for (const e of m.extras) {
    if (e.place === ExtraPlace.Reserved) return e;
  }

  return null;
}

// The number of a profile in the mark, as a digit; 1 when the format has no such profile.
export function writerMarkDigit(profile) {
  let n = Math.max(WriterMark.S3mProfiles.indexOf(profile), WriterMark.ItProfiles.indexOf(profile));
  return '1'.charCodeAt(0) + Math.max(n, 0);
}

// The name of the program in an XM: FastTracker's own for a module with its rules, because other players look for that. A file with what
// FastTracker cannot have gets our name: under its own, a reader takes such a file for one of ModPlug Tracker.
export function writerMarkXmMaker(profile, extended) { return profile.name === 'fasttracker-2.09'
  ? !extended && !profile.extendedFilterRange ? 'FastTracker v2.00' : 'AMPLE ' + WriterMark.ShortFt2 : 'AMPLE ' + profile.name; }
