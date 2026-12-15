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
