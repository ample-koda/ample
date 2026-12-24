// The paths of a tracker: always with /, relative to the project. The twin of src/Ample.Audio/Tracker/TrackerPaths.cs.

/** The folder of a file; empty for the project itself. */
export function folderOf(path) {
  const slashed = path.replaceAll('\\', '/'), slash = slashed.lastIndexOf('/');
  return slash < 0 ? '' : slashed.slice(0, slash);
}

/** A path below a folder with . and .. worked out; null when it would leave the project. */
export function beside(folder, path) {
  const slashed = path.replaceAll('\\', '/');
  if (slashed.startsWith('/') || slashed.includes(':')) return null;
  const parts = [];
  for (const part of `${folder.replaceAll('\\', '/')}/${slashed}`.split('/')) {
    if (part === '' || part === '.') continue;
    if (part !== '..') parts.push(part);
    else if (parts.length === 0) return null;
    else parts.pop();
  }
  return parts.length === 0 ? null : parts.join('/');
}

/** The folder with the outside samples when a block names none: the name of the file with -samples behind it. */
export function samplesOf(file) {
  const slashed = file.replaceAll('\\', '/'), dot = slashed.lastIndexOf('.');
  return `${dot > slashed.lastIndexOf('/') ? slashed.slice(0, dot) : slashed}-samples`;
}

/** A name for a file from any text: letters, digits, - and _, never empty, at most 60 characters (TrackerNewFiles.SafeStem). */
export const safeStem = (name) => name.replace(/[^A-Za-z0-9_-]/g, '-').replace(/^-+|-+$/g, '').replace(/-{2,}/g, '-').slice(0, 60).replace(/-+$/, '') || 'file';
