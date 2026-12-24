// The twin of src/Ample.Tracker/Text/Importer.cs: the same names, the same order of work, the same bits.
import { checkToken } from '../base.mjs';
import { hashingHex } from '../model/hashing.mjs';
import { formatterFormat } from './formatter.mjs';
import { trackerTextOptions } from './options.mjs';
import { samplePathsOf } from './sample-paths.mjs';
import { soundWriterHasSound } from './sound-writer.mjs';
import { wavFileWrite } from './wav-file.mjs';

// A file that belongs to a text.
export class TextFile {
  // The path beside the text.
  path = null;
  // What is in it.
  bytes = null;

  // Makes it.
  constructor(path, bytes) {
    this.path = path;
    this.bytes = bytes;
  }
}

// A text with its files.
export class TextFiles {
  // The text.
  text = null;
  // The files.
  files = null;

  // Makes it.
  constructor(text, files) {
    this.text = text;
    this.files = files;
  }
}

// Turns a module into a text and WAV files.

// The text and the files; the same module always gives the same bytes. Samples that sound the same share a file.
export function importerToText(m, folder, token) {
  let files = [];
  let known = new Map();
  let paths = new Array(m.samples.length).fill(null);
  for (let i = 0; i < paths.length; i++) {
    checkToken(token);
    let s = m.samples[i];
    paths[i] = '';
    if (!soundWriterHasSound(s)) continue;
    let wav = wavFileWrite(s);
    let hash = hashingHex(wav);
    if (known.has(hash)) {
      paths[i] = known.get(hash);
      continue;
    }

    paths[i] = samplePathsOf(folder, i + 1, paths.length, s.name);
    known.set(hash, paths[i]);
    files.push(new TextFile(paths[i], wav));
  }

  let options = trackerTextOptions({ samplePath: (n) => paths[n - 1], fileForChunks: (name, data) => importerKeep(files, folder, name,
    data) });
  return new TextFiles(formatterFormat(m, options), files);
}

export function importerKeep(files, folder, name, data) {
  let path = (folder.length > 0 ? folder + '/' : '') + name;
  files.push(new TextFile(path, data.slice()));
  return path;
}
