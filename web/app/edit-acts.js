// Edit: Cut, Copy, Paste, Delete, Select all, Undo and Redo go to the editor that is in use, by this one way (EditFocus of Serendipity). The shortcuts,
// the context menus and the Edit menu all call the same functions of the editor; an editor that cannot do an act says why, and nothing else is done.
import { toast } from './ui.js';

export const EDIT_ACTS = Object.freeze(['cut', 'copy', 'paste', 'delete', 'selectAll', 'undo', 'redo']);
const WORDS = { cut: 'Cut', copy: 'Copy', paste: 'Paste', delete: 'Delete', selectAll: 'Select all', undo: 'Undo', redo: 'Redo' };
const editors = [];
let last = null;

/**
 * An editor says what is its own (`owns(node)`), why an act is not possible now (`why(act, node)`, null when it is) and does it (`run(act, node)`).
 * The higher `rank` is asked first, and of equals the later one. Gives back what ends it.
 */
export function registerEditor(editor) {
  editors.push(editor);
  return () => { const i = editors.indexOf(editor); if (i >= 0) editors.splice(i, 1); };
}

const inMenu = (node) => Boolean(node?.closest?.('#menu, #menubar, .flyout, #more-popup'));
// the editor or the board as a whole where their insides are drawn again: an inner part can be gone by the time the menu asks
// (a field in a panel of the editor, Find or Replace, is itself)
const lasting = (node) => (node.closest?.('.cm-panels') ? node : node.closest?.('.cm-editor, #cv') ?? node);
const note = (event) => { if (!inMenu(event.target)) last = lasting(event.target); };
addEventListener('focusin', note, true);
addEventListener('pointerdown', note, true);

/** Where the keys are, or were before a menu took them. */
export function editNode() {
  const now = document.activeElement;
  const node = now && now !== document.body && !inMenu(now) ? now : last;
  return node?.isConnected && node.getClientRects?.().length ? node : document.body;
}

const nothing = (act) => `There is nothing here to ${WORDS[act].toLowerCase()}.`;
const editorAt = (node) => [...editors].reverse().sort((a, b) => (b.rank ?? 0) - (a.rank ?? 0)).find((e) => e.owns(node));

export function editWhy(act, node = editNode()) {
  const editor = editorAt(node);
  return editor ? editor.why(act, node) : nothing(act);
}

export async function runEdit(act, node = editNode()) {
  const editor = editorAt(node), why = editor ? editor.why(act, node) : nothing(act);
  if (why) { toast(why); return false; }
  node.focus?.({ preventScroll: true });
  try { await editor.run(act, node); } catch (error) { toast(`${WORDS[act]} did not work: ${error?.message || error}`); return false; }
  return true;
}

/** A copy of blocks has a first line that only says which copy it is (for a paste on the board): it is no part of the song. */
export const withoutCopyId = (text) => text.replace(/^# ample-copy [0-9a-f]{32}\r?\n/, '');

export async function clipboardText() {
  try { return await navigator.clipboard.readText(); } catch { throw new Error('the browser does not give this page the clipboard: press Ctrl+V'); }
}
export async function toClipboard(text) {
  try { await navigator.clipboard.writeText(text); } catch { throw new Error('the browser does not give this page the clipboard: press Ctrl+C'); }
}

// ---- the text fields of the page -----------------------------------------------------------------------------------------------------------------------------
const FIELD = 'textarea, input:not([type=range]):not([type=checkbox]):not([type=radio]):not([type=button]):not([type=color]):not([type=file])';
// the source text itself is not a field (its editor is source.js); Find and Replace of that editor are
const fieldOf = (node) => (node.closest?.('#se-ta') ? null : node.closest?.(FIELD));

registerEditor({
  rank: 3,
  owns: (node) => Boolean(fieldOf(node)),
  why(act, node) {
    const field = fieldOf(node);
    if ((field.readOnly || field.disabled) && ['cut', 'paste', 'delete'].includes(act)) return 'This field cannot be changed.';
    if (['cut', 'copy', 'delete'].includes(act) && field.selectionStart === field.selectionEnd) return 'Select some text first.';
    return null;
  },
  async run(act, node) {
    const field = fieldOf(node);
    if (act === 'selectAll') { field.select(); return; }
    if (act === 'undo' || act === 'redo') { document.execCommand(act); return; }
    const [start, end] = [field.selectionStart, field.selectionEnd], before = field.value, chosen = before.slice(start ?? 0, end ?? 0);
    if (act === 'copy' || act === 'cut') await toClipboard(chosen);
    const text = act === 'paste' ? await clipboardText() : '';
    if (act === 'copy') return;
    if (!field.isConnected || field.readOnly || field.value !== before || field.selectionStart !== start || field.selectionEnd !== end) {
      throw new Error('the field changed meanwhile, so nothing was changed');
    }
    if (start === null) { document.execCommand('insertText', false, text); return; }   // a number or e-mail field has no selection to write in
    field.setRangeText(text, start, end, 'end');
    field.dispatchEvent(new Event('input', { bubbles: true }));
  },
});

// ---- a window or a view with keys of its own and no editor registered: a true reason, never an act on the blocks behind it -------------------------------
const OTHER = 'dialog, [role="dialog"], #sq, #tk, #pat, #ly, #lb, #bm, #nectar-work, #keys-dock';
registerEditor({
  rank: 0,
  owns: (node) => Boolean(node.closest?.(OTHER)),
  why: (act) => (act === 'undo' || act === 'redo' ? null : `${WORDS[act]} is not available in this window.`),
  run: async (act) => { const store = await import('./store.js'); await store[act](); },
});
