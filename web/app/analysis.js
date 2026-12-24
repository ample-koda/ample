// The analysis of the master, or of the take of a chosen block: key, tempo, loudness and the spectrum. The server does the work as one job per project
// (/api/analysis/master); this dialog starts it, asks how far it is, stops it and shows the result. Closing the dialog stops the job.

import { el, toast } from './ui.js';
import { api } from './api.js';
import { S } from './store.js';
import { ANALYSER_NAMES, analysisRows, hertz, jobText, nearestPoint, spectrumPlot } from '../lib/analysis-view.mjs';

const ASK_AGAIN_MS = 500;
const svg = (tag, attributes, kids = []) => {
  const node = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [name, value] of Object.entries(attributes)) node.setAttribute(name, value);
  node.append(...kids);
  return node;
};

export async function openAnalysis() {
  const path = S.path;
  if (!path) { toast('Open a song first.'); return; }
  document.querySelector('dialog.analysis')?.close();
  const start = el('button', { type: 'button', className: 'primary', textContent: 'Analyse' });
  const stop = el('button', { type: 'button', textContent: 'Stop', hidden: true });
  const close = el('button', { type: 'button', textContent: 'Close', onclick: () => dialog.close() });
  const choices = el('div', { className: 'analysis-choices' });
  const status = el('p', { className: 'analysis-status', role: 'status' });
  const progress = el('progress', { max: 1, value: 0, hidden: true, 'aria-label': 'Progress of the analysis' });
  const output = el('div', { className: 'analysis-output' });
  const dialog = el('dialog', { className: 'soundcheck analysis', 'aria-label': 'Analyse the sound' }, [
    el('h2', { textContent: 'Analyse the sound' }), choices, status, progress, output, el('div', { className: 'soundcheck-actions' }, [stop, start, close]),
  ]);
  let job = null, timer = 0, open = true, offer = null;

  dialog.addEventListener('close', () => {
    open = false;
    clearTimeout(timer);
    if (job?.running) api.post('/api/analysis/cancel', { job: job.job }).catch(() => { /* it ends by its own time limit */ });
    dialog.remove();
  });
  document.body.append(dialog);
  dialog.showModal();

  const say = (text, bad = false) => { status.textContent = text; status.classList.toggle('bad', bad); };
  const running = (on) => { start.disabled = on; stop.hidden = !on; stop.disabled = job?.state === 'stopping'; progress.hidden = !on; choices.inert = on; };

  const show = (now) => {
    job = now;
    progress.value = now.fraction || 0;
    running(now.running);
    say(jobText(now), now.state === 'failed');
    if (now.results.length) output.replaceChildren(...resultNodes(now));
    if (now.running) timer = setTimeout(ask, ASK_AGAIN_MS);
  };
  const ask = async () => {
    const id = job.job;
    try {
      const now = await api.get(`/api/analysis/master?job=${encodeURIComponent(id)}`);
      if (open && job.job === id) show(now);
    } catch (error) {
      if (!open) return;
      say(`${error.message} Asking again...`, true);   // the work goes on at the server: a lost answer is not the end of it
      if (error.status === 404) { job = null; running(false); say(error.message, true); } else timer = setTimeout(ask, ASK_AGAIN_MS * 6);
    }
  };

  stop.onclick = async () => {
    stop.disabled = true;
    say('Stopping...');
    try { await api.post('/api/analysis/cancel', { job: job.job }); } catch (error) { stop.disabled = false; say(error.message, true); }
  };

  say('Looking for the analysers...');
  start.disabled = true;
  try {
    offer = await api.get('/api/analysis/analysers');
  } catch (error) {
    if (open) say(error.message, true);
    return;
  }

  if (!open) return;
  const form = choiceForm(offer, path, (text, bad) => say(text, bad), (ready) => { start.disabled = !ready; });
  choices.append(...form.nodes);
  start.disabled = false;
  say(`Reads at most ${Math.round(offer.limits.maxSeconds / 60)} minutes of audio and changes nothing in the song.`);
  start.onclick = async () => {
    const request = form.request();
    if (!request.analysers.length) { say('Choose at least one analysis.', true); return; }
    clearTimeout(timer);
    output.replaceChildren();
    start.disabled = true;
    say('Starting...');
    try {
      const now = await api.post('/api/analysis/master', request);
      if (open) show(now);
      else await api.post('/api/analysis/cancel', { job: now.job });   // closed while it was starting
    } catch (error) {
      if (open) { say(error.message, true); running(false); }
    }
  };

  // a job this page (or another tab) left running is shown, not refused with "still running"
  try {
    const last = await api.get('/api/analysis/master');
    if (open && last.running && !job) show(last);
  } catch { /* the dialog works without it */ }
}

function choiceForm(offer, path, say, ready) {
  const what = el('select', { 'aria-label': 'What to analyse' }, [
    el('option', { value: '', textContent: 'The master of the last build' }),
  ]);
  // the blocks that are built now join the list when the server knows them; the master needs no waiting
  api.get(`/api/build/status?path=${encodeURIComponent(path)}`).then((plan) => {
    const built = (plan.blocks || []).filter((b) => b.status === 'cached' && b.takeId);
    what.append(...built.map((b) => el('option', { value: b.takeId, textContent: `Block ${b.block}` })));
  }).catch(() => { /* only the master can be chosen then */ });
  const by = el('select', { 'aria-label': 'Analyser' }, [
    el('option', { value: '', textContent: 'AMPLE (built in)' }),
    ...offer.plugins.map((p) => el('option', { value: p.id, textContent: `${p.title} (plugin)` })),
  ]);
  const kinds = el('fieldset', { className: 'analysis-kinds' });
  const consent = el('div', { className: 'analysis-consent', hidden: true });

  const paint = () => {
    const plugin = offer.plugins.find((p) => p.id === by.value);
    const list = plugin ? plugin.kinds.map((id) => ({ id, usual: true, description: '' })) : offer.analysers;
    kinds.replaceChildren(el('legend', { textContent: 'Analyses' }), ...list.map((a) => el('label', { title: a.description }, [
      el('input', { type: 'checkbox', value: a.id, checked: a.usual }), ` ${ANALYSER_NAMES[a.id] || a.id}`,
    ])));
    consent.hidden = !plugin || plugin.approved;
    ready(!plugin || plugin.approved);
    if (!consent.hidden) consent.replaceChildren(...consentNodes(plugin));
  };
  const consentNodes = (plugin) => {
    if (plugin.problem) return [el('p', { textContent: `This plugin cannot run here. ${plugin.problem}` })];
    const allow = el('button', { type: 'button', textContent: 'Allow for this project' });
    allow.onclick = async () => {
      allow.disabled = true;
      try {
        Object.assign(plugin, await api.post('/api/analysis/approvals', { plugin: plugin.id, hash: plugin.hash }));
        say(`${plugin.title} may now analyse sound of this project.`);
        paint();
      } catch (error) {
        // the plugin changed since it was shown: show what it is now, and ask again
        say(error.message, true);
        try { offer.plugins = (await api.get('/api/analysis/analysers')).plugins; } catch { /* the message above stands */ }
        paint();
      }
    };
    return [
      el('p', { textContent: `${plugin.title} is a program on the computer that runs AMPLE. It gets the sound you analyse. Allow it only when you trust it.` }),
      el('ul', {}, (plugin.asks || []).map((a) => el('li', { textContent: `${a.name}: ${a.value}` }))),
      allow,
    ];
  };
  by.onchange = paint;
  paint();
  const nodes = [el('label', { className: 'analysis-field' }, ['Sound ', what])];
  if (offer.plugins.length) nodes.push(el('label', { className: 'analysis-field' }, ['Analyser ', by]));
  nodes.push(consent, kinds);
  return {
    nodes,
    request: () => ({
      path,
      take: what.value || null,
      plugin: by.value || null,
      analysers: [...kinds.querySelectorAll('input:checked')].map((i) => i.value),
    }),
  };
}

function resultNodes(job) {
  const rows = analysisRows(job.results).map((r) => el('tr', {}, [
    el('th', { scope: 'row', textContent: r.name }), el('td', { className: 'analysis-value', textContent: r.value }), el('td', { className: 'analysis-note', textContent: r.note }),
  ]));
  const nodes = [];
  if (job.stale) nodes.push(el('p', { className: 'soundcheck-note', textContent: 'The song changed since this master was built: build again to analyse the new sound.' }));
  if (rows.length) nodes.push(el('table', { className: 'analysis-table' }, [el('tbody', {}, rows)]));
  const curve = job.results.find((r) => r.kind === 'spectrum')?.result.curve;
  if (curve) nodes.push(spectrumNode(curve));
  return nodes;
}

function spectrumNode(curve) {
  const width = 680, height = 220;
  const plot = spectrumPlot(curve, width, height);
  if (!plot) return el('p', { className: 'soundcheck-note', textContent: 'There is no sound to draw a spectrum of.' });
  const cross = svg('line', { class: 'analysis-cross', y1: 8, y2: plot.bottom, visibility: 'hidden' });
  const dot = svg('circle', { class: 'analysis-dot', r: 4, visibility: 'hidden' });
  const readout = el('output', { className: 'analysis-readout', textContent: 'Point at the curve to read a value.' });
  const drawing = svg('svg', { viewBox: `0 0 ${width} ${height}`, role: 'img', tabindex: 0, 'aria-label': 'Spectrum of the sound, in dB below the strongest band. Arrow keys read the values.' }, [
    ...plot.yTicks.flatMap((t) => [
      svg('line', { class: 'analysis-grid', x1: 40, x2: width - 10, y1: t.at, y2: t.at }), svg('text', { x: 34, y: t.at + 4, 'text-anchor': 'end' }, [t.label]),
    ]),
    ...plot.xTicks.map((t) => svg('text', { x: t.at, y: height - 6, 'text-anchor': 'middle' }, [t.label])),
    svg('path', { class: 'analysis-area', d: plot.area }), svg('path', { class: 'analysis-line', d: plot.line }), cross, dot,
  ]);
  let at = -1;
  const read = (p) => {
    at = plot.points.indexOf(p);
    for (const [name, value] of [['x1', p.x], ['x2', p.x], ['visibility', 'visible']]) cross.setAttribute(name, value);
    for (const [name, value] of [['cx', p.x], ['cy', p.y], ['visibility', 'visible']]) dot.setAttribute(name, value);
    readout.textContent = `${hertz(p.hz)}: ${p.db.toFixed(1)} dB`;
  };
  const point = (event) => {
    const box = drawing.getBoundingClientRect();
    read(nearestPoint(plot.points, ((event.clientX - box.left) / box.width) * width));
  };
  drawing.addEventListener('pointermove', point);
  drawing.addEventListener('pointerdown', point);
  drawing.addEventListener('keydown', (event) => {
    const step = { ArrowRight: 1, ArrowLeft: -1 }[event.key];
    if (!step) return;
    event.preventDefault();
    read(plot.points[Math.max(0, Math.min(plot.points.length - 1, at + step))]);
  });
  const table = el('details', { className: 'analysis-values' }, [
    el('summary', { textContent: 'The values as a table' }),
    el('table', { className: 'analysis-table' }, [
      el('thead', {}, [el('tr', {}, [el('th', { scope: 'col', textContent: 'Frequency' }), el('th', { scope: 'col', textContent: 'Level' })])]),
      el('tbody', {}, plot.points.map((p) => el('tr', {}, [el('td', { textContent: hertz(p.hz) }), el('td', { textContent: `${p.db.toFixed(1)} dB` })]))),
    ]),
  ]);
  return el('figure', { className: 'analysis-spectrum' }, [
    el('figcaption', { textContent: 'Spectrum (Hz across, dB below the strongest band)' }), drawing, readout, table,
  ]);
}
