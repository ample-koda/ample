// Opening a block (issues 7, 21): the one function behind a double click or Enter on a card, a clip, a channel and a row of the structure. What it opens is the choice of the person
// (block.open): its editor, or its line in the source. The </> of a card always goes to the source. Nothing is written in the song.
import { frame } from './phone-frame.js';
import { S, current, flat, notify, select, tplOf } from './store.js';
import { behaviour } from './workflow.js';
import { $, toast } from './ui.js';
import { editorOf } from '../lib/block-editor.mjs';

const nodeOf = (block) => (typeof block === 'string' ? flat().nodes.find((n) => n.id === block) : block);

/** Opens a block (its name or its node) as the person wants it. */
export function openBlock(block) {
  const node = nodeOf(block);
  if (!node || node.proxy) return;
  if (behaviour('block.open') === 'editor' || node.tpl === 'lyrics') openBlockEditor(node); else showBlockSource(node);
}

/** Shows the line of a block in the source, whatever the setting says. */
export function showBlockSource(block) {
  const node = nodeOf(block);
  if (node) import('./source.js').then((m) => m.gotoSource(node)).catch((error) => toast(error.message || String(error)));
}

/** Opens the editor of a block, whatever the setting says; a block without a window is chosen and its values are shown. */
export async function openBlockEditor(block) {
  const node = nodeOf(block);
  if (!node || node.proxy) return;
  if (S.sel !== node.id && current().nodes.some((n) => n.id === node.id)) { select(node.id); notify(); }
  try {
    switch (editorOf(node, tplOf(node))) {
      case 'rack': await (await import('./sequencer.js')).openSequencer(node.id); break;
      case 'tracker': await (await import('./tracker.js')).openTracker(node.id); break;
      case 'roll': {
        const roll = await import('./roll-views.js');
        if (node.tpl === 'midi') roll.openMidiFileRoll(node.id); else await roll.openRoll(node.id);
        break;
      }
      // where a block opens as its editor, a clip of notes opens the same roll as F7; it offers to write a melody or chords out as notes. The melody editor stays in the menu of the clip
      case 'melody': if (behaviour('block.open') === 'editor') await (await import('./roll-views.js')).openRoll(node.id);
      else await (await import('./melody-editor.js')).openMelodyEditor(node.id); break;
      case 'steps': (await import('./patternview.js')).openPatternView(node.id); break;
      case 'lyrics': await (await import('./lyrics.js')).openLyrics(node); break;
      case 'mixer':
        if (frame()) (await import('./nectar-layout.js')).showPart('mixer');   // the place of the mixer on a phone
        else { document.dispatchEvent(new CustomEvent('ample:place')); document.querySelector('#btabs button[data-t="mixer"]:not(.on)')?.click(); }
        (await import('./mixer-view.js')).showStrip(node.id);
        break;
      case 'window':
        (await import('./canvas.js')).openAdvancedFor(node);   // a block that has its window open gets that one in front, never a second one
        break;
      default: showProperties();
    }
  } catch (error) { toast(error.message || String(error)); }
}

/**
 * Chooses a block and brings it into view: its line when the source is open, else its card on the board with its values beside it, and its row in the list
 * that is open at the bottom (Playlist, rack). Where the panels lie over the board (a phone, a narrow window) the values stay closed: they would hide the block.
 */
export async function revealBlock(block) {
  const node = nodeOf(block);
  if (!node) return;
  const { V, setView } = await import('./views.js');
  select(node.id);
  notify();
  if (V.mode === 'src') { showBlockSource(node); return; }
  if (V.mode !== 'blocks' && !setView('blocks')) return;
  if (!('sides' in document.body.dataset)) openProperties();
  (await import('./canvas.js')).focusNode(node);
  document.dispatchEvent(new CustomEvent('ample:reveal', { detail: node.id }));
}

function openProperties() {
  const toggle = $('#tg-right');
  if (toggle?.getAttribute('aria-pressed') === 'false') toggle.click();
}

function showProperties() {
  openProperties();
  const panel = $('#right');
  if (!panel) return;
  panel.scrollTop = 0;
  panel.querySelector('input:not([disabled]), select:not([disabled]), button:not([disabled])')?.focus({ preventScroll: true });
}
