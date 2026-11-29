// The cat avatar of a Miauw block, called out over the board like the Delay Llama: it meows with the notes of its clip at the playhead (mouth from the block's meow,
// level from the velocity, pitch from the note) and idles with a blink between them. Drag it, double-click or double-tap to put it away; where it stands and
// whether it is out is remembered per block in this browser only. The picture is data (lib/miauw-model.mjs), drawn here on a canvas. @ample:miauw

import { S, flat } from './store.js';
import { showMenu } from './ui.js';
import { playerState } from './player.js';
import { absolute, parse } from '../lib/notes-model.mjs';
import { barBeats } from '../lib/meter.mjs';
import { CAT_AVATAR, avatarValues, parseAvatar, readValue, paramById, visibleLayers } from '../lib/miauw-model.mjs';

const clean = (v) => String(v ?? '').replace(/^"|"$/g, '').trim();
const SIZE = () => (innerWidth <= 700 ? { width: 110, height: 120 } : { width: 150, height: 165 });
const art = parseAvatar(CAT_AVATAR);
const open = new Map();   // block id -> { host, canvas, ctx, pos, song }
const key = (block) => `ample.miauw.avatar:${S.project?.id || ''}:${block}`;
const read = (block) => { try { return JSON.parse(localStorage.getItem(key(block)) || '{}'); } catch { return {}; } };
const write = (block, value) => { try { localStorage.setItem(key(block), JSON.stringify(value)); } catch { /* storage can be blocked */ } };
let frame = 0, lastTick = 0;

/** Draws the cat into a canvas context (box in css pixels), bottom in the middle, for the values of avatarValues(). */
export function drawCat(ctx, box, values) {
  const k = Math.min(box.width / art.width, box.height / art.height);
  ctx.save();
  ctx.translate(box.x + (box.width - art.width * k) / 2, box.y + box.height - art.height * k);
  ctx.scale(k, k);
  ctx.lineCap = 'round'; ctx.lineJoin = 'round';
  let depth = 0;
  for (const step of visibleLayers(art.layers, values)) {
    const { layer } = step;
    if (layer.shape === 'group') {
      if (step.enter) {
        ctx.save(); depth++;
        ctx.translate(step.dx, step.dy); ctx.translate(layer.pivot[0], layer.pivot[1]);
        ctx.rotate(step.angle * Math.PI / 180); ctx.translate(-layer.pivot[0], -layer.pivot[1]);
      } else if (depth) { ctx.restore(); depth--; }
      continue;
    }
    const path = layer.shape === 'ellipse' ? (() => { const p = new Path2D(); p.ellipse(step.cx, step.cy, step.rx, step.ry, 0, 0, Math.PI * 2); return p; })() : new Path2D(layer.d);
    if (layer.fill) { ctx.fillStyle = layer.fill; ctx.fill(path); }
    if (layer.stroke) { ctx.strokeStyle = layer.stroke; ctx.lineWidth = layer.strokeWidth; ctx.stroke(path); }
  }
  while (depth--) ctx.restore();
  ctx.restore();
}

// what the block sings at a tick: the notes of the clip that feeds it, cached per version of the song
const cache = new Map();
function notesOf(block) {
  const version = `${S.path}|${S.doc?.version}|${S.moduleDoc?.version ?? ''}`, hit = cache.get(block);
  if (hit?.version === version) return hit;
  const graph = flat(), node = graph.nodes.find((n) => n.id === block);
  if (!node) return null;
  const link = graph.links.find((l) => l.to === block && l.type === 'midi' && !l.disabled), clip = link && graph.nodes.find((n) => n.id === link.from);
  const text = clean(clip?.params?.notes), ppq = Number(clip?.params?.ppq) > 0 ? Number(clip.params.ppq) : 1_000_000;
  const signature = JSON.stringify([text, ppq]);
  const notes = hit?.signature === signature ? hit.notes : (text ? absolute(parse(text, ppq)) : []).sort((x, y) => x.at - y.at);
  const made = { version, signature, notes, ppq, node };
  cache.set(block, made);
  return made;
}
/** The note that sounds at a tick: the latest one that started and has not ended. */
export function noteAt(notes, tick) {
  let hit = null;
  for (const n of notes) { if (n.at > tick) break; if (tick < n.at + n.length) hit = n; }
  return hit;
}

function tick(now) {
  frame = 0;
  for (const [block, avatar] of [...open]) if (avatar.song !== S.path) hideCatAvatar(block, true);
  if (!open.size) return;
  const st = playerState(), rest = !st.playing;
  if (now - lastTick < (rest ? 80 : innerWidth <= 700 ? 50 : 33)) { frame = requestAnimationFrame(tick); return; }
  lastTick = now;
  const tempo = Number(S.doc?.project?.tempo) || 120, bar = 1 + (st.time * tempo / (barBeats() * 60)) + ((S.range?.firstBar || 1) - 1);
  for (const [block, avatar] of open) {
    const made = st.playing && !st.auditionBlock ? notesOf(block) : null;
    const note = made ? noteAt(made.notes, (bar - 1) * barBeats() * made.ppq) : null;
    const params = made?.node.params || flat().nodes.find((n) => n.id === block)?.params || {};
    const state = note
      ? { singing: true, level: 0.35 + 0.65 * (note.velocity / 127), mouth: readValue(paramById('meow'), params.meow), pitch: note.pitch, vibrato: readValue(paramById('vibrato'), params.vibrato) }
      : { singing: false };
    const s = SIZE(), dpr = window.devicePixelRatio || 1;
    if (avatar.canvas.width !== Math.round(s.width * dpr)) { avatar.canvas.width = Math.round(s.width * dpr); avatar.canvas.height = Math.round(s.height * dpr); }
    avatar.ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    avatar.ctx.clearRect(0, 0, s.width, s.height);
    drawCat(avatar.ctx, { x: 0, y: 0, width: s.width, height: s.height }, avatarValues(state, now / 1000));
  }
  frame = requestAnimationFrame(tick);
}
const wake = () => { if (!frame && open.size) frame = requestAnimationFrame(tick); };
function clamp(x, y) { const s = SIZE(); return { x: Math.min(Math.max(8, x), Math.max(8, innerWidth - s.width - 8)), y: Math.min(Math.max(8, y), Math.max(8, innerHeight - s.height - 8)) }; }

/** Calls the cat of this block out (at its remembered place, or near a corner). */
export function showCatAvatar(block) {
  if (open.has(block)) return;
  const saved = read(block), s = SIZE(), spot = clamp(saved.x ?? innerWidth - s.width - 40, saved.y ?? innerHeight - s.height - 60);
  const host = document.createElement('div');
  host.className = 'llama-avatar cat-avatar';
  host.dataset.block = block;
  host.title = `${block}: the cat of this block. Drag to move, double-click to put away`;
  host.style.cssText = `left:${spot.x}px;top:${spot.y}px;width:${s.width}px;height:${s.height}px;touch-action:none`;
  const canvas = document.createElement('canvas');
  canvas.style.cssText = 'width:100%;height:100%';
  host.append(canvas);
  document.body.append(host);
  const avatar = { host, canvas, ctx: canvas.getContext('2d'), song: S.path, pos: spot };
  open.set(block, avatar);
  write(block, { ...saved, open: true, x: spot.x, y: spot.y });
  let drag = null, lastTap = 0;
  host.addEventListener('pointerdown', (event) => {
    host.setPointerCapture(event.pointerId);
    const box = host.getBoundingClientRect();
    drag = { dx: event.clientX - box.left, dy: event.clientY - box.top, moved: false };
    const at = performance.now();
    if (at - lastTap < 380) { hideCatAvatar(block); return; }
    lastTap = at;
  });
  host.addEventListener('pointermove', (event) => {
    if (!drag) return;
    const p = clamp(event.clientX - drag.dx, event.clientY - drag.dy);
    drag.moved = true; host.classList.add('drag');
    host.style.left = `${p.x}px`; host.style.top = `${p.y}px`;
  });
  const end = () => {
    if (!drag) return;
    const moved = drag.moved;
    drag = null; host.classList.remove('drag');
    if (moved) { write(block, { ...read(block), open: true, x: parseFloat(host.style.left), y: parseFloat(host.style.top) }); lastTap = 0; }
  };
  host.addEventListener('pointerup', end);
  host.addEventListener('pointercancel', end);
  host.addEventListener('contextmenu', (event) => {
    event.preventDefault(); event.stopPropagation();
    showMenu(event.clientX, event.clientY, [{ head: `Cat of ${block}` }, { label: 'Put away', fn: () => hideCatAvatar(block) }]);
  });
  document.dispatchEvent(new CustomEvent('ample:cat-avatar', { detail: { block, open: true } }));
  wake();
}

/** Puts the cat of this block away (it remembers where it stood). */
export function hideCatAvatar(block, keepRemembered = false) {
  const avatar = open.get(block);
  if (!avatar) return;
  avatar.host.remove(); open.delete(block);
  if (!keepRemembered) write(block, { ...read(block), open: false });
  document.dispatchEvent(new CustomEvent('ample:cat-avatar', { detail: { block, open: false } }));
}

export const catAvatarOpen = (block) => open.has(block);

// one listener for every cat button: the buttons of the block are looked up on the page, so a board that is drawn again leaves nothing behind
document.addEventListener('ample:cat-avatar', (event) => {
  for (const button of document.querySelectorAll('[data-cat-block]')) if (button.dataset.catBlock === event.detail.block) button.ampleRepaint?.();
});

/** The small cat button of a Miauw block (a toggle). */
export function catAvatarButton(block) {
  const button = document.createElement('button');
  button.type = 'button';
  button.className = 'studio-llama-node studio-cat-node';
  button.dataset.catBlock = block;
  button.textContent = '🐱';
  button.setAttribute('aria-label', 'Linked cat');
  const paint = () => {
    const on = open.has(block);
    button.setAttribute('aria-pressed', String(on));
    button.title = on ? 'Put the linked cat away (or double-click it)' : 'Call the linked cat of this block: it meows along with the notes';
  };
  paint();
  button.onpointerdown = (event) => event.stopPropagation();
  button.onclick = (event) => { event.stopPropagation(); if (open.has(block)) hideCatAvatar(block); else showCatAvatar(block); paint(); };
  button.ampleRepaint = paint;
  if (!open.has(block) && read(block).open) setTimeout(() => { if (!open.has(block)) { showCatAvatar(block); paint(); } }, 0);
  return button;
}
