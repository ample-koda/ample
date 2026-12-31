// The marks of AMPLE Flux and AMPLE Redux are drawn in four places: the files of docs/brand (written by tools/brand/make-flux-redux-logos.mjs),
// the Studio (FluxMark.cs and the status bar in MainWindow.xaml) and the web Studio (index.html). These tests hold them together, and hold the
// name and the line of Flux together with the CLI.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import * as brand from '../../../tools/brand/make-flux-redux-logos.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
const read = (file) => fs.readFileSync(path.join(root, file), 'utf8');
const flat = (text) => text.replace(/\s+/g, ' ');

test('the files of docs/brand are what the script writes', () => {
  for (const [folder, files] of [['flux', brand.files], ['redux', brand.reduxFiles]]) {
    assert.equal(Object.keys(files).length, 11);
    for (const [name, text] of Object.entries(files)) assert.equal(read(`docs/brand/${folder}/${name}`), text, `${folder}/${name}`);
  }
});

test('the Studio draws the lines of the Flux mark', () => {
  const mark = read('src/Ample.Serendipity/FluxMark.cs');
  assert.ok(mark.includes(`Lines = "${brand.MARK_LINES.join(' ')}"`));
  assert.ok(mark.includes(`SmallLines = "${brand.SMALL_LINES.join(' ')}"`));
  assert.ok(mark.includes(`Tagline = "${brand.TAGLINE}"`));
  assert.ok(read('src/Ample.Serendipity/ReduxMark.cs').includes(`SmallLines = "${brand.REDUX_SMALL_LINES.join(' ')}"`), 'the mark of Redux');
  assert.ok(flat(read('src/Ample.Serendipity/MainWindow.xaml')).includes(`Data="${brand.SMALL_LINES.join(' ')}"`), 'the status bar');
});

test('the web Studio draws the small marks of Flux and of Redux', () => {
  const page = flat(read('web/index.html'));
  const count = (lines) => page.split(`d="${lines.join(' ')}"`).length - 1;
  assert.equal(count(brand.SMALL_LINES), 2, 'Flux: the status bar and the tab of the project history');
  assert.equal(count(brand.REDUX_SMALL_LINES), 1, 'Redux: the tab of the edit history');
  // the mark says which of the two it is: the name is not written again before the text of the tab (owner, 2026-12-30)
  assert.ok(page.includes('>Project history</button>') && page.includes('>Edit history (undo / redo)</button>'));
  assert.ok(page.includes(`<span class="brand-name">AMPLE <b>FLUX</b></span> — ${brand.TAGLINE}`));
  assert.ok(page.includes(`stop-color="${brand.CYAN}"`) && page.includes(`stop-color="${brand.MAGENTA}"`) && page.includes(`fill="${brand.GREEN}"`), 'the colours');
});

test('the CLI says the same name and line', () => {
  assert.ok(read('src/Ample.Cli/HistoryCliCommands.cs').includes(`FluxLine = "AMPLE FLUX — ${brand.TAGLINE}"`));
});

test('only the name changed: Redux keeps its own, and what is stored stays as it was', () => {
  const window = read('src/Ample.Serendipity/MainWindow.xaml');
  assert.ok(window.includes('Header="AMPLE _Redux"'), 'the journal is still AMPLE Redux');
  assert.ok(window.includes('ContentId="source-control"'), 'the id of the panel in a saved layout');
  const system = read('src/Ample.Serendipity/AmpleSourceControl.cs');
  assert.ok(system.includes('ProviderId = "ample"'), 'the name in .ample/source-control.json');
  assert.ok(system.includes('Name => "AMPLE Flux"'));
});

// Review of #3672, point 1: Flux is the name of the source control that comes with AMPLE, not of source control. The menus, the panel, the status bar, the
// wizard and the settings of the Studio serve every system, so their words say "source control". A new text with "Flux" in one of them fails here.
test('only the places of AMPLE Flux itself say Flux in the Studio and in the menus of the web', () => {
  const own = {
    'AmpleSourceControl.cs': ['"AMPLE Flux"'],
    'SourceControlPanel.cs': ['"AMPLE Flux is the source control that comes with AMPLE."'],
    'FluxMark.cs': null,   // the mark and the wordmark themselves
  };
  const folder = path.join(root, 'src/Ample.Serendipity');
  const found = [];
  for (const file of fs.readdirSync(folder).filter((f) => f.endsWith('.cs') || f.endsWith('.xaml'))) {
    if (own[file] === null) continue;
    for (const line of fs.readFileSync(path.join(folder, file), 'utf8').split('\n')) {
      if (/^\s*(\/\/|<!--)/.test(line)) continue;
      for (const text of line.match(/"[^"]*Flux[^"]*"/g) ?? []) {
        if (/^"(ViewFluxItem|SourceControlFluxMark)"$/.test(text) || (own[file] ?? []).includes(text)) continue;
        found.push(`${file}: ${text}`);
      }
    }
  }
  assert.deepEqual(found, []);
  assert.ok(!/Flux/.test(read('web/lib/menubar-plan.mjs')), 'the menus of the web are those of the Studio');
});

// Review of #3672, point 3: the check looked at the SVG files only, and a run whose PNG files could not be made ended as a success.
test('the check of docs/brand covers the PNG files, by kind and by size', () => {
  assert.equal(brand.pngFiles.length, 28);
  assert.deepEqual(brand.stale(), []);
  const copy = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-brand-'));
  try {
    fs.cpSync(path.join(root, 'docs/brand'), copy, { recursive: true });
    fs.rmSync(path.join(copy, 'flux/flux-mark-64.png'));
    fs.writeFileSync(path.join(copy, 'redux/redux-tile-32.png'), 'no picture');
    fs.copyFileSync(path.join(copy, 'flux/flux-tile-16.png'), path.join(copy, 'flux/flux-tile-512.png'));
    assert.deepEqual(brand.stale(copy), ['flux/flux-mark-64.png (missing)', 'flux/flux-tile-512.png (16x16, not 512x512)', 'redux/redux-tile-32.png (no PNG)']);
  } finally {
    fs.rmSync(copy, { recursive: true, force: true });
  }
});

test('a set whose PNG files cannot be made is a failure, and says how far it came', async () => {
  const out = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-brand-'));
  try {
    const said = [];
    const noBrowser = async () => { throw new Error('no browser here'); };
    assert.equal(await brand.make({ brand: out, chromium: noBrowser, say: (t) => said.push(t), complain: (t) => said.push(t) }), 1);
    assert.match(said.join('\n'), /^FAILED: 0 of 28 PNG files were made \(no browser here\)/);
    assert.ok(brand.stale(out).some((f) => f.endsWith('(missing)')), 'the check names the set as not complete');
    said.length = 0;
    assert.equal(await brand.make({ brand: out, svgOnly: true, chromium: noBrowser, say: (t) => said.push(t), complain: (t) => said.push(t) }), 0);
    assert.match(said.join('\n'), /PNG files were not made \(--svg-only\)/);
  } finally {
    fs.rmSync(out, { recursive: true, force: true });
  }
});

// Review of #3672 (contrast): the bright colours of the mark had 1.6 to 2.9 against white and against the blue status bar. The ratios are counted here from
// the colours in the code, for every theme of the web Studio: the mark needs 3.0 (a graphic), the name 4.5 (small text).
test('the mark and the name stand out against the fill of every theme of the web Studio', () => {
  const part = (v) => (v / 255 <= 0.03928 ? v / 255 / 12.92 : ((v / 255 + 0.055) / 1.055) ** 2.4);
  const light = (hex) => {
    const h = hex.replace('#', '');
    const full = h.length === 3 ? [...h].map((c) => c + c).join('') : h;
    return 0.2126 * part(parseInt(full.slice(0, 2), 16)) + 0.7152 * part(parseInt(full.slice(2, 4), 16)) + 0.0722 * part(parseInt(full.slice(4, 6), 16));
  };
  const ratio = (a, b) => (Math.max(light(a), light(b)) + 0.05) / (Math.min(light(a), light(b)) + 0.05);
  const tokens = read('web/styles/tokens.css');
  const css = read('web/styles/extra.css');
  const themes = [...tokens.matchAll(/:root(?:\[data-theme="([a-z-]+)"\])?\s*\{[^}]*?--panel:(#[0-9a-f]{3,6})/g)].map((m) => ({ name: m[1] ?? 'dark', panel: m[2] }));
  assert.ok(themes.length >= 4 && themes.some((t) => t.name === 'light'), 'every theme of tokens.css is read');
  const deep = css.match(/\[data-theme="light"\] \.brand-name b\{background-image:linear-gradient\(90deg,(#[0-9a-f]{6}),(#[0-9a-f]{6})\)/);
  const deepDot = css.match(/\[data-theme="light"\] \.brand-mark circle[^{]*\{fill:(#[0-9a-f]{6})\}/)[1];
  assert.ok(css.includes(`#brand-flow stop:first-child{stop-color:${deep[1]}}`) && css.includes(`#brand-flow stop:last-child{stop-color:${deep[2]}}`), 'mark and name share the pair');
  for (const { name, panel } of themes) {
    const [from, to, dot] = name === 'light' ? [deep[1], deep[2], deepDot] : [brand.CYAN, brand.MAGENTA, brand.GREEN];
    for (const colour of [from, to]) assert.ok(ratio(colour, panel) >= 4.5, `${name}: ${colour} on ${panel} is ${ratio(colour, panel).toFixed(2)}`);
    assert.ok(ratio(dot, panel) >= 3, `${name}: the dot ${dot} on ${panel} is ${ratio(dot, panel).toFixed(2)}`);
  }
  // a status bar has a fill of its own in some themes: there the mark takes the colour of the text of the bar
  const bar = read('web/index.html').match(/<span id="sb-flux"[\s\S]*?<\/svg>/)[0];
  assert.ok(bar.includes('stroke="currentColor"') && bar.includes('fill="currentColor"') && !bar.includes('brand-flow'));
  const studioBar = flat(read('src/Ample.Serendipity/MainWindow.xaml')).match(/<Viewbox x:Name="SourceControlFluxMark"[\s\S]*?<\/Viewbox>/)[0];
  assert.ok(studioBar.includes('Stroke="White"') && studioBar.includes('Fill="White"') && !studioBar.includes('GradientStop'));
});

// Owner, 2026-12-30: the deep green is for the dot only. It has 4.43 on a light panel: enough for a graphic (3.0), too little for text (4.5).
test('the deep green of the dot is never the colour of text', () => {
  const css = fs.readdirSync(path.join(root, 'web/styles')).filter((f) => f.endsWith('.css')).map((f) => read(`web/styles/${f}`)).join('\n');
  const uses = [...css.matchAll(/([^{}]*)\{([^{}]*#0a7f6e[^{}]*)\}/gi)];
  assert.equal(uses.length, 1, 'one rule of the web styles uses it');
  assert.match(uses[0][1], /\.brand-mark circle/);
  assert.match(uses[0][2].trim(), /^fill:#0a7f6e$/i);
  const studio = read('src/Ample.Serendipity/FluxMark.cs');
  assert.equal((studio.match(/0x0a, 0x7f, 0x6e/g) ?? []).length, 1, 'one place in the Studio: Deep.Dot');
  assert.ok(!/Foreground[^;\n]*Dot/.test(studio) && !/Wordmark[\s\S]*?Green[\s\S]*?\n    }/.test(studio.slice(studio.indexOf('TextBlock Wordmark'))), 'the name is not drawn with the dot colour');
  const others = fs.readdirSync(path.join(root, 'src/Ample.Serendipity')).filter((f) => /\.(cs|xaml)$/.test(f) && f !== 'FluxMark.cs')
    .filter((f) => /0a7f6e|0x0a, 0x7f, 0x6e/i.test(read(`src/Ample.Serendipity/${f}`)));
  assert.deepEqual(others, []);
});
