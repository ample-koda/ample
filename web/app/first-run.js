// The first start of a new project (issue 26): one question, "How do you like to work?", and only when the person never answered it. Every other setting of the project keeps its
// default and stays under Projects, Project settings. A project from before this question goes on as it was, with one line that says the choice exists. @ample:first-run
import { api } from './api.js';
import { el, toast } from './ui.js';
import { behaviour, chooseWorkflow, markWorkflowAsked, workflowAsked } from './workflow.js';
import { WORKFLOW_NOTE, WORKFLOW_TEXTS } from '../lib/workflow-texts.mjs';

/** What the project still has to do, or null when it cannot be read (then the studio just goes on). */
export async function firstRunState() {
  try { return await api.get('/api/project/first-run'); } catch { return null; }
}

const picture = (inside) => `<svg viewBox="0 0 160 72" width="160" height="72" aria-hidden="true">${inside}</svg>`;
const steps = Array.from({ length: 4 }, (_, row) => Array.from({ length: 16 }, (_, i) => {
  const on = [[0, 4, 8, 12], [4, 12], [2, 6, 10, 14], [4, 12]][row].includes(i);
  return `<rect x="${14 + (i * 9)}" y="${6 + (row * 16)}" width="7" height="12" rx="2" class="${on ? 'on' : Math.floor(i / 4) % 2 ? 'b' : 'a'}"/>`;
}).join('')).join('');
const blocks = [[8, 10], [8, 44], [66, 27], [122, 27]].map(([x, y]) => `<rect x="${x}" y="${y}" width="32" height="18" rx="4" class="b"/>`).join('');
const PICTURES = {
  ample: picture(`<path d="M40 19 C54 19 52 36 66 36 M40 53 C54 53 52 36 66 36 M98 36 H122" class="line"/>${blocks}`),
  nectar: picture(steps),
};
const ORDER = ['ample', 'nectar'];

/**
 * Asks the question over the studio and gives { chosen }: 'ample', 'nectar', or null for "Not now" (which keeps AMPLE and does not ask again). Arrows choose a card, Enter starts,
 * a double click chooses and starts, Esc is "Not now".
 */
export function askWorkflow() {
  return new Promise((resolve) => {
    let at = -1;   // no card is chosen beforehand
    const card = (id, i) => {
      const { title, line } = WORKFLOW_TEXTS[id];
      const node = el('button', { type: 'button', className: 'fr-card', id: `fr-card-${id}`, role: 'radio', 'aria-checked': 'false', tabIndex: i === 0 ? 0 : -1 });
      node.innerHTML = PICTURES[id];
      node.append(el('b', { textContent: title }), el('span', { textContent: line }));
      node.onclick = () => pick(i);
      node.ondblclick = () => { pick(i); done(id); };
      return node;
    };
    const cards = ORDER.map(card);
    const start = el('button', { id: 'fr-start', type: 'button', className: 'primary', textContent: 'Start', disabled: true, onclick: () => done(ORDER[at]) });
    const later = el('button', { id: 'fr-skip', type: 'button', textContent: 'Not now', title: 'Uses AMPLE. You can switch later under Workflow, layout and keys', onclick: () => done(null) });
    const group = el('div', { className: 'fr-cards', role: 'radiogroup', 'aria-labelledby': 'fr-title' }, cards);
    const host = el('div', { id: 'fr', className: 'fr-one', role: 'dialog', 'aria-modal': 'true', 'aria-labelledby': 'fr-title' }, [el('div', { className: 'fr-page' }, [
      el('h2', { id: 'fr-title', textContent: 'How do you like to work?' }),
      group, el('p', { className: 'note', textContent: WORKFLOW_NOTE }), el('div', { className: 'fr-foot' }, [el('span', { className: 'sp' }), later, start]),
    ])]);
    function pick(i) {
      at = i;
      cards.forEach((node, k) => { node.classList.toggle('on', k === i); node.setAttribute('aria-checked', String(k === i)); node.tabIndex = k === i ? 0 : -1; });
      start.disabled = false;
      cards[i].focus();
    }
    const behind = [...document.body.children].filter((node) => node.tagName !== 'SCRIPT' && node.tagName !== 'DIALOG' && node.id !== 'toast');
    behind.forEach((node) => { node.inert = true; });   // nothing behind the question can be used while it is open
    function done(chosen) {
      host.remove();
      behind.forEach((node) => { node.inert = false; });
      document.body.classList.remove('fr-open');
      resolve({ chosen });
    }
    host.addEventListener('keydown', (event) => {
      const step = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[event.key];
      if (step) pick(at < 0 ? (step > 0 ? 0 : cards.length - 1) : (at + step + cards.length) % cards.length);
      else if (event.key === 'Escape') done(null);
      else if (event.key === 'Enter' && at >= 0 && event.target !== later) done(ORDER[at]);
      else return;
      event.preventDefault();
      event.stopPropagation();
    });
    document.body.append(host);
    document.body.classList.add('fr-open');
    cards[0].focus({ preventScroll: true });
  });
}

/** Walks through the first start of the project: { open, play } says what the studio opens then. `ask` is replaced in a test. */
export async function firstStart(state, ask = askWorkflow) {
  if (state.origin === 'new' && !workflowAsked()) {
    const { chosen } = await ask();
    markWorkflowAsked();
    if (chosen) chooseWorkflow(chosen);
  }
  const start = state.origin === 'new' && behaviour('song.template') === 'beat' ? 'beat' : 'demo';
  const result = await api.post('/api/project/first-run/complete', { start });
  if (state.origin !== 'new' && !workflowAsked()) {
    markWorkflowAsked();   // said once, and never as a question: a project that was there keeps its look
    toast('You can also work with a channel rack, a playlist and a mixer. Choose Nectar under Workflow, layout and keys.');
  }
  return { open: result.open || null, play: !!result.play };
}
