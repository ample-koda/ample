// The workflow a project prefers and how it shows many lines (/api/project/settings): read when the project opens, written from the project settings. Never in a song.
import { api } from './api.js';
import { setProjectWorkflow } from './workflow.js';
import { useMany } from '../lib/many-lines.mjs';

/** Reads the preference of the open project; a project that cannot be asked prefers nothing. */
export async function loadProjectWorkflow() {
  let settings = {};
  try { settings = await api.get('/api/project/settings'); } catch { /* the person's own workflow holds */ }
  setProjectWorkflow(settings.workflow ?? null);
  useMany(settings.manyLines, settings.manyLinesFrom);
}
/** Keeps with the project how the Playlist and the mixer show a song with many lines. */
export async function saveManyLines(manyLines, manyLinesFrom) {
  await api.post('/api/project/settings', { manyLines, manyLinesFrom });
  useMany(manyLines, manyLinesFrom);
}
/** Keeps a preference with the project: 'ample', 'nectar', or null for none. */
export async function saveProjectWorkflow(id) {
  await api.post('/api/project/settings', { workflow: id });
  setProjectWorkflow(id);
}
