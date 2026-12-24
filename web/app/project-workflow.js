// The workflow a project prefers (settings.workflow of the project, /api/project/settings): read when the project opens, written from the project settings. Never in a song.
import { api } from './api.js';
import { setProjectWorkflow } from './workflow.js';

/** Reads the preference of the open project; a project that cannot be asked prefers nothing. */
export async function loadProjectWorkflow() {
  let id = null;
  try { id = (await api.get('/api/project/settings')).workflow ?? null; } catch { /* the person's own workflow holds */ }
  setProjectWorkflow(id);
}
/** Keeps a preference with the project: 'ample', 'nectar', or null for none. */
export async function saveProjectWorkflow(id) {
  await api.post('/api/project/settings', { workflow: id });
  setProjectWorkflow(id);
}
