// The tooltip of the source editor for what is under the pointer: the signature of a helper or a built-in, its doc comment and the notes of its parameters. The text is the markdown that the
// language server gives for a hover (or the same text built in the browser when the server cannot be reached). @ample:doc-tip

import { markdownBlocks } from '../lib/doc-comments.mjs';
import { detailsView, hoverDetailsDelay, placePopup, stopValuePlay } from './value-details.js';

let tip = null, anchorShown = null, detailsTimer = 0, closeTimer = 0, grow = null;
const CLOSE_MS = 250;

// the pointer went into the popup: it stays, and the details show at once
function makeTip() {
  tip = document.createElement('div');
  tip.id = 'se-doctip';
  tip.setAttribute('role', 'tooltip');
  tip.addEventListener('mouseenter', () => { clearTimeout(closeTimer); growNow(); });
  tip.addEventListener('mouseleave', () => hideDocTipSoon());
  document.body.append(tip);
}

function growNow() {
  clearTimeout(detailsTimer);
  const make = grow;
  grow = null;
  if (!make || !tip) return;
  tip.replaceChildren(make());
  tip.classList.add('dt-grown');
  if (anchorShown) placePopup(tip, anchorShown);
}

const piece = (part) => {
  if (part.code) { const c = document.createElement('code'); c.textContent = part.text; return c; }
  if (part.bold) { const b = document.createElement('b'); b.textContent = part.text; return b; }
  return document.createTextNode(part.text);
};

/**
 * Shows the tooltip with the markdown for a token: anchor { line: { top, bottom }, token: { left, right, top, bottom } } in window coordinates (a point
 * (x, y) stands for the token when there is no anchor). It goes below the line, else above, else the side with more room, capped; never over them (tip-place.mjs).
 * details: { detail (value-hover.mjs), audition } grows the tip into the details after the delay of the setting, or at once when the pointer goes in.
 */
export function showDocTip(markdown, x, y, { anchor = null, details = null } = {}) {
  if (!tip) makeTip();
  clearTimeout(closeTimer);
  clearTimeout(detailsTimer);
  stopValuePlay();
  tip.classList.remove('dt-grown');
  grow = details ? () => detailsView(details.detail, details.audition) : null;
  // what kind of thing it is (helper (pure), dynamic helper, constant, type alias, Built in.) is a badge at the top right, not a line at the bottom
  const blocks = markdownBlocks(markdown);
  const kindAt = blocks.findIndex((b) => b.type === 'p' && b.parts.length === 1 && /^(helper \(pure\)|dynamic helper(: .*)?|constant|type alias|Built in\.|let|var|parameter|loop variable|property|input|output|component(?: · .*)?)$/s.test(b.parts[0].text));
  let badge = null;
  if (kindAt >= 0) {
    const text = blocks[kindAt].parts[0].text, colon = text.indexOf(': ');
    badge = text.replace(/\.$/, '').slice(0, colon > 0 ? colon : undefined);
    if (colon > 0) blocks[kindAt] = { type: 'p', parts: [{ text: text.slice(colon + 2) }] }; else blocks.splice(kindAt, 1);
  }
  const nodes = blocks.map((block) => {
    if (block.type === 'code') { const pre = document.createElement('pre'); pre.textContent = block.text; return pre; }
    if (block.type === 'list') { const ul = document.createElement('ul'); for (const item of block.items) { const li = document.createElement('li'); li.append(...item.map(piece)); ul.append(li); } return ul; }
    // the value of a variable ("= `code`") can be very long: a block of its own that wraps and is cut off after a few lines
    if (block.parts.length === 2 && block.parts[0].text === '= ' && block.parts[1].code) {
      const value = document.createElement('div');
      value.className = 'dt-value';
      const sign = document.createElement('span');
      sign.textContent = '=';
      const code = document.createElement('code');
      code.textContent = block.parts[1].text;
      value.append(sign, code);
      return value;
    }

    const p = document.createElement('p');
    p.append(...block.parts.map(piece));
    return p;
  });
  if (badge) { const b = document.createElement('span'); b.className = 'dt-badge'; b.textContent = badge; nodes.unshift(b); }
  tip.replaceChildren(...nodes);
  tip.style.display = 'block';
  anchorShown = anchor ?? { line: { top: y - 8, bottom: y + 8 }, token: { left: x - 4, right: x + 4, top: y - 8, bottom: y + 8 } };
  placePopup(tip, anchorShown);
  if (!grow) return;
  const delay = hoverDetailsDelay();
  if (delay <= 0) growNow(); else detailsTimer = setTimeout(growNow, delay * 1000);
}

/** Hides the tooltip and stops what it plays. */
export function hideDocTip() {
  clearTimeout(detailsTimer);
  clearTimeout(closeTimer);
  grow = null;
  anchorShown = null;
  stopValuePlay();
  if (tip) tip.style.display = 'none';
}

/** Whether the pointer is inside the tooltip. */
export const docTipHovered = () => !!tip && tip.matches(':hover');

/** Hides the tooltip after a short grace, unless the pointer is inside it or keep() says it is back on the token. */
export function hideDocTipSoon(keep = () => false) {
  if (!docTipShown()) return;
  clearTimeout(closeTimer);
  closeTimer = setTimeout(() => { if (!docTipHovered() && !keep()) hideDocTip(); }, CLOSE_MS);
}

/** Shows the details at once (a test and a picture). */
export const growDocTip = () => growNow();

/** The box of the token the tooltip belongs to, or null (a test). */
export const docTipAnchor = () => anchorShown;

/** Whether the tooltip is showing. */
export const docTipShown = () => !!tip && tip.style.display === 'block';
