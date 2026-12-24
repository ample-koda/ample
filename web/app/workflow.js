// The workflow of the person who uses this page: which one, and what they changed in it. Kept in the browser like the other settings of the page, never in the song.
// Ask with behaviour('block.open'); follow a change with onBehaviour(). Opus 1 owns this file; see plan/nectar/CONTRACTS.md.
import { BEHAVIOURS, firstValue, knownWorkflow, valueOf, workflowFor } from '../lib/workflow.mjs';

const PERSON = 'ample.workflow', OWN = 'ample.workflow.own', ASKED = 'ample.workflow.asked', PROJECTS = 'ample.workflow.projects';
const read = (key) => { try { return JSON.parse(localStorage.getItem(key) ?? 'null'); } catch { return null; } };
const write = (key, value) => { try { if (value === null) localStorage.removeItem(key); else localStorage.setItem(key, JSON.stringify(value)); } catch { /* storage may be blocked */ } };
// Every project is served on a port of its own, and the settings of a page belong to its port: without this a second new project asks the first question again. A cookie belongs to the
// machine, so it carries the one thing the next project needs: the workflow, or that the question was put aside. Only on this machine, never on a public address.
const COOKIE = 'ample-workflow', LOCAL = ['127.0.0.1', 'localhost', '[::1]'].includes(globalThis.location?.hostname);
const carry = (value) => { if (LOCAL) document.cookie = `${COOKIE}=${value}; path=/; max-age=31536000; SameSite=Strict`; };
if (LOCAL && read(PERSON) === null && read(ASKED) !== true) {
  const kept = document.cookie.split(';').map((pair) => pair.trim().split('=')).find(([name]) => name === COOKIE)?.[1];
  if (kept === 'asked') write(ASKED, true);
  else if (kept === 'ample' || kept === 'nectar') write(PERSON, kept);
}
const listeners = new Set();
let project = null;   // what the open project prefers, or null

const own = () => { const kept = read(OWN); return kept && typeof kept === 'object' && !Array.isArray(kept) ? kept : {}; };
const tell = () => { for (const listener of [...listeners]) listener(); };

/** Whether this person ever chose a workflow. */
export const workflowChosen = () => read(PERSON) !== null;
/** Whether the question of the first start was answered or put aside: it is asked once. */
export const workflowAsked = () => workflowChosen() || read(ASKED) === true;
export function markWorkflowAsked() { write(ASKED, true); if (!workflowChosen()) carry('asked'); }
/** Whether an open project may choose the workflow (on until the person switches it off). */
export const projectsChoose = () => read(PROJECTS) !== false;
export function setProjectsChoose(on) { write(PROJECTS, on ? null : false); tell(); }
/** The person's own workflow, whatever the open project prefers. */
export const personWorkflow = () => knownWorkflow(read(PERSON));
export const projectWorkflow = () => project;
export const workflow = () => workflowFor({ person: read(PERSON), project, projectsChoose: projectsChoose() });
/** What the person changed in the workflow, by behaviour. */
export const ownBehaviours = () => ({ ...own() });
/** The value of a behaviour now, see BEHAVIOURS in web/lib/workflow.mjs. */
export const behaviour = (key) => valueOf(key, workflow(), own());
// what a take does is chosen in the keyboard too: no workflow changes it
const kept = () => { const { 'take.connect': connect } = own(); return connect ? { 'take.connect': connect } : null; };
/** Chooses a workflow. The values a person set themselves go, so that they get the workflow as it is; pass keepOwn to keep them. */
export function chooseWorkflow(id, { keepOwn = false } = {}) { write(PERSON, knownWorkflow(id)); carry(knownWorkflow(id)); if (!keepOwn) write(OWN, kept()); tell(); }
/** Sets one behaviour; null gives the value of the workflow back. */
export function setBehaviour(key, value) {
  if (value !== null && !BEHAVIOURS[key]?.values.includes(value)) throw new RangeError(`${value} is no value of ${key}.`);
  const all = own();
  // a value that the person's workflow and the one that holds now both start with needs no line
  const first = value === firstValue(key, workflow()) && value === firstValue(key, personWorkflow());
  if (value === null || first) delete all[key]; else all[key] = value;
  write(OWN, Object.keys(all).length ? all : null);
  tell();
}
/** Called when a project opens, with the workflow it prefers or null. */
export function setProjectWorkflow(id) { const before = workflow(); project = id ?? null; if (workflow() !== before) tell(); }
/** Runs listener after every change; gives back what ends it. */
export function onBehaviour(listener) { listeners.add(listener); return () => listeners.delete(listener); }
globalThis.addEventListener?.('storage', (event) => { if ([PERSON, OWN, PROJECTS].includes(event.key)) tell(); });
