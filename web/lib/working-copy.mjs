// The working copy of a text file that is not a song (PUT /api/wc, #2729): the server takes a write only for the version the caller read, as for a song, and
// refuses an older one with AMP5280. The caller reads the version of the copy first and sends it back with the text.

/**
 * Sets the working copy of a file for the version that was just read.
 * @param {{get: Function, put: Function}} api The API client.
 * @param {string} path The file.
 * @param {string} text The new working text.
 * @returns {Promise<object>} The answer of the server (path, version, dirty, saved); a stale write rejects with the AMP5280 error of the client.
 */
export async function putWorkingCopy(api, path, text) {
  const read = await api.get(`/api/wc?path=${encodeURIComponent(path)}`);
  return api.put('/api/wc', { path, text, baseVersion: read.version });
}

/**
 * Makes unsaved text that came back in this browser the working copy of its file, but only of the text of the file that it was typed over: a newer file is asked about first.
 * A copy with other unsaved text stays as it is: that is the work of another window, unless it is the very version that this draft made of an earlier text.
 * @param {{get: Function, put: Function}} api The API client.
 * @param {string} path The file.
 * @param {string} text The text that came back.
 * @param {string} base The text of the file that it was typed over.
 * @param {number|null} mine The version of the working copy that this draft made before, or null.
 * @returns {Promise<{ made: number|null, holds: boolean, newer: boolean }>} made: the version of the working copy that this draft made, or null when the copy is not its own;
 *   holds: the working copy holds this text, whoever made it; newer: the file holds another text than the draft was typed over.
 */
export async function bringBackWorkingCopy(api, path, text, base, mine) {
  const read = await api.get(`/api/wc?path=${encodeURIComponent(path)}`);
  if (!read.dirty && read.text !== base) return { made: null, holds: false, newer: true };
  // the same text is no sign of who made it: only the version is
  const own = read.dirty && mine !== null && read.version === mine;
  if (read.dirty && read.text === text && !own) return { made: null, holds: true, newer: false };
  if (read.dirty && !own) return { made: null, holds: false, newer: false };
  // fileText: the server looks at the file itself, under the lock of the write. A copy with unsaved text says nothing about a newer file, and one can come in after the reading
  try { return { made: (await api.put('/api/wc', { path, text, baseVersion: read.version, fileText: base })).version, holds: true, newer: false }; } catch (error) {
    if (error.code !== 'AMP5280') throw error;
    const now = await api.get(`/api/file?path=${encodeURIComponent(path)}`);
    return { made: null, holds: false, newer: now.text !== base };   // the file was saved, or another window wrote the copy, between the reading and the writing
  }
}

// the version of an empty text (SHA-256 of nothing): for PUT /api/file it stands for "there is no file, or an empty one"
const NOTHING = 'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855';

/**
 * Makes a file of the project that was not there when the list was read. A file that was made since, with a text, is not emptied: the server refuses (AMP5280).
 * @param {{put: Function}} api The API client.
 * @param {string} path The file.
 * @returns {Promise<object>} The answer of the server.
 */
export function makeEmptyFile(api, path) {
  return api.put('/api/file', { path, text: '', baseVersion: NOTHING });
}
