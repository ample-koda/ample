// Security finding 81: what a project asks of this machine for its AI plugins (programs, folders, servers) is approved once by the person.
// @ample:plugin-approvals

import { api } from './api.js';
import { ask, toast } from './ui.js';

export async function askPluginApprovals() {
  let pending = [];
  try { pending = (await api.get('/api/plugins/approvals')).pending || []; } catch { return; }   // a server without plugins has nothing to ask
  for (const item of pending) {
    const yes = await ask('This project wants to start programs', `${item.text}\nOnly say yes when you know this project and these programs.`,
      [{ label: 'Not now', value: false, primary: true }, { label: 'Allow on this computer', value: true }]);
    if (yes) {
      try { await api.post('/api/plugins/approvals', { plugin: item.plugin, hash: item.hash }); } catch (error) { toast(error.message); }
    }
  }
}
