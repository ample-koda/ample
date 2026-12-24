// The twin of src/Ample.Tracker/Formats/Sniffer.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_mod.cpp and the other loaders (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { ModHeader } from './mod-header.mjs';
import { oldOpenMptIsLiquid, oldOpenMptLikeModPlug, oldOpenMptNameOf, oldOpenMptOfIt, oldOpenMptOfS3m } from './old-open-mpt.mjs';
import { CodePage, textCodecField, textCodecStop } from './text-codec.mjs';
import { writerMarkItProfile, writerMarkS3mProfile, writerMarkXmProfile } from './writer-mark.mjs';
import { numText, numToHex } from '../foundations/num.mjs';
import { TrackerFormat, trackerSniff } from '../model/enums.mjs';
import { profilesFormatOf } from '../model/profiles.mjs';

// Finds out which of the five formats a file is, and by which program.
export const Sniffer = {
  // How much of a file Look needs.
  Head: 1 << 20,
};

// What a file is; null when it is none of the five.
export function snifferLook(b) {
  if (b.is(0, 'Extended Module: ')) return snifferXm(b);
  if (b.is(0, 'IMPM') || b.is(0, 'tpm.')) return snifferIt(b);
  if (b.is(44, 'SCRM') && b.u8(29) === 16) return snifferS3m(b);
  let mod = ModHeader.of(b);
  if (mod === null) return null;
  return trackerSniff(TrackerFormat.Mod, mod.dialect, mod.profile, mod.madeWith, mod.certain, textCodecField(mod.file, 0, 20,
    CodePage.Latin1));
}

// What a file that is none of the five looks like, for the message.
export function snifferLookalike(b) {
  if (b.length === 0) return 'it is empty';
  if (b.is(0, 'MThd')) return 'it is a MIDI file';
  if (b.is(0, 'RIFF') && b.is(8, 'sfbk')) return 'it is a SoundFont';
  if (b.is(0, 'RIFF')) return `it is a RIFF file of the kind ${b.ascii(8, 4).trim()}`;
  if (b.is(0, 'if') && b.u8(2) < 129 && b.u8(3) < 129) return 'it looks like a 669 module';
  if (b.is(0, 'MTM')) return 'it is a MultiTracker module (MTM)';
  if (b.is(20, '!Scream!') || b.is(20, 'BMOD2STM') || b.is(20, 'WUZAMOD!')) return 'it is a ScreamTracker 2 module (STM)';
  if (b.is(0, 'OKTASONG')) return 'it is an Oktalyzer module (OKT)';
  if (b.is(0, 'MMD')) return 'it is an OctaMED module (MED)';
  if (b.is(0, 'FAR\u00FE')) return 'it is a Farandole module (FAR)';
  if (b.is(0, 'MAS_UTrack_V')) return 'it is an UltraTracker module (ULT)';
  if (b.is(44, 'PTMF')) return 'it is a PolyTracker module (PTM)';
  if (b.is(0, 'DBM0')) return 'it is a DigiBooster Pro module (DBM)';
  if (b.is(0, 'IMPS') || b.is(0, 'IMPI')) return 'it is an Impulse Tracker sample or instrument, not a song';
  if (b.is(0, 'Extended Instrument: ')) return 'it is a FastTracker 2 instrument, not a song';
  if (b.is(0, 'PK\u0003\u0004')) return 'it is a zip file: unpack it first';
  if (b.is(0, 'PP20')) return 'it is packed with PowerPacker: unpack it first';
  if (b.is(0, 'ziRCONia')) return 'it is packed with MMCMP: unpack it first';
  if (b.is(0, 'OggS')) return 'it is an Ogg file';
  return 'it has none of their marks';
}

export function snifferXm(b) {
  let maker = textCodecField(b, 38, 20, CodePage.Windows);
  let dialect = 'FastTracker 2', profile = 'fasttracker-2.09';
  let certain = true;
  let own = writerMarkXmProfile(maker);
  if (own.length > 0) {
    dialect = 'AMPLE';
    profile = own;
  } else if (maker.startsWith('OpenMPT ')) {
    dialect = 'OpenMPT';
    profile = 'xm-openmpt';
  } else if (maker.startsWith('MilkyTracker')) {
    dialect = 'MilkyTracker';
    profile = 'milkytracker';
  } else if (maker === 'FastTracker v 2.00') {
    dialect = 'ModPlug Tracker or PlayerPRO';
    profile = 'xm-openmpt';
    certain = false;
  } else if (maker.startsWith('*Converted')) {
    dialect = 'Digitrakker converter';
  } else if (maker.startsWith('DigiTrakker') || maker.startsWith('DIGITrakker')) {
    dialect = 'DigiTrakker';
  } else if (maker.startsWith('Skale Tracker') || maker.startsWith('Sk@le')) {
    dialect = 'Skale Tracker';
  } else if (maker.startsWith('MadTracker 2')) {
    dialect = 'MadTracker 2';
  } else if (maker.startsWith('Fasttracker II clone')) {
    dialect = 'FastTracker 2 clone';
  } else if (maker !== 'FastTracker v2.00') {
    dialect = maker.length === 0 ? 'unnamed XM writer' : maker;
    certain = false;
  }

  let made = maker === 'FastTracker v 2.00' || maker.length === 0 ? dialect : maker === 'FastTracker v2.00' ? 'FastTracker 2' : maker;
  return trackerSniff(TrackerFormat.Xm, dialect, profile, made, certain, textCodecField(b, 17, 20, CodePage.Windows));
}

export function snifferIt(b) {
  let made = b.u16(0x28), needs = b.u16(0x2A), kind = made >> 12;
  let mptm = b.is(0, 'tpm.') || (made >= 0x0889 && made <= 0x08FF);
  let version = oldOpenMptOfIt(b);
  let title = textCodecField(b, 4, 26, mptm || version !== 0 ? CodePage.Windows : CodePage.Dos);
  let own = writerMarkItProfile(b);
  if (own.length > 0 && mptm === (profilesFormatOf(own) === TrackerFormat.Mptm)) {
    return trackerSniff(profilesFormatOf(own), 'AMPLE', own, 'AMPLE', true, textCodecField(b, 4, 26,
      mptm || own === 'it-openmpt' ? CodePage.Windows : CodePage.Dos));
  }
  if (mptm) return trackerSniff(TrackerFormat.Mptm, 'OpenMPT', 'openmpt', 'OpenMPT', true, title);
  let dialect = 'Impulse Tracker', profile = 'impulse-tracker-2.14', program = null, other = kind === 0 ? snifferImpulseLike(b, made,
    needs) : '';
  let certain = true;
  if (b.is(0x3C, 'CHBI')) {
    dialect = 'ChibiTracker';
    program = 'ChibiTracker';
  } else if (made === 0x0217 && needs === 0x0200) {
    dialect = 'ModPlug Tracker';
    profile = 'it-openmpt';
    program = 'ModPlug Tracker or OpenMPT 1.17';
    certain = false;
  } else if (version !== 0 && kind !== 5) {
    dialect = version >= 0x01170000 ? 'OpenMPT' : 'ModPlug Tracker';
    profile = 'it-openmpt';
    program = version === 0x01170000 ? 'OpenMPT 1.17' : oldOpenMptNameOf(version);
  } else if (made === 0x7FFF && needs === 0x0215) {
    dialect = 'munch.py';
    program = 'munch.py';
  } else if (made === 0xDAEB || made === 0xD1CE || made === 0xEFFF) {
    dialect = made === 0xDAEB ? 'spc2it' : made === 0xD1CE ? 'itwriter' : 'rosetracker';
    program = dialect;
  } else if (other.length > 0) {
    dialect = other;
    program = other;
  } else if (kind === 0) {
    program = made > 0x0214 ? `Impulse Tracker 2.14p${made - 0x0214}` : `Impulse Tracker ${snifferVersion(made)}`;
  } else if (kind === 1) {
    dialect = 'Schism Tracker';
    profile = 'schism';
    program = made > 0x1050 ? `Schism Tracker (build ${made - 0x1050} days after 2009-10-31)`
      : `Schism Tracker ${snifferVersion(made & 0xFFF)}`;
  } else if (kind === 4) {
    dialect = 'pyIT';
    program = `pyIT ${snifferVersion(made & 0xFFF)}`;
  } else if (kind === 5) {
    dialect = 'OpenMPT';
    profile = 'it-openmpt';
    program = `OpenMPT ${snifferVersion(made & 0xFFF)}`;
  } else if (kind === 6) {
    dialect = 'BeRoTracker';
    program = `BeRoTracker ${snifferVersion(made & 0xFFF)}`;
  } else if (kind === 7) {
    dialect = 'ITMCK';
    program = 'ITMCK';
  } else {
    dialect = 'unknown IT writer';
    program = `a program with the number ${numToHex(made, 4)}`;
    certain = false;
  }

  return trackerSniff(TrackerFormat.It, dialect, profile, program, certain, title);
}

// The programs that call themselves Impulse Tracker and leave other marks; empty is Impulse Tracker itself.
export function snifferImpulseLike(b, made, needs) {
  let orders = b.u16(0x20), instruments = b.u16(0x22), samples = b.u16(0x24), patterns = b.u16(0x26), flags = b.u16(0x2C),
    special = b.u16(0x2E);
  let plain = b.u8(0x35) === 0 && b.u32(0x3C) === 0, unlit = b.u16(0x1E) === 0;
  let full = b.u8(0x30) === 128 && b.u8(0x34) === 128 && b.u16(0x36) === 0;
  if (!plain) return '';
  let pointers = 0xC0 + orders, after = pointers + (instruments + samples + patterns) * 4;
  if (made === 0x0214 && needs === 0x0200 && flags === 9 && special === 0
    && unlit && instruments === 0 && patterns + 1 === orders
    && full && b.u8(0x31) === 100 && b.u8(0x32) === 1 && b.u32(0x38) === 0) return 'OpenSPC conversion';
  if (made === 0x0204 && needs === 0x0200 && special === 0 && (flags & ~8) === 0x15
    && full && b.u8(0x31) === 48 && snifferFromXm(b)) return 'XM conversion';
  if (needs !== 0x0214 || !(made === 0x0214 || made === 0)) return '';
  let first = samples > 0 ? b.u32(pointers + instruments * 4) : 0;
  if (made === 0x0214 && special <= 1 && (flags & 0x10C6) === 4 && first > 0 && b.is(first + 4, 'XXXXXXXX.YYY')) return 'CheeseTracker';
  if (!unlit || (flags & 0xC0) !== 0) return '';
  if (made === 0) return 'UNMO3';

  // UNMO3 writes a history of edits with nothing in it; the others leave it out or fill it
  let history = (special & 2) !== 0 || special <= 1;
  return history && after + 2 <= first && b.u16(after) === 0 ? 'UNMO3' : '';
}

// The converter of XM files leaves every channel in the middle or at rest, ends the name after 20 letters and writes unsigned samples.
export function snifferFromXm(b) {
  for (let i = 0; i < 64; i++) {
    if (!(b.u8(0x40 + i) === 0x20 || b.u8(0x40 + i) === 0xA0) || b.u8(0x80 + i) !== 64) return false;
  }

  for (let i = 24; i < 30; i++) {
    if (b.u8(i) !== 0) return false;
  }

  let pointers = 0xC0 + b.u16(0x20) + b.u16(0x22) * 4;
  for (let i = 0; i < b.u16(0x24); i++) {
    let at = b.u32(pointers + i * 4);
    if ((b.u8(at + 0x2E) & 1) === 0 && b.u32(at + 0x30) !== 0) return true;
  }

  return false;
}

// The programs that call themselves ScreamTracker 3 and leave other marks; empty is Scream Tracker itself.
export function snifferScreamLike(b, made, bare) {
  let flags = b.u16(0x26), volume = b.u8(0x30), master = b.u8(0x33), click = b.u8(0x34);
  let pans = b.u8(0x35) === 0xFC, plain = made === 0x1320 && b.u16(0x3E) === 0 && click === 0 && !pans;
  if (b.is(0x36, 'SCLUB2.0')) return 'Sound Club 2';
  if (plain && flags === 0) return volume === 64 && master === 48 ? 'PlayerPRO' : 'Velvet Studio';
  if (plain && flags === 8) return 'Impulse Tracker before 1.03';
  if (!bare || made === 0x1300) return '';
  if (made === 0x1301 && click === 0) {
    let speed = b.u8(0x31), tempo = b.u8(0x32);
    if ((flags & ~0x50) === 0 && master >= 128 && pans) return 'UNMO3';
    if (flags === 0 && volume === 48 && master === 176 && tempo === 150 && !pans) return 'deMODifier';
    if (flags === 0 && volume === 64 && master % 128 === 48 && speed === 6 && tempo === 125 && !pans) return 'Kosmic To-S3M';
  }

  return 'a program that calls itself ScreamTracker';
}

export function snifferS3m(b) {
  let made = b.u16(0x28), kind = made >> 12, orders = b.u16(0x20), instruments = b.u16(0x22);
  let title = textCodecStop(b, 0, 28, oldOpenMptOfS3m(b) !== 0 ? CodePage.Windows : CodePage.Dos), version = snifferVersion(made & 0xFFF);
  let dialect = 'unknown S3M writer', profile = 's3m-openmpt', program = `a program with the number ${numToHex(made, 4)}`;
  let certain = true;
  let own = writerMarkS3mProfile(b);
  if (own.length > 0) return trackerSniff(TrackerFormat.S3m, 'AMPLE', own, 'AMPLE', true, title);
  if (made === 0xCA00) {
    dialect = 'Camoto';
    program = 'Camoto';
  } else if (kind === 1) {
    if (oldOpenMptLikeModPlug(b)) {
      let modPlug = oldOpenMptOfS3m(b) !== 0;
      dialect = modPlug ? 'ModPlug Tracker' : 'Schism Tracker';
      program = modPlug ? 'ModPlug Tracker or OpenMPT 1.17' : 'Schism Tracker';
      certain = false;
    } else {
      let gus = false, sounds = false, addressed = false;
      for (let i = 0; i < instruments && i < 255; i++) {
        let at = b.u16(0x60 + orders + i * 2) * 16;
        if (at <= 0 || b.u8(at) > 1) continue;
        if (b.u32(at + 0x10) !== 0) sounds = true;
        if (b.u16(at + 0x28) > 0) addressed = true;
        if (b.u16(at + 0x28) > 1) gus = true;
      }

      // Scream Tracker gives every sample an address in the memory of a Gravis card, or 1: without them another program wrote this
      let other = snifferScreamLike(b, made, sounds && !addressed);
      if (other.length > 0) return trackerSniff(TrackerFormat.S3m, other, profile, other, certain, title);
      dialect = gus ? 'ScreamTracker 3 with a Gravis card' : 'ScreamTracker 3';
      profile = gus ? 'scream-tracker-3-gus' : 'scream-tracker-3-sb';
      program = `ScreamTracker ${version}`;
    }
  } else if (kind === 2) {
    dialect = 'Imago Orpheus';
    program = `Imago Orpheus ${version}`;
  } else if (kind === 3) {
    dialect = 'Impulse Tracker';
    program = `Impulse Tracker ${version}`;
  } else if (kind === 4) {
    dialect = 'Schism Tracker';
    program = 'Schism Tracker';
  } else if (kind === 5) {
    let other = made >> 8 === 0x57 ? `NESMusa ${version}` : made === 0x5447
      ? 'Graoumf Tracker' : oldOpenMptIsLiquid(b) ? `Liquid Tracker ${version}` : '';
    dialect = other.length > 0 ? other : 'OpenMPT';
    program = other.length > 0 ? other : `OpenMPT ${version}`;
  } else if (kind === 6) {
    dialect = 'BeRoTracker';
    program = `BeRoTracker ${version}`;
  } else if (kind === 7) {
    dialect = 'CreamTracker';
    program = 'CreamTracker';
  } else {
    certain = false;
  }

  return trackerSniff(TrackerFormat.S3m, dialect, profile, program, certain, title);
}

export function snifferVersion(number) { return `${numText(number >> 8)}.${numToHex(number & 255, 2)}`; }
