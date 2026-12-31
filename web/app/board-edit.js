// The board as an editor of edit-acts.js: cut, copy, paste, delete and select all of blocks. The keys, the menu of a block and the Edit menu come here.
// What a copy holds and what a paste makes of it are the rules of the block clipboard, asked of the server (/api/text/blocks); the page writes the answer.
import { $, toast } from './ui.js';
import { api } from './api.js';
import { S, applyText, flat, notify, readOnly, redo, undo } from './store.js';
import { clipboardText, registerEditor, runEdit } from './edit-acts.js';
import { deleteChosenLink, deleteSelected, selectAll } from './canvas.js';
import { songBarNow } from './play-fx.js';
import { documentTarget, sameTarget, staleTargetMessage } from '../lib/edit-target.mjs';

// the copy of this page: the text that went to the clipboard, and the song as it was then.
// unsent: the clipboard of the computer did not get it, so a Paste here takes this copy until something else is copied (in this page or after leaving it).
// It is kept for the tab (sessionStorage), so a Cut whose clipboard failed can still be pasted after a reload. A Cut takes nothing away when neither the
// clipboard of the computer nor the tab holds the copy: what is only in the memory of the page is gone at a reload.
const KEPT = 'ample.board-copy';
let kept = (() => { try { return JSON.parse(sessionStorage.getItem(KEPT) || 'null'); } catch { return null; } })();
// false: the tab does not have this copy (too big, or no storage); the page still has it
function keep(copy) {
  kept = copy;
  try { sessionStorage.setItem(KEPT, JSON.stringify(copy)); return true; } catch { return false; }
}
// a new copy that the tab cannot take must not leave the one before it to come back after a reload
function forget() {
  try { sessionStorage.removeItem(KEPT); } catch { /* no storage: nothing was kept */ }
}
function sent() {
  if (!kept?.unsent) return;
  keep({ ...kept, unsent: false });
}
// copy, cut and paste run one after another: a paste pressed while the server still works out the copy waits for it
let turn = Promise.resolve(), copying = 0;
function inTurn(work) {
  const next = turn.then(work);
  turn = next.catch(() => {});
  return next;
}

const shownDoc = () => (S.moduleStack.length ? S.moduleDoc : S.doc);
// the document an act was asked in, with its text and version then: the answer is written there, and only when it is still that text
const snapshot = (target = documentTarget(S)) => ({ target, version: shownDoc()?.version, text: shownDoc()?.text ?? '' });
const place = (target) => ({ project: target.project, path: target.path });
const plain = (text) => String(text ?? '').replace(/\r\n?/g, '\n');
const chosen = () => {
  const ids = new Set(S.selSet?.size ? S.selSet : S.sel ? [S.sel] : []);
  return flat().nodes.filter((n) => ids.has(n.id) && !n.proxy && !n.isGroup && !n.isMidiEventNode);
};
const broken = () => (S.peek ? 'You are looking at history: nothing can be changed.'
  : readOnly() ? 'The song has errors: the blocks cannot be changed until they are fixed.' : null);
const places = (blocks) => Object.fromEntries(blocks.filter((n) => Number.isFinite(n.x)).map((n) => [n.id, [n.x, n.y]]));
// the server is told the document and the version a paste is made for: a paste that brings files is written there and onto that version, or not at all
const ask = (at, body) => api.post('/api/text/blocks', { module: at.target.kind === 'module', path: at.target.path, baseVersion: at.version, ...body });

// writes what the server worked out, but only into the document it was asked in and onto the version it worked from; one change that Undo takes back
async function write(at, answer) {
  if (!sameTarget(at.target, documentTarget(S))) throw new Error(staleTargetMessage(at.target));
  if (shownDoc()?.version !== at.version || shownDoc()?.text !== at.text) throw new Error('the song changed in the meantime: nothing was changed, try again');
  if (!(await applyText(answer.text, { target: at.target, paste: answer.paste }))) return false;
  if (answer.names && sameTarget(at.target, documentTarget(S))) {
    S.selSet = new Set(answer.names);
    S.sel = answer.names.at(-1);
    notify();
  }
  return true;
}

// target: where the person asked for the paste; a paste that waited for a copy goes there or nowhere
function sourceOf(clipboard, target) {
  if (!sameTarget(target, documentTarget(S))) throw new Error(staleTargetMessage(target));
  const at = snapshot(target), song = at.text, here = place(target);
  // a copy of this page from this project has its song beside it; any other text is read as text from outside
  const mine = kept && kept.project === here.project && plain(clipboard) === plain(kept.clipboard) ? kept : null;
  const from = mine ? { song: mine.song, blocks: mine.blocks, places: mine.places, afterCut: mine.afterCut, same: mine.path === here.path } : undefined;
  return { at, source: { song, text: clipboard, from } };
}

async function paste(clipboard, target) {
  const { at, source } = sourceOf(clipboard, target);
  const answer = await ask(at, { action: 'paste', ...source });
  if (answer.special) { await special(at, source); return; }
  if (await write(at, answer)) toast(answer.message);
}

// the window Paste special: what it shows and what it writes are asked with the same source and the same song, and written there
async function special(at, source) {
  const { askPasteSpecial } = await import('./paste-special.js');
  const blocks = chosen(), onto = blocks.length === 1 ? blocks[0].id : null;
  const choices = await askPasteSpecial({
    song: at.target.path.split('/').pop(), onto, playBar: songBarNow(),
    show: (given) => ask(at, { action: 'special', onto, ...source, choices: given }),
  });
  if (!choices) { toast('Nothing was pasted.'); return; }
  const answer = await ask(at, { action: 'paste', onto, ...source, choices });
  if (await write(at, answer)) toast(answer.message);
}

// the text a Paste takes: what the clipboard gives, unless the last copy of this page never reached the clipboard
const pasted = (given) => (kept?.unsent ? kept.clipboard : given);

/** Duplicate of several blocks: the same paste as Ctrl+V, so the links among them go to the copies. The clipboard keeps what it has. */
export async function duplicateBlocks(blocks) {
  try {
    const at = snapshot(), song = at.text;
    const from = { song, blocks: blocks.map((n) => n.id), places: places(blocks), same: true, duplicate: true };
    const answer = await ask(at, { action: 'paste', song, from });
    if (await write(at, answer)) toast(answer.message);
  } catch (error) { toast(error?.message || String(error)); }
}

// the clipboard is asked at once, with the text still to come: a browser gives it only to the key press or click itself. True when the clipboard has it.
async function toClipboardLater(text) {
  try {
    await navigator.clipboard.write([new ClipboardItem({ 'text/plain': text.then((value) => new Blob([value], { type: 'text/plain' })) })]);
    return true;
  } catch {
    try { await navigator.clipboard.writeText(await text); return true; } catch { return false; }
  }
}

const NOT_SENT = ' The clipboard of the computer could not be written: Paste on this page takes them until something else is copied.';
const PAGE_ONLY = ' The clipboard of the computer could not be written and this tab cannot keep the copy: Paste takes them only until the page is reloaded.';
const NOT_CUT = 'Nothing was cut: the clipboard of the computer could not be written and this tab cannot keep a copy, so the blocks would be gone at a reload.';

// Copy and Cut: the server makes the copy, the clipboard gets it, and only then does a Cut take the blocks away, as one step of Undo
function take(cut) {
  const at = snapshot(), blocks = chosen(), song = at.text;
  const copy = { song, blocks: blocks.map((n) => n.id), places: places(blocks), ...place(at.target) };
  copying++;
  const answered = inTurn(() => ask(at, { action: cut ? 'cut' : 'copy', song, blocks: copy.blocks, places: copy.places }));
  const written = toClipboardLater(answered.then((answer) => answer.clipboard));
  const done = inTurn(async () => {
    const answer = await answered, inClipboard = await written;
    const before = kept;
    const inTab = keep({ ...copy, clipboard: answer.clipboard, unsent: !inClipboard });
    if (!inTab) forget();
    // a refused Cut leaves no copy in the page either: a Paste would put blocks that are still there in a second time
    if (cut && !inClipboard && !inTab) { if (before) keep(before); else kept = null; toast(NOT_CUT); return; }
    if (cut && !(await write(at, answer))) return;
    // when this larger one does not fit, the page goes on with the one the tab has, so a reload changes nothing
    const without = kept;
    if (cut && !keep({ ...without, afterCut: answer.text }) && inTab) kept = without;
    toast(answer.message + (inClipboard ? '' : inTab ? NOT_SENT : PAGE_ONLY));
  });
  return done.finally(() => { copying--; });
}

export function boardWhy(act) {
  if (act === 'selectAll') return null;
  if (act === 'undo' || act === 'redo') return S.peek ? 'You are looking at history: nothing can be changed.' : null;
  if (act === 'paste') return broken();
  if (act === 'delete' && S.selLink) return broken();
  if (!chosen().length) return 'Choose a block first.';
  return act === 'copy' ? null : broken();
}

// the text of the clipboard, or the copy of this page where the browser does not give it
async function clipboardNow() {
  let text;
  if (kept?.unsent) text = kept.clipboard;
  else {
    try { text = await clipboardText(); } catch (error) {
      if (!kept) throw error;
      text = kept.clipboard;
    }
  }
  if (!text.trim()) throw new Error('the clipboard is empty: copy blocks first');
  return text;
}

/** Edit > Paste special and Ctrl+Shift+V. */
export async function pasteSpecial() {
  try {
    const target = documentTarget(S), text = copying ? null : await clipboardNow();
    await inTurn(async () => {
      const { at, source } = sourceOf(text ?? kept?.clipboard ?? '', target);
      await special(at, source);
    });
  } catch (error) { toast(`Paste did not work: ${error?.message || error}`); }
}

async function run(act) {
  if (act === 'selectAll') { selectAll(); return; }
  if (act === 'undo') { await undo(); return; }
  if (act === 'redo') { await redo(); return; }
  if (act === 'copy' || act === 'cut') { await take(act === 'cut'); return; }
  // the paste goes into the document it was asked in, also when it waits for a copy that is still on its way
  const target = documentTarget(S);
  if (act === 'paste' && copying) { await inTurn(() => paste(kept?.clipboard ?? '', target)); return; }
  if (act === 'paste') {
    const text = await clipboardNow();
    await inTurn(() => paste(text, target));
    return;
  }
  if (S.selLink) { await deleteChosenLink(); return; }
  await deleteSelected(false);
}

const board = { rank: -1, owns: () => $('#vs-blocks')?.classList.contains('on') && !document.querySelector('dialog:modal'), why: boardWhy, run };

const typing = (target) => Boolean(target.closest?.('input, textarea, select, [contenteditable="true"], .cm-editor, dialog, [role="dialog"]'));
// the keys and the paste of the browser are the board's when nothing else wants them
const boardTakes = (target) => board.owns() && !typing(target) && !target.closest?.('#b-playlist, .pl-scroll, #keys-dock')
  && !String(getSelection() ?? '');

export function initBoardEdit() {
  registerEditor(board);
  // a copy that did not reach the clipboard gives way once something else may be on it: a copy in the page, or the page left for another program
  addEventListener('copy', sent, true);
  addEventListener('cut', sent, true);
  addEventListener('blur', (event) => { if (event.target === window) sent(); });
  addEventListener('keydown', (event) => {
    if (event.defaultPrevented || !(event.ctrlKey || event.metaKey) || event.altKey || !boardTakes(event.target)) return;
    if (event.shiftKey) {
      if (event.key.toLowerCase() !== 'v') return;
      event.preventDefault();
      const why = boardWhy('paste');
      if (why) toast(why);
      else pasteSpecial();
      return;
    }
    const act = { x: 'cut', c: 'copy' }[event.key.toLowerCase()];
    if (!act) return;
    event.preventDefault();
    runEdit(act, $('#cv'));
  });
  // Ctrl+V comes as the browser's paste event, which gives the text without asking for the clipboard
  addEventListener('paste', (event) => {
    if (event.defaultPrevented || !boardTakes(event.target)) return;
    // during a copy the clipboard does not have it yet: that paste takes the copy when it is there
    const given = copying ? '' : pasted(event.clipboardData?.getData('text/plain'));
    if (!given && !kept && !copying) return;
    event.preventDefault();
    const why = boardWhy('paste');
    if (why) { toast(why); return; }
    const target = documentTarget(S);
    inTurn(() => paste(given || kept?.clipboard || '', target)).catch((error) => toast(`Paste did not work: ${error?.message || error}`));
  });
}
