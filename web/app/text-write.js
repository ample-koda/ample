// Writes a text file of the project from an editor (the Source editor, the lyrics editor) without writing over a text that came there since the editor read it: another window, another
// program or the assistant. The write says which version it was made for; the server refuses it for another one (AMP5280), and then the person chooses.
import { api } from './api.js';
import { resolveTypedConflict } from './typed-conflict.js';

/** The version (the SHA-256 of the text) of a file that is not there. */
const NO_FILE = 'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855';

/** The text of a file and its version now; a file that is not there reads as an empty one. */
export async function readText(path) {
  const read = await api.get(`/api/file?path=${encodeURIComponent(path)}&optional=1`);
  return { text: read.text ?? '', version: read.version || NO_FILE };
}

/**
 * @param {{ path: string, text: string, base: string, version: string|null }} work base: the text the editor started from; version: the version of that text, or null when the file may have
 *   changed since already (a draft that came back): then the file is compared with the base first
 * @returns {Promise<{ choice: 'written'|'other'|'cancel', text?: string, version?: string }>} written: this text is in the file (with the other changes when both are kept); other: the file
 *   stays as it is, and this is its text
 */
export async function writeText({ path, text, base, version }) {
  for (;;) {
    if (version) {
      try { return { choice: 'written', text, version: (await api.put('/api/file', { path, text, baseVersion: version })).version }; } catch (error) { if (error.code !== 'AMP5280') throw error; }
    }
    const now = await readText(path);
    if (now.text !== base && now.text !== text) {
      const answer = await resolveTypedConflict(base, text, now.text, path);
      if (answer.choice === 'cancel') return { choice: 'cancel' };
      if (answer.choice === 'song') return { choice: 'other', ...now };
      if (answer.choice === 'merge') text = answer.text;
    }
    // what is in the file now was seen by the person: the write is for that text, and one that changes it once more is asked about again
    ({ text: base, version } = now);
  }
}
