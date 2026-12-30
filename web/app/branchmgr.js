// The branch manager: the whole hierarchy of lines as a tree over the canvas, with search, fold, focus, go, look only,
// drop (dangerous act) and bring back. @ample:branch-manager

import { $, activatable, el, showMenu, toast } from './ui.js';
import { api } from './api.js';
import { S, enterPeek, loadHistory } from './store.js';
import { registerView } from './views.js';
import { goToNode, goToLine, dropLine, promote, forkFrom, compareDialog, tagNode } from './history.js';
import { branchTree, foldable } from './history-layout.js';
import { histModel, shortId } from './history-model.js';

const B = { q: '', folded: new Set(), archived: false, focus: null, refocus: null };

const mergedTag = (name, into) => el('span', {
  className: 'tag merged', textContent: `merged into ${into}`, title: `${into} has everything of ${name}. A new checkpoint on ${name} takes this away`,
});

async function bringBack(name) {
  try { await api.post('/api/history/restore-line', { line: name, reason: 'brought back in the branch manager' }); await loadHistory(); toast(`${name} is back.`); } catch (x) { toast(x.message); }
}

export function renderBranchManager() {
  const root = $('#bm');
  const m = histModel(S.history);
  if (!m) return;
  if (!B.focus || !m.lines.some((l) => l.name === B.focus)) B.focus = m.h.current;
  root.innerHTML = '';
  const bar = el('div', { className: 'bmbar' });
  const q = el('input', { id: 'bm-search', placeholder: 'Search branches and checkpoints...', value: B.q, style: 'width:240px' });
  q.oninput = () => { B.q = q.value; renderBranchManager(); const i = $('#bm-search'); if (i) { i.focus(); i.setSelectionRange(B.q.length, B.q.length); } };
  const arch = Object.assign(el('input', { type: 'checkbox', checked: B.archived, style: 'width:auto', id: 'bm-archived' }), { onchange: (e) => { B.archived = e.target.checked; renderBranchManager(); } });
  const foldAll = () => { foldable(m, B.archived).forEach((name) => B.folded.add(name)); renderBranchManager(); };
  const unfoldAll = () => { B.folded.clear(); renderBranchManager(); };
  bar.append(
    q,
    el('label', {}, [arch, ' show dropped']),
    el('button', { id: 'bm-foldall', textContent: 'Fold all', onclick: foldAll }),
    el('button', { id: 'bm-unfoldall', textContent: 'Unfold all', onclick: unfoldAll }),
    el('button', { id: 'bm-newleaf', textContent: `+ New branch under ${B.focus}`, onclick: () => forkFrom(m.headOf(B.focus), false) }),
    el('span', { className: 'note', style: 'margin:0', textContent: 'Click a box to focus it; double-click goes to its tip.' }),
  );
  const scroll = el('div', { className: 'bmscroll', id: 'bmscroll' });
  const stage = el('div', { className: 'bmstage' });
  const { boxes, width: w, height: h } = branchTree(m, { chosen: B.focus, folded: B.folded, withDropped: B.archived, query: B.q });
  const pos = new Map(boxes.map((b) => [b.line.name, b]));
  stage.style.width = `${w}px`;
  stage.style.height = `${h}px`;
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('width', w); svg.setAttribute('height', h);
  boxes.filter((b) => b.parent).forEach((b) => {
    const a = pos.get(b.parent);
    const path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
    path.setAttribute('d', `M${a.x + 220} ${a.y + 56} C ${a.x + 240} ${a.y + 56} ${b.x - 20} ${b.y + 56} ${b.x} ${b.y + 56}`);
    path.setAttribute('fill', 'none');
    path.setAttribute('stroke', b.onPath ? 'var(--acc)' : 'var(--line)');
    path.setAttribute('stroke-width', b.onPath ? 3 : 2);
    svg.append(path);
  });
  stage.append(svg);
  boxes.forEach((p) => {
    const { line: l, tip } = p;
    const marks = {
      focus: l.name === B.focus, onpath: p.onPath, studio: l.name === 'studio', arch: l.archived, dimmed: p.match === false, hit: p.match === true,
    };
    const box = el('div', { className: ['bmbox', ...Object.keys(marks).filter((mark) => marks[mark])].join(' ') });
    box.dataset.line = l.name;
    box.style.left = `${p.x}px`;
    box.style.top = `${p.y}px`;
    const shut = B.folded.has(l.name);
    const turn = () => { if (shut) B.folded.delete(l.name); else B.folded.add(l.name); renderBranchManager(); };
    const fold = () => activatable(el('span', {
      className: 'bm-fold',
      textContent: shut ? '▸' : '▾',
      style: 'cursor:pointer;color:var(--acc)',
      title: 'Fold or unfold',
      'aria-expanded': String(!shut),
      onclick: (e) => { e.stopPropagation(); B.refocus = `fold:${l.name}`; turn(); },
    }), `${shut ? 'Unfold' : 'Fold'} ${l.name}`);
    const title = el('div', { className: 't' }, [
      p.hasChildren ? fold() : '',
      el('b', { textContent: `${l.name === 'studio' ? '★ ' : ''}${l.name === m.h.current ? '● ' : ''}${l.name}` }),
      l.archived ? el('span', { className: 'tag', textContent: 'dropped' }) : p.mergedInto ? mergedTag(l.name, p.mergedInto) : '',
    ]);
    const dots = el('div', { className: 'dots' });
    p.dots.forEach((n) => dots.append(el('i', { title: `${shortId(n.nodeId)} ${n.message}`, className: n.nodeId === m.hereId ? 'here' : '' })));
    const act = el('div', { className: 'row' });
    act.append(el('button', { textContent: 'Go', title: 'Go to the tip of this branch', onclick: (e) => { e.stopPropagation(); goToLine(l.name); } }), el('button', { textContent: 'Look only', title: 'Look at the tip of this branch without changing anything', onclick: (e) => { e.stopPropagation(); enterPeek(l.head); } }));
    if (l.archived) act.append(el('button', { textContent: 'Bring back', onclick: (e) => { e.stopPropagation(); bringBack(l.name); } }));
    else if (l.name !== 'studio') act.append(el('button', { textContent: 'Drop…', onclick: (e) => { e.stopPropagation(); dropLine(l.name); } }));
    box.append(title, el('div', { className: 'note', style: 'margin:0', textContent: tip ? tip.message : '' }), dots, act);
    box.onclick = () => { B.focus = l.name; B.refocus = `box:${l.name}`; renderBranchManager(); };
    box.ondblclick = () => goToLine(l.name);
    activatable(box, `Branch ${l.name}: ${tip ? tip.message : ''}`);
    box.addEventListener('keydown', (e) => {
      if (e.target !== box || !(e.key === 'ContextMenu' || (e.key === 'F10' && e.shiftKey))) return;
      e.preventDefault();
      const r = box.getBoundingClientRect();
      box.oncontextmenu({ preventDefault() {}, stopPropagation() {}, clientX: r.left + 20, clientY: r.top + 20 });
    });
    box.oncontextmenu = (e) => {
      e.preventDefault();
      e.stopPropagation();
      B.focus = l.name;
      showMenu(e.clientX, e.clientY, [
        { head: l.name },
        { label: 'Go to tip', fn: () => goToLine(l.name) },
        { label: 'Look only', fn: () => enterPeek(l.head) },
        { label: 'Compare with current…', fn: () => compareDialog(l.head, m.h.current) },
        '-',
        { label: 'New branch from tip…', fn: () => forkFrom(l.head, false) },
        { label: 'Tag tip…', fn: () => tagNode(l.head) },
        ...(!l.archived && l.name !== 'studio' ? [{ label: 'Make this the main branch…', fn: () => promote(l.name) }] : []),
        ...(p.hasChildren ? [{ label: shut ? 'Unfold children' : 'Fold children', fn: turn }] : []),
        ...(l.archived ? [{ label: 'Bring back', fn: () => bringBack(l.name) }] : l.name !== 'studio' ? [{ label: 'Drop…', danger: true, fn: () => dropLine(l.name) }] : []),
      ], { plan: 'plain' });
    };
    stage.append(box);
  });
  scroll.append(stage);
  root.append(bar, scroll);
  const f = document.querySelector('.bmbox.focus');
  if (f && f.scrollIntoView) f.scrollIntoView({ block: 'nearest', inline: 'center' });
  if (B.refocus) {
    const [kind, name] = [B.refocus.slice(0, B.refocus.indexOf(':')), B.refocus.slice(B.refocus.indexOf(':') + 1)];
    B.refocus = null;
    const box = [...root.querySelectorAll('.bmbox')].find((x) => x.dataset.line === name);
    (kind === 'fold' ? box?.querySelector('.bm-fold') : box)?.focus();
  }
}

export function initBranchManager() { registerView('bm', async () => { await loadHistory(); renderBranchManager(); }); }
