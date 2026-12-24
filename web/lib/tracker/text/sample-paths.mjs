// The twin of src/Ample.Tracker/Text/SamplePaths.cs: the same names, the same order of work, the same bits.
import { numText } from '../foundations/num.mjs';

// What a path in a tracker text may be, and the paths that an import makes.

// What is wrong with a path; empty when it may be used.
export function samplePathsWrong(path) {
  if (path.length === 0) return 'The path of a file is empty.';
  if (path.length > 1000) return 'The path of a file is too long.';
  if (path[0] === '/' || path.indexOf('\\') >= 0 || path.indexOf(':') >= 0) {
    return `${path}: a path is relative to this text, with / between the folders, and has no drive.`;
  }

  for (const part of path.split('/')) {
    if (part === '..' || part === '.'
      || part.length === 0) return `${path}: a path stays inside the folder of this text, without . or .. in it.`;
    for (let i = 0; i < part.length; i++) {
      if (part[i] < ' ') return 'The path of a file has a character that no file name can have.';
    }
  }

  return '';
}

// A name that every system can have for a file: a to z, digits and hyphens.
export function samplePathsSafe(name) {
  let safe = [];
  let low = name.toLowerCase();
  let gap = false;
  for (let i = 0; i < low.length && safe.length < 40; i++) {
    let c = low[i];
    let good = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
    if (good && gap && safe.length > 0) safe.push('-');
    if (good) safe.push(c);
    gap = !good;
  }

  let text = safe.join('');
  return text.length === 0 ? 'sample' : text.length > 40 ? text.slice(0, 40) : text;
}

// The path of a sample in a folder: its number with zeros to the width of the count, and its name.
export function samplePathsOf(folder, number, count, name) {
  let width = Math.max(2, numText(count).length);
  return `${(folder.length > 0 ? folder + '/' : '')}${numText(number).padStart(width, '0')}-${samplePathsSafe(name)}.wav`;
}
