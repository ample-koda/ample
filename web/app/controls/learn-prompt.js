// The steps of MIDI Learn in words, with the button each step needs (M25, contract part 9). The web version of LearnPrompt. @ample:midi-learn
import { el } from '../ui.js';
import { inlineMessage } from './inline-message.js';

const CANCEL = ['info', 'Cancel', 'cancel'];   // the kind of the message, the words of its button and what that does
const BUTTONS = { waiting: CANCEL, heard: CANCEL, conflict: ['warning', 'Replace', 'replace'], assigned: ['done', 'Undo', 'undo'], cancelled: ['info', null, null] };
/** learnPrompt({ replace, cancel, undo }): an element at the foot of the page with show(flow) and ask(text, cancel). */
export function learnPrompt(acts) {
  const message = inlineMessage(), element = el('div', { className: 'mc-learn', hidden: true }, [message]);
  const place = () => {
    const home = [...document.querySelectorAll('dialog[open]')].reverse().find((dialog) => dialog.matches(':modal')) ?? document.body;   // outside a modal dialog everything is inert
    if (element.parentElement !== home) home.append(element);
  };
  element.show = (flow) => {
    const step = BUTTONS[flow.phase];
    element.hidden = !step;
    if (!step) { message.clear(); return; }
    place();
    message.show(step[0], flow.text, { action: step[1], act: acts[step[2]] });
    if (flow.phase === 'conflict') message.append(el('button', { type: 'button', className: 'mc-button', textContent: 'Cancel', onclick: acts.cancel }));
  };
  /** A question before the first step. */
  element.ask = (text, cancel) => { element.hidden = false; place(); message.show('info', text, { action: 'Cancel', act: cancel }); };
  return element;
}
