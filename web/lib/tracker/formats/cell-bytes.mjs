// The twin of src/Ample.Tracker/Formats/CellBytes.cs: the same names, the same order of work, the same bits.
import { effectLettersHas, effectLettersHasVolume, effectLettersIsNumbered, effectLettersItNumber, effectLettersVolumeMax, effectLettersXmNumber } from './effect-letters.mjs';
import { itReaderBaseOf, itReaderCell } from './it-reader.mjs';
import { modReaderCell, modReaderPeriodOf } from './mod-reader.mjs';
import { s3mReaderCell } from './s3m-reader.mjs';
import { xmReaderCell, xmReaderVolumeOf } from './xm-reader.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerNoteIsNote, trackerNoteIsParameter } from '../model/cell.mjs';
import { TrackerFormat } from '../model/enums.mjs';

// A cell as the bytes that a format has for it. In a MOD the note is a period. What is not there is -1, 255 or 0, as the readers have it.
export function rawCell(note, instrument, volume, command, param) {
  return { note, instrument, volume, command, param };
}

// From the cells of the model to the bytes of a format, the other way round from the readers.

// The bytes of a cell; what the format has no byte for is left out.
export function cellBytesOf(format, cell) { return (format === TrackerFormat.Mod
  ? cellBytesOfMod(cell) : format === TrackerFormat.S3m ? rawCell(cellBytesS3mNote(cell.note), cell.instrument,
  cellBytesS3mVolume(cell), cellBytesLetter(format, cell), cellBytesParam(format,
  cell)) : format === TrackerFormat.Xm ? rawCell(cellBytesXmNote(cell.note), cell.instrument, cellBytesXmVolume(cell),
  cellBytesNumber(cell, 38), cellBytesNumberParam(cell, 38)) : trackerNoteIsParameter(cell.note) ? rawCell(-1, 0, 255, 0,
  0) : rawCell(cellBytesItNote(cell.note), cell.instrument, cellBytesItVolume(format, cell), cellBytesLetter(format, cell),
  cellBytesParam(format, cell))); }

// What a reader makes of the bytes.
export function cellBytesBack(format, raw) { return (format === TrackerFormat.Mod ? modReaderCell(raw.note, raw.instrument, raw.command,
  raw.param) : format === TrackerFormat.S3m ? s3mReaderCell(raw.note, raw.instrument, raw.volume, raw.command,
  raw.param) : format === TrackerFormat.Xm ? xmReaderCell(raw.note, raw.instrument, raw.volume, raw.command,
  raw.param) : itReaderCell(raw.note, raw.instrument, raw.volume, raw.command, raw.param, format === TrackerFormat.Mptm)); }

// A cell without the numbers that say nothing: a parameter where the format needs an effect with it, a volume without its command.
export function cellBytesTidy(format, cell) {
  // the volume of a parameter note is the number of the parameter
  if (trackerNoteIsParameter(cell.note)) return cell;
  let c = cell.volumeCommand === VolumeCommand.None && cell.volume !== 0 ? ({ ...cell, volume: 0 }) : cell;
  if (!effectLettersIsNumbered(format)) return c;
  let idle = c.effect === TrackerEffect.None || (c.effect === TrackerEffect.Arpeggio && c.param === 0);
  return idle ? ({ ...c, effect: TrackerEffect.None, param: 0 }) : c;
}

export function cellBytesOfMod(cell) { return rawCell(modReaderPeriodOf(cell.note), cell.instrument > 31 ? 0 : cell.instrument, 0,
  cellBytesNumber(cell, 15), cellBytesNumberParam(cell, 15)); }

// The digit of an effect of MOD and XM; -1 inside means that there is none, and then nothing is written.
export function cellBytesFound(cell, most) {
  if (cell.effect === TrackerEffect.None) return -1;
  let n = cell.effect === TrackerEffect.Raw ? cell.param >> 8 : effectLettersXmNumber(cell.effect);
  return n > most && cell.effect !== TrackerEffect.Raw ? -1 : n > 255 || (most === 15 && n > 15) ? -1 : n;
}

export function cellBytesNumber(cell, most) { return Math.max(0, cellBytesFound(cell, most)); }

export function cellBytesNumberParam(cell, most) { return cellBytesFound(cell, most) < 0 ? 0 : cell.param & 255; }

export function cellBytesHasLetter(format, cell) { return cell.effect === TrackerEffect.Raw
  ? cell.param >> 8 > 0 && cell.param >> 8 < 255 : effectLettersHas(format, cell.effect); }

export function cellBytesLetter(format, cell) {
  if (cell.effect === TrackerEffect.None || !cellBytesHasLetter(format, cell)) return 0;
  return cell.effect === TrackerEffect.Raw ? cell.param >> 8 : effectLettersItNumber(cell.effect);
}

export function cellBytesParam(format, cell) { return cell.effect === TrackerEffect.None || cellBytesHasLetter(format,
  cell) ? cell.param & 255 : 0; }

export function cellBytesS3mNote(note) {
  if (note === TrackerNote.Cut) return 254;
  if (note < 13 || note > TrackerNote.Max) return 255;
  let n = note - 13;
  return (Math.trunc(n / 12) * 16) | (n % 12);
}

export function cellBytesS3mVolume(cell) { return (cell.volumeCommand === VolumeCommand.Volume ? Math.min(cell.volume,
  64) : cell.volumeCommand === VolumeCommand.Panning ? 128 + Math.min(cell.volume,
  64) : cell.volumeCommand === VolumeCommand.Raw ? Math.min(cell.volume, 255) : 255); }

export function cellBytesXmNote(note) { return note === TrackerNote.Off ? 97 : note >= 13 && note <= 108 ? note - 12 : 0; }

export function cellBytesXmVolume(cell) {
  let v = cell.volume;
  switch (cell.volumeCommand) {
    case VolumeCommand.None:
      return 0;
    case VolumeCommand.Volume:
      return 0x10 + Math.min(v, 64);
    case VolumeCommand.Raw:
      return Math.min(v, 255);
    case VolumeCommand.Panning:
      return 0xC0 | Math.min(Math.trunc((v + 2) / 4), 15);
    default:
      for (let high = 6; high < 16; high++) {
        if (xmReaderVolumeOf(high) === cell.volumeCommand) return (high << 4) | Math.min(v, 15);
      }

      return 0;
  }
}

export function cellBytesItNote(note) {
  if (trackerNoteIsNote((note & 255))) return note - 1;
  if (note === TrackerNote.Off) return 255;
  if (note === TrackerNote.Cut) return 254;
  return note === TrackerNote.Fade ? 246 : -1;
}

export function cellBytesItVolume(format, cell) {
  if (cell.volumeCommand === VolumeCommand.None || !effectLettersHasVolume(format, cell.volumeCommand)) return 255;
  return itReaderBaseOf(cell.volumeCommand) + Math.min(cell.volume, effectLettersVolumeMax(format, cell.volumeCommand));
}
