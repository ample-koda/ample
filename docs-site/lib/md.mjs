// Tiny Markdown + directives for docs content. Raw HTML lines (starting with "<") pass through, so older pages keep working.
// Directives (own line):
//   {{pv {json}}}                       sound preview   (src: pad pluck arp bass drums noise voice tone seq chords grid meter rhythm (layers of hits at beat positions); fx: a block id)
//   {{piano {json}}}                    clickable keyboard {from,to,hi:[midi],play:"chord"|"scale",caption}
//   {{ample text with `code` | block-id, /learn/x/y=Label}}   "In AMPLE" box with link buttons (block ids are checked)
//   {{shot name | alt text | caption}}  a screenshot of AMPLE (shots/<name>.png, see the note in build.mjs)
//   {{blocks id; id=own text; id}}      table of blocks taken from the spec (name, first sentence of its description or your text, ports)
//   {{deeper Title}} ... {{/deeper}}    collapsible "Go deeper"      {{try Title}} ... {{/try}}   collapsible exercise
const slug = (s) => s.toLowerCase().replace(/<[^>]+>/g, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
export const inline = (s) => s.replace(/`([^`]+)`/g, '<code>$1</code>').replace(/\*\*([^*]+)\*\*/g, '<b>$1</b>').replace(/(^|[^*\w])\*([^*\s][^*]*?)\*/g, '$1<i>$2</i>').replace(/\[([^\]]+)\]\((#[^)]+)\)/g, '<a href="$2">$1</a>');
import crypto from 'node:crypto';
/* share ID of a song in AMPLE Remix: SHA-1 of the code (CRLF -> LF), hex, first 8 chars, upper-case */
/* {{amplet+ Note}}: the song also has a player; its mp3 is audio/am-<hash>.mp3, made by tools/render-amplets.mjs from the code as shown */
export const amId = (code) => crypto.createHash('sha1').update(String(code).replace(/\r\n/g, '\n'), 'utf8').digest('hex').slice(0, 12);
const amAudio = (code) => '<audio class="am-au" controls preload="none" src="audio/am-' + amId(code) + '.mp3">Your browser cannot play this.</audio>';
export const remixId = (code) => crypto.createHash('sha1').update(String(code).replace(/\r\n/g, '\n'), 'utf8').digest('hex').slice(0, 8).toUpperCase();
/** The Remix link of a song: its share (/mix/<ID>) and the song itself in the hash, so the link opens even when the share is not on the server (it never expires). */
export const remixHref = (code, title) => 'https://remix.ample-koda.dev/mix/' + remixId(code) + '#song=' + Buffer.from(String(code).replace(/\r\n/g, '\n'), 'utf8').toString('base64url')
  + (title ? '&title=' + encodeURIComponent(String(title).trim().slice(0, 80)) : '');
const remixBtn = (code, title) => '<a class="remix-btn" href="' + remixHref(code, title).replace(/&/g, '&amp;')
  + '" target="_blank" rel="noopener" title="Open this song in AMPLE Remix, ready to change">Remix</a>';
const attr = (j) => { JSON.parse(j); return j.replace(/'/g, '&#39;'); };

export function render(text, ctx) {
  const tok = [], hold = (h) => { tok.push(h); return `\n@@${tok.length - 1}@@\n`; };
  /* ```lang ... ``` on lines of their own: a code block, shown as written (escaped); the language word is kept as a class only */
  const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  text = text.replace(/^```([\w-]*)[ \t]*\n([\s\S]*?)\n```[ \t]*$/gm, (_, lang, code) => hold(`<pre><code${lang ? ` class="lang-${lang}"` : ''}>${esc(code)}</code></pre>`));
  /* {{amplet Note}} ... {{/amplet}}: a complete AMPLE song, shown with the studio highlighter and a Copy button (checked by hand with `ample check`) */
  const ampletBox = (note, code) => '<div class="pv-src" data-code="' + encodeURIComponent(code) + '" data-note="'
    + String(note).trim().replace(/"/g, '&quot;') + '" data-remix="' + remixId(code) + '"></div>' + remixBtn(code, note);
  text = text.replace(/\{\{amplet(\+?)([^\n}]*)\}\}\n([\s\S]*?)\n\{\{\/amplet\}\}/g,
    (_, plus, note, code) => hold(ampletBox(note, code) + (plus ? amAudio(code) : '')));
  /* {{shot name | what the picture shows | caption}}: a screenshot of AMPLE, made by tools/screenshots (build.mjs copies get-site/assets/shots/<name>.png) */
  text = text.replace(/\{\{shot ([\w-]+) \| ([^|}]+)(?:\| ([^}]+))?\}\}/g, (_, name, alt, cap) => hold(`<figure class="shot"><img src="shots/${name}.png" alt="${String(alt).trim().replace(/"/g, '&quot;')}" loading="lazy">${cap ? `<figcaption>${inline(String(cap).trim())}</figcaption>` : ''}</figure>`));
  text = text.replace(/\{\{(deeper|try) ([^\n}]+)\}\}\n([\s\S]*?)\n\{\{\/\1\}\}/g, (_, k, title, body) => hold(`<details class="${k === 'try' ? 'tryit' : 'deeper'}"><summary>${k === 'try' ? 'Try it: ' : 'Go deeper: '}${inline(title)}</summary><div class="dbody">${render(body, ctx)}</div></details>`));
  text = text.replace(/\{\{blocks ([^}]+)\}\}/g, (_, list) => hold('<table class="blocktable"><tr><th>Block</th><th>What it does</th><th>In → out</th></tr>' + list.split(';').map((e) => e.trim()).filter(Boolean).map((e) => { const [id, ...r] = e.split('='), b = ctx.blockData?.get(id.trim()); if (!b) { ctx.warn('unknown block "' + id.trim() + '"'); return ''; } const first = (b.description || '').split(/(?<=[.!?])\s/)[0], txt = r.length ? r.join('=').trim() : first.length > 190 ? first.slice(0, 187) + '...' : first, ty = (a) => a.length ? a.map((p) => p.t).filter((v, i, x) => x.indexOf(v) === i).join(' + ') : '-'; return '<tr><td><a href="#/blocks/' + b.id + '"><code>' + b.id + '</code></a></td><td>' + inline(txt) + '</td><td>' + ty(b.inputs) + ' → ' + ty(b.outputs) + '</td></tr>'; }).join('') + '</table>'));
  text = text.replace(/\{\{pv (\{.*?\})\}\}(?!\})/g, (_, j) => hold(`<div class="pv" data-pv='${attr(j)}'></div>`));
  text = text.replace(/\{\{piano (\{.*?\})\}\}(?!\})/g, (_, j) => hold(`<div class="kb" data-kb='${attr(j)}'></div>`));
  text = text.replace(/\{\{ample ([^|}]+)\|([^}]+)\}\}/g, (_, t, links) => hold(`<div class="ample-box"><b>In AMPLE</b><span>${inline(t.trim())}</span> ${links.split(',').map((l) => { l = l.trim(); const m = l.match(/^(\/[^=]+)=(.+)$/); if (m) return `<a href="#${m[1]}">${m[2]}</a>`; if (ctx.blocks && !ctx.blocks.has(l)) ctx.warn(`unknown block "${l}"`); return `<a href="#/blocks/${l}">${l}</a>`; }).join(' ')}</div>`));
  const lines = text.split('\n'), out = []; let i = 0;
  while (i < lines.length) {
    const l = lines[i];
    if (!l.trim()) { i++; continue; }
    if (/^@@\d+@@$/.test(l.trim())) { out.push(l.trim()); i++; continue; }
    if (l[0] === '<') { const r = []; while (i < lines.length && lines[i].trim() && lines[i][0] === '<') r.push(lines[i++]); out.push(r.join('\n')); continue; }
    const h = l.match(/^(#{2,3}) (.+?)(?: \{#([\w-]+)\})?$/); if (h) { const n = h[1].length; out.push(`<h${n} id="${h[3] || slug(h[2])}">${inline(h[2])}</h${n}>`); i++; continue; }
    if (/^- /.test(l)) { const r = []; while (i < lines.length && /^- /.test(lines[i])) r.push(`<li>${inline(lines[i++].slice(2))}</li>`); out.push(`<ul>${r.join('')}</ul>`); continue; }
    if (/^\d+\. /.test(l)) { const r = []; while (i < lines.length && /^\d+\. /.test(lines[i])) r.push(`<li>${inline(lines[i++].replace(/^\d+\. /, ''))}</li>`); out.push(`<ol>${r.join('')}</ol>`); continue; }
    if (/^!?> /.test(l)) { const warn = l[0] === '!', r = []; while (i < lines.length && /^!?> /.test(lines[i])) r.push(lines[i++].replace(/^!?> /, '')); out.push(`<div class="note${warn ? ' warn' : ''}">${inline(r.join(' '))}</div>`); continue; }
    if (l[0] === '|') { const rows = []; while (i < lines.length && lines[i][0] === '|') rows.push(lines[i++].split('|').slice(1, -1).map((c) => c.trim())); const body = rows.filter((r) => !r.every((c) => /^:?-+:?$/.test(c))); out.push(`<table><tr>${body[0].map((c) => `<th>${inline(c)}</th>`).join('')}</tr>${body.slice(1).map((r) => `<tr>${r.map((c) => `<td>${inline(c)}</td>`).join('')}</tr>`).join('')}</table>`); continue; }
    const p = []; while (i < lines.length && lines[i].trim() && !/^(@@\d+@@|<|#{2,3} |- |\d+\. |!?> |\|)/.test(lines[i])) p.push(lines[i++]); out.push(`<p>${inline(p.join(' '))}</p>`);
  }
  return out.join('\n').replace(/@@(\d+)@@/g, (_, n) => tok[+n]);
}
