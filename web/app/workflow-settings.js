// "Workflow, layout and keys": the workflow of the person and every part of it on its own. A change works at once and is kept in this browser; the song is never touched.
import { el, THEMES, currentTheme, setTheme } from './ui.js';
import {
  behaviour, chooseWorkflow, onBehaviour, ownBehaviours, personWorkflow, projectsChoose, projectWorkflow, setBehaviour, setProjectsChoose, workflow,
} from './workflow.js';
import { BEHAVIOURS, WORKFLOWS } from '../lib/workflow.mjs';
import { BEHAVIOUR_TEXTS, WORKFLOW_SETTINGS_NOTE, WORKFLOW_TEXTS } from '../lib/workflow-texts.mjs';

export function openWorkflowSettings() {
  document.querySelector('#workflow-settings')?.close();
  const body = el('div', { className: 'tx-body wf-body' });
  const choice = (id, label, values, value, change) => {
    const select = el('select', { id, 'aria-label': label }, values.map(([v, textContent]) => el('option', { value: v, textContent, selected: v === value })));
    select.onchange = () => change(select.value);
    return select;
  };
  const row = (label, control, note, more = []) => el('div', { className: 'wf-row' }, [el('label', { htmlFor: control.id, textContent: label }), control, ...more,
    ...(note ? [el('p', { className: 'note', textContent: note })] : [])]);
  function paint() {
    const focus = document.activeElement?.id, own = ownBehaviours(), titles = WORKFLOWS.map((id) => [id, WORKFLOW_TEXTS[id].title]);
    const theme = choice('wf-theme', 'Theme', THEMES.map((t) => [t.value, t.label]), currentTheme(), setTheme);
    const rows = [row('Theme', theme), row('Workflow', choice('wf-workflow', 'Workflow', titles, personWorkflow(), (id) => chooseWorkflow(id)), WORKFLOW_SETTINGS_NOTE)];
    if (projectWorkflow() && projectsChoose() && workflow() !== personWorkflow()) {
      rows.push(el('p', { className: 'note wf-project', textContent: `This project prefers ${WORKFLOW_TEXTS[workflow()].title}, so AMPLE uses that now.` }));
    }
    const may = el('input', { type: 'checkbox', id: 'wf-projects', checked: projectsChoose(), onchange: () => setProjectsChoose(may.checked) });
    rows.push(row('Projects may choose the workflow', may), el('h4', { textContent: 'Settings of the workflow' }));
    for (const [key, text] of Object.entries(BEHAVIOUR_TEXTS)) {
      if (!BEHAVIOURS[key] || (text.only && text.only !== 'web')) continue;
      const id = `wf-${key.replace('.', '-')}`;
      const back = key in own ? [el('button', { type: 'button', className: 'wf-back', textContent: 'Reset', title: 'Use the value of the workflow', onclick: () => setBehaviour(key, null) })] : [];
      const words = text.web ?? text.values, now = behaviour(key);
      const values = BEHAVIOURS[key].values.filter((value) => !text.web || value in text.web).map((value) => [value, words[value] ?? value]);
      const shown = values.some(([value]) => value === now) ? now : 'pulse';   // fuse, from the Studio: on the web that is the live way
      rows.push(row(text.title, choice(id, text.title, values, shown, (value) => setBehaviour(key, value)), '', back));
    }
    body.replaceChildren(...rows);
    if (focus) document.getElementById(focus)?.focus();
  }
  const close = el('button', { type: 'button', textContent: 'Close', onclick: () => box.close() });
  const keys = el('button', { type: 'button', textContent: 'Keys...', onclick: () => { box.close(); import('./keymap.js').then((m) => m.openSheet()); } });
  const box = el('dialog', { id: 'workflow-settings', className: 'tx-dialog wf-dialog', 'aria-label': 'Workflow, layout and keys' }, [
    el('div', { className: 'tx-head' }, [el('h2', { textContent: 'Workflow, layout and keys' })]), body, el('div', { className: 'tx-foot' }, [keys, close]),
  ]);
  const unlisten = onBehaviour(paint);
  document.addEventListener('ample:theme', paint);   // chosen in the menu meanwhile, or in another tab
  box.addEventListener('close', () => { unlisten(); document.removeEventListener('ample:theme', paint); box.remove(); });
  paint();
  document.body.append(box);
  box.showModal();
}
