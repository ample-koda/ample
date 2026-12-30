// The docked panels as in Serendipity: a title with a close button over the left, right and bottom panel, and the Error List in the bottom panel
// (plan/web-serendipity.md B2). The panels, their tabs and their sizes stay those of layout.js; this only names them.
import { $, el } from './ui.js';
import { S, subscribe } from './store.js';

const LEFT = { lib: 'Toolbox', files: 'Project', struct: 'Outline', tpl: 'Templates', clib: 'Library', sounds: 'Sounds' };

function title(id, text, closeLabel, close) {
  const name = el('span', { className: 'panel-name', textContent: text });
  const cross = el('button', { type: 'button', className: 'panel-close', textContent: '✕', title: closeLabel, 'aria-label': closeLabel, onclick: close });
  return el('div', { id, className: 'panel-title' }, [name, cross]);
}

function paintNames() {
  for (const tab of $('#ltabs').children) if (!tab.dataset.name && LEFT[tab.dataset.l]) tab.dataset.name = LEFT[tab.dataset.l];
  const left = $('#ltabs button.on'), bottom = $('#btabs button[data-t].on');
  if (left) $('#left-title .panel-name').textContent = LEFT[left.dataset.l] ?? 'Panel';
  if (bottom) $('#bottom-title .panel-name').textContent = bottom.textContent.trim();
}

// ---- the Error List -------------------------------------------------------------------------------------------------------------------------------------
const shown = { error: true, warning: true, info: true };
const kindOf = (d) => (d.severity === 'error' || d.severity === 1 ? 'error' : d.severity === 'warning' || d.severity === 2 ? 'warning' : 'info');
const lineOf = (d) => (d.range?.start ? d.range.start.line + 1 : d.line || 1);

function renderErrors() {
  const box = $('#b-errors');
  if (!box.classList.contains('on')) return;
  const list = [...(S.doc?.diagnostics ?? [])];
  const count = (kind) => list.filter((d) => kindOf(d) === kind).length;
  const filter = (kind, word) => el('button', {
    type: 'button', className: shown[kind] ? 'on' : '', 'aria-pressed': String(shown[kind]), textContent: `${count(kind)} ${word}`,
    onclick: () => { shown[kind] = !shown[kind]; renderErrors(); },
  });
  const rows = list.filter((d) => shown[kindOf(d)]).map((d) => {
    const open = () => import('./source.js').then((source) => source.showSongDiagnostic(d));
    const row = el('tr', { tabIndex: 0, className: `errl-${kindOf(d)}`, title: 'Enter or double-click opens this line in Source', ondblclick: open }, [
      el('td', { textContent: kindOf(d) }), el('td', { textContent: String(d.code ?? '') }), el('td', { textContent: String(d.message ?? '') }),
      el('td', { textContent: String(lineOf(d)) }),
    ]);
    row.onkeydown = (event) => { if (event.key === 'Enter') { event.preventDefault(); open(); } };
    return row;
  });
  const head = el('tr', {}, ['Severity', 'Code', 'Description', 'Line'].map((text) => el('th', { scope: 'col', textContent: text })));
  const table = el('table', { className: 'errl' }, [el('thead', {}, [head]), el('tbody', {}, rows)]);
  const none = S.path ? 'No problems in this song.' : 'Open a song to see its problems.';
  box.replaceChildren(el('div', { className: 'errl-filters', role: 'group', 'aria-label': 'What the list shows' }, [
    filter('error', 'Errors'), filter('warning', 'Warnings'), filter('info', 'Messages'),
  ]), list.length ? table : el('p', { className: 'note', textContent: none }));
}

export function initPlaces() {
  const press = (selector) => () => $(selector).click();
  $('#left').prepend(title('left-title', 'Toolbox', 'Close the panel', press('#tg-left')));
  $('#right').prepend(title('right-title', 'Properties', 'Close the properties', press('#tg-right')));
  $('#bottom').prepend(title('bottom-title', 'Arrangement', 'Collapse the bottom panel', press('#b-min')));
  new MutationObserver(paintNames).observe($('#ltabs'), { subtree: true, childList: true, attributes: true, attributeFilter: ['class'] });
  new MutationObserver(() => { paintNames(); renderErrors(); })
    .observe($('#btabs'), { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['class'] });
  paintNames();
  subscribe(renderErrors);
}
