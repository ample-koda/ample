// Security finding SA-05: folders outside the project that its storage options name. A project can come from someone else, so the person decides once, on this
// computer: use the folder, use another one in its place (a project made on another setup), or keep everything inside the project.

import { api } from './api.js';
import { el, toast } from './ui.js';

const PURPOSE = { takes: 'Takes', archive: 'Archive', extra: 'Extra room for takes', moving: 'Unfinished move', own: "The project's own folder" };
const failure = (error) => `${error.code ? `${error.code}: ` : ''}${error.message}`;

/** What is known about a folder without looking at a network one: the text of its mark and how serious it is. */
export function folderState(folder) {
  if (folder.refused) return { text: folder.network ? 'On another computer' : 'Cannot be used', kind: 'bad' };
  if (folder.network) return { text: 'On another computer', kind: 'bad' };
  return folder.exists ? { text: 'On this computer', kind: 'ok' } : { text: 'Not on this computer', kind: 'warn' };
}

/** The three answers for a folder, each with what it means; a disabled one says why. */
export function folderAnswers(folder) {
  const archiveOnly = folder.for.every((use) => use === 'archive');
  const signIn = 'AMPLE has not opened it. Opening it signs you in on that computer, so only do this when you know it.';
  const missing = 'It is not there now. Choose this when it is on a drive you still connect.';
  const known = 'Only choose this when you know this folder.';
  let accept = known;
  if (folder.refused) accept = `Not possible: it ${folder.refused}.`;
  else if (folder.network) accept = signIn;
  else if (!folder.exists) accept = missing;
  if (folder.for.includes('own')) {
    return [
      { use: 'project', label: 'Do not use this link', note: 'AMPLE does not open the project. Remove the link and it makes a folder of its own there.' },
      { use: 'accept', label: 'Use this folder', note: folder.refused || folder.network ? accept : 'Only choose this when you made the link yourself.', disabled: Boolean(folder.refused) },
    ];
  }

  return [
    archiveOnly
      ? { use: 'project', label: 'Do not archive', note: 'A clean-up then deletes what it frees.' }
      : { use: 'project', label: 'Keep the takes in the project', note: 'Safe for a project from someone else. What is missing renders again.' },
    { use: 'replace', label: 'Use another folder', note: 'For example your own drive, when this project was made on another computer.' },
    { use: 'accept', label: 'Use this folder', note: accept, disabled: Boolean(folder.refused) },
  ];
}

function folderCard(folder, index) {
  const state = folderState(folder);
  const chosen = folder.use === 'pending' ? 'project' : folder.use;
  const target = el('input', {
    type: 'text',
    className: 'fc-target',
    value: folder.use === 'replace' ? folder.target : '',
    placeholder: 'The whole path of the folder',
    spellcheck: false,
    'aria-label': `Folder to use in place of ${folder.shown}`,
  });
  const error = el('p', { className: 'fc-error', role: 'alert', hidden: true });
  const radios = [];
  const rows = folderAnswers(folder).map((answer) => {
    const radio = el('input', { type: 'radio', name: `fc-${index}`, value: answer.use, checked: answer.use === chosen, disabled: Boolean(answer.disabled) });
    radios.push(radio);
    const words = el('span', { className: 'fc-words' }, [
      el('span', { className: 'fc-label', textContent: answer.label }),
      el('span', { className: 'fc-note', textContent: answer.note }),
    ]);
    return el('label', { className: `fc-answer${answer.disabled ? ' off' : ''}` }, [radio, words]);
  });
  const picked = () => radios.find((radio) => radio.checked).value;
  const show = () => { target.hidden = picked() !== 'replace'; error.hidden = true; };
  radios.forEach((radio) => radio.addEventListener('change', () => { show(); if (radio.value === 'replace') target.focus(); }));
  const marks = [
    ...folder.for.map((use) => el('span', { className: 'fc-chip', textContent: PURPOSE[use] ?? use })),
    el('span', { className: `fc-chip ${state.kind}`, textContent: state.text }),
  ];
  const card = el('fieldset', { className: 'fc-card' }, [
    el('legend', { className: 'fc-path', textContent: folder.shown }),
    ...(folder.leadsShown ? [el('p', { className: 'fc-note fc-leads', textContent: `Link to ${folder.leadsShown}` })] : []),
    el('div', { className: 'fc-chips' }, marks),
    el('div', { className: 'fc-answers' }, [rows[0], rows[1], target, error, ...rows.slice(2)]),
  ]);
  show();
  return {
    card,
    /** The answer to send, or null (with the reason in the card) when the other folder is not filled in. */
    choice() {
      const use = picked();
      if (use !== 'replace') return { path: folder.path, use };
      if (target.value.trim()) return { path: folder.path, use, target: target.value.trim() };
      error.textContent = 'Fill in the folder to use.';
      error.hidden = false;
      target.focus();
      return null;
    },
  };
}

/** Shows the folders with an answer for each; true when the answers were kept. */
export function openStorageFolders(folders) {
  return new Promise((resolve) => {
    const cards = folders.map(folderCard);
    const asking = folders.some((folder) => folder.use === 'pending');
    const problem = el('p', { className: 'fc-error', role: 'alert', hidden: true });
    const later = el('button', { type: 'button', textContent: asking ? 'Decide later' : 'Cancel' });
    const save = el('button', { type: 'button', className: 'primary', textContent: 'Save' });
    const many = folders.length > 1;
    const dialog = el('dialog', { className: 'folder-consent', 'aria-labelledby': 'fc-title', 'aria-describedby': 'fc-text' }, [
      el('h3', { id: 'fc-title', textContent: many ? 'This project uses folders outside it' : 'This project uses a folder outside it' }),
      el('p', {
        id: 'fc-text',
        textContent: `AMPLE reads and writes nothing there until you say so. Your answer${many ? 's stay' : ' stays'} on this computer; change ${many ? 'them' : 'it'} later under Projects, Storage.`,
      }),
      el('div', { className: 'fc-list' }, cards.map((entry) => entry.card)),
      problem,
      el('div', { className: 'fc-buttons' }, [later, save]),
    ]);
    let kept = false;
    later.onclick = () => dialog.close();
    save.onclick = async () => {
      const choices = cards.map((entry) => entry.choice());
      if (choices.includes(null)) return;
      save.disabled = true;
      try {
        await api.post('/api/storage/folders', { choices });
        kept = true;
        dialog.close();
      } catch (error) {
        problem.textContent = failure(error);
        problem.hidden = false;
      } finally {
        save.disabled = false;
      }
    };
    dialog.onclose = () => { dialog.remove(); resolve(kept); };
    document.body.append(dialog);
    dialog.showModal();
  });
}

/** Asks when the project opens, only about folders nobody decided about yet. */
export async function askStorageFolders() {
  let view;
  try { view = await api.get('/api/storage/folders'); } catch { return; }   // the public Remix has no such route and no such folders
  if (!view.pending) return;
  const kept = await openStorageFolders(view.folders.filter((folder) => folder.use === 'pending'));
  toast(kept ? 'Your folders are saved for this computer.' : 'Not decided: the takes stay in the project.');
}

/** The part of the Storage page that shows the decisions and lets the person change them; nothing when the project stays inside itself. */
export async function foldersSection(body, changed) {
  let view;
  try { view = await api.get('/api/storage/folders'); } catch { return; }
  if (!view.folders.length) return;
  const said = (folder) => ({
    pending: 'not decided, so not used',
    accept: 'used',
    replace: `replaced by ${folder.target}`,
    project: 'not used',
  }[folder.use]);
  body.append(
    el('h4', { textContent: 'Folders outside the project', style: 'padding:0;margin:18px 0 4px' }),
    ...view.folders.map((folder) => el('p', { className: 'note st-folder', textContent: `${folder.shown}${folder.leadsShown ? ` (a link to ${folder.leadsShown})` : ''}: ${said(folder)}` })),
    el('button', {
      id: 'st-folders',
      type: 'button',
      textContent: 'Change…',
      onclick: async () => { if (await openStorageFolders(view.folders)) await changed(); },
    }),
  );
}
