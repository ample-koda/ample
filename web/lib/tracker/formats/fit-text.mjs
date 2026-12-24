// The twin of src/Ample.Tracker/Formats/FitText.cs: the same names, the same order of work, the same bits.
import { CodePage, textCodecDecode, textCodecEncode, textCodecEncodeMessage, textCodecMessage, textCodecUtf8Bytes } from './text-codec.mjs';
import { TrackerFormat } from '../model/enums.mjs';

// Texts as they come back from a file that has them in fields of a fixed length and in an old alphabet.

// The alphabet of a flavour.
export function fitTextPageOf(rules, profile) { return (rules.format === TrackerFormat.Mod
  ? CodePage.Latin1 : rules.format === TrackerFormat.S3m ? CodePage.Dos
  // a reader takes the letters of an IT for those of Windows only when OpenMPT made the song
  : rules.format === TrackerFormat.It ? (rules.extended && profile.name === 'it-openmpt' ? CodePage.Windows : CodePage.Dos) : CodePage.Windows); }

// A text after a field of a number of bytes; a loss when it is another one.
export function fitTextField(text, length, page, losses, place) {
  if (text.length === 0) return text;
  let back = textCodecDecode(textCodecEncode(text, page, length).data, page);
  if (back !== text) {
    losses.add('Names that are too long or have letters that the format does not know are cut or get question marks.', place, false);
  }
  return back;
}

// A text of any length after one of its own bytes and back; what is over the limit is cut.
export function fitTextUnicode(text, most) {
  let made = text;
  while (textCodecUtf8Bytes(made).length > most) made = made.slice(0, made.length - 1);
  return textCodecDecode(textCodecUtf8Bytes(made), CodePage.Utf8);
}

// The message of a song after its bytes.
export function fitTextMessage(text, page, most, losses) {
  if (text.length === 0) return text;
  let cut = text.length > most ? text.slice(0, most) : text;
  let back = textCodecMessage(textCodecEncodeMessage(cut, page).data, page);
  if (back !== text) {
    losses.song('The message has letters that the format does not know or is too long: it gets question marks or is cut.', false);
  }
  return back;
}
