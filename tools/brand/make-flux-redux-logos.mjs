#!/usr/bin/env node
// The identity of AMPLE Flux and of AMPLE Redux: for each the mark, the tile, the wordmark and the lockups, as SVG, and the
// mark and the tile as PNG, in docs/brand/flux and docs/brand/redux. AMPLE Flux is the name of AMPLE's own source control
// ("Try anything, keep everything."); AMPLE Redux is the journal that records every edit by itself. They are two
// technologies that belong together, so the two marks are one family: the same line, the same colours, the same dots.
//
// The mark is an F drawn as a history: the idea starts at the green dot (the green of the note in the AMPLE logo),
// the line of the work goes up, and two branches flow away from it to the right, each ending in a checkpoint.
// The other concepts that were tried are kept here as `concepts`, for the review page; only the chosen one is written
// as the identity.
// The Redux mark is an R drawn the same way: the work goes up from the same green dot, the bowl comes back to the line
// (every edit can be gone back to), and the leg goes on to now.
//
// Usage: node tools/brand/make-flux-redux-logos.mjs   (needs @playwright/test for the PNG files; without it it fails, or writes the SVG files alone with --svg-only)
//        node tools/brand/make-flux-redux-logos.mjs --check   fails when a file in docs/brand/flux or docs/brand/redux differs from what this writes
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');

export const GREEN = '#19e3c8';
export const CYAN = '#2de2ff';
export const MAGENTA = '#ff4fd8';
export const NIGHT = '#0d0d22';
export const TAGLINE = 'Try anything, keep everything.';
export const REDUX_LINE = 'Every edit, kept by itself.';

/** The lines of the mark on a 64 grid: the work that goes up and bends into the upper branch, and the lower branch. */
export const MARK_LINES = ['M18 50 V25 C18 17 23 13 31 13 H45', 'M18 41 C18 34 22 30 29 30 H37'];
/** The dots: where the idea starts, and the checkpoint at the end of each branch. */
export const MARK_DOTS = [{ x: 18, y: 50, r: 4.6, start: true }, { x: 46, y: 13, r: 3.6 }, { x: 38, y: 30, r: 3.6 }];
/** The small mark (16 pixels and less): thicker lines, and only the dot of the start. */
export const SMALL_LINES = ['M18 50 V26 C18 17 23 14 31 14 H48', 'M18 42 C18 35 22 32 29 32 H40'];
/** The Redux mark: the work that goes up and turns back to the line as the bowl of an R, and the leg that goes on to now. */
export const REDUX_LINES = ['M18 50 V14 H33 A9.5 9.5 0 0 1 33 33 H18', 'M31 33 L44 50'];
export const REDUX_DOTS = [{ x: 18, y: 50, r: 4.6, start: true }, { x: 44, y: 50, r: 3.6 }];
export const REDUX_SMALL_LINES = ['M18 50 V15 H32 A10 10 0 0 1 32 35 H18', 'M31 35 L45 51'];

const defs = `<defs><linearGradient id="flux" x1="0" y1="1" x2="1" y2="0">`
  + `<stop offset="0" stop-color="${CYAN}"/><stop offset="1" stop-color="${MAGENTA}"/></linearGradient></defs>`;
const line = (d, stroke, width) => `<path d="${d}" fill="none" stroke="${stroke}" stroke-width="${width}" stroke-linecap="round" stroke-linejoin="round"/>`;
const dot = (d, fill) => `<circle cx="${d.x}" cy="${d.y}" r="${d.r}" fill="${fill}"/>`;

/** A mark in colour: the lines in the AMPLE gradient, the start in green. */
const colourOf = (lines, dots) => lines.map((d) => line(d, 'url(#flux)', 5)).join('') + dots.map((d) => dot(d, d.start ? GREEN : MAGENTA)).join('');
/** A mark in one colour (the colour of the text around it). */
const monoOf = (lines, dots, ink = 'currentColor') => lines.map((d) => line(d, ink, 5)).join('') + dots.map((d) => dot(d, ink)).join('');
/** A small mark in one colour: thicker lines, and only the dot of the start. */
const smallOf = (lines, dots, ink = 'currentColor') => lines.map((d) => line(d, ink, 7)).join('') + dot({ ...dots[0], r: 6 }, ink);

const svg = (inner, w = 64, h = 64, size = 256, needsDefs = true) =>
  `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${w} ${h}" width="${Math.round(size * (w / h))}" height="${size}">`
  + `${needsDefs ? defs : ''}${inner}</svg>\n`;
const FONT = `font-family="'Segoe UI', Inter, 'Helvetica Neue', Arial, sans-serif"`;
const words = (x, y, size, ink, soft, word) => `<text x="${x}" y="${y}" ${FONT} font-size="${size}" letter-spacing="${size * 0.08}" fill="${soft}">`
  + `<tspan font-weight="300">AMPLE</tspan><tspan font-weight="700" fill="${ink}" dx="${size * 0.3}">${word.toUpperCase()}</tspan></text>`;
const tagline = (x, y, size, ink, text) => `<text x="${x}" y="${y}" ${FONT} font-size="${size}" fill="${ink}">${text}</text>`;

/** The two members of the family. */
const family = {
  flux: { word: 'Flux', line: TAGLINE, lines: MARK_LINES, dots: MARK_DOTS, small: SMALL_LINES, wide: 132 },
  redux: { word: 'Redux', line: REDUX_LINE, lines: REDUX_LINES, dots: REDUX_DOTS, small: REDUX_SMALL_LINES, wide: 160 },
};

/** Every SVG file of one member, by file name. */
const filesOf = (key) => {
  const f = family[key];
  const colour = colourOf(f.lines, f.dots);
  const lockup = (background, ink, soft) => svg(
    `${background ? `<rect width="300" height="64" rx="10" fill="${background}"/>` : ''}`
    + `<g transform="translate(6 6) scale(.8125)">${colour}</g>`
    + words(64, 31, 21, ink, soft, f.word) + tagline(64.6, 48, 10.2, soft, f.line), 300, 64, 128);
  const wordmark = (ink, mark) => svg(
    `<g transform="translate(2 4) scale(.875)">${mark}</g>`
    + `<text x="60" y="43" ${FONT} font-size="30" font-weight="600" letter-spacing="1" fill="${ink}">${f.word}</text>`, f.wide, 64, 64);
  return {
    [`${key}-mark.svg`]: svg(colour),
    [`${key}-mark-mono.svg`]: svg(monoOf(f.lines, f.dots), 64, 64, 256, false),
    [`${key}-mark-small.svg`]: svg(smallOf(f.small, f.dots), 64, 64, 16, false),
    [`${key}-tile.svg`]: svg(`<rect width="64" height="64" rx="14" fill="${NIGHT}"/>${colour}`),
    [`${key}-tile-light.svg`]: svg(`<rect width="64" height="64" rx="14" fill="#f4f5fb" stroke="#d5d8e6" stroke-width="1"/>${colour}`),
    [`${key}-wordmark.svg`]: wordmark('#f2f3fa', colour),
    [`${key}-wordmark-light.svg`]: wordmark('#16182c', colour),
    [`${key}-wordmark-mono.svg`]: wordmark('currentColor', monoOf(f.lines, f.dots)).replace(defs, ''),
    [`${key}-lockup-dark.svg`]: lockup(NIGHT, '#ffffff', '#b9bdd6'),
    [`${key}-lockup-light.svg`]: lockup('#f4f5fb', '#16182c', '#565a78'),
    [`${key}-lockup.svg`]: lockup(null, '#ffffff', '#b9bdd6'),
  };
};

/** The files of AMPLE Flux (docs/brand/flux) and of AMPLE Redux (docs/brand/redux). */
export const files = filesOf('flux');
export const reduxFiles = filesOf('redux');
const colourMark = () => colourOf(MARK_LINES, MARK_DOTS);

/** Concepts that were tried before this one was chosen (review page only; not part of the identity). */
export const concepts = {
  'A. Delta': {
    why: 'One stream that fans out into three: many possibilities from one idea. Reads as "share" or "wifi" when small.',
    svg: svg(['M12 32 H24 C34 32 36 14 52 14', 'M24 32 H52', 'M24 32 C34 32 36 50 52 50'].map((d) => line(d, 'url(#flux)', 5)).join('')
      + dot({ x: 12, y: 32, r: 4.6 }, GREEN)),
  },
  'B. Braid': {
    why: 'Two paths that part and meet again: branch and merge. Close to an infinity sign; says "loop" more than "versions".',
    svg: svg(['M10 32 C22 12 42 12 54 32', 'M10 32 C22 52 42 52 54 32'].map((d) => line(d, 'url(#flux)', 5)).join('')
      + dot({ x: 10, y: 32, r: 4.6 }, GREEN) + dot({ x: 54, y: 32, r: 3.8 }, MAGENTA)),
  },
  'C. Timelines': {
    why: 'Three lanes with checkpoints, one bending away. Honest, but it is the generic history graph that every tool draws.',
    svg: svg(['M12 20 H52', 'M12 34 H30 C38 34 38 48 46 48 H52'].map((d) => line(d, 'url(#flux)', 4)).join('')
      + [{ x: 12, y: 20 }, { x: 32, y: 20 }, { x: 52, y: 20 }, { x: 52, y: 48 }].map((d) => dot({ ...d, r: 3.6 }, MAGENTA)).join('')
      + dot({ x: 12, y: 34, r: 4.4 }, GREEN)),
  },
  'D. The F of branches (chosen)': {
    why: 'A letter and a history at once: the work goes up from the idea, two branches flow away, each ends in a checkpoint. '
      + 'Still an F at 16 pixels, and nothing like the mark of another source control tool.',
    svg: svg(colourMark()),
  },
};

const sets = [['flux', files], ['redux', reduxFiles]];
const count = sets.reduce((n, [, set]) => n + Object.keys(set).length, 0);
export const PNG_SIZES = [16, 32, 48, 64, 128, 256, 512];
/** Every PNG of the set, as folder/name with its size in pixels. */
export const pngFiles = sets.flatMap(([key]) => ['mark', 'tile'].flatMap((form) => PNG_SIZES.map((px) => ({ key, form, px, name: `${key}/${key}-${form}-${px}.png` }))));

/** What is wrong with the files of a brand folder: an SVG that is not what the script writes, a PNG that is missing, no PNG, or of another size. */
export function stale(brand = path.join(root, 'docs/brand')) {
  const wrong = [];
  for (const [key, set] of sets) {
    for (const [name, text] of Object.entries(set)) {
      const file = path.join(brand, key, name);
      if (!fs.existsSync(file) || fs.readFileSync(file, 'utf8') !== text) wrong.push(`${key}/${name}`);
    }
  }
  for (const { name, px } of pngFiles) {
    const file = path.join(brand, name);
    if (!fs.existsSync(file)) { wrong.push(`${name} (missing)`); continue; }
    const bytes = fs.readFileSync(file);
    const isPng = bytes.length > 24 && bytes.subarray(0, 8).equals(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]));
    if (!isPng) wrong.push(`${name} (no PNG)`);
    else if (bytes.readUInt32BE(16) !== px || bytes.readUInt32BE(20) !== px) wrong.push(`${name} (${bytes.readUInt32BE(16)}x${bytes.readUInt32BE(20)}, not ${px}x${px})`);
  }
  return wrong;
}

async function chromiumOfTheRepository() {
  const { createRequire } = await import('node:module');
  return createRequire(path.join(root, 'package.json'))('@playwright/test').chromium;
}

/**
 * Writes the set. The whole set is the SVG and the PNG files: when a PNG cannot be made the answer is 1 and the line says so, so a release step cannot
 * take half a set for a whole one. `svgOnly` asks for the SVG files alone (a machine without a browser), and says that the PNG files were not made.
 */
export async function make({ brand = path.join(root, 'docs/brand'), svgOnly = false, chromium = chromiumOfTheRepository, say = console.log, complain = console.error } = {}) {
  for (const [key, set] of sets) {
    fs.mkdirSync(path.join(brand, key), { recursive: true });
    for (const [name, text] of Object.entries(set)) fs.writeFileSync(path.join(brand, key, name), text);
  }
  if (svgOnly) {
    say(`${count} SVG files written; the ${pngFiles.length} PNG files were not made (--svg-only).`);
    return 0;
  }
  let png = 0;
  let browser;
  try {
    browser = await (await chromium()).launch();
    const page = await browser.newPage();
    const style = (px) => `<style>html,body{margin:0;background:transparent}svg{display:block;width:${px}px;height:${px}px}</style>`;
    for (const { key, form, px, name } of pngFiles) {
      const small = px <= 16 && form === 'mark';
      const text = small ? svg(smallOf(family[key].small, family[key].dots, 'url(#flux)')) : Object.fromEntries(sets)[key][`${key}-${form}.svg`];
      await page.setViewportSize({ width: px, height: px });
      await page.setContent(style(px) + text);
      await page.screenshot({ path: path.join(brand, name), omitBackground: true });
      png++;
    }
  } catch (error) {
    complain(`FAILED: ${png} of ${pngFiles.length} PNG files were made (${String(error.message).split('\n')[0]}). The ${count} SVG files are written; `
      + 'the set is not complete. With no browser on this machine: --svg-only.');
    return 1;
  } finally {
    await browser?.close();
  }
  say(`docs/brand/flux and docs/brand/redux: ${count} SVG and ${png} PNG files`);
  return 0;
}

const isMain = process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMain && process.argv.includes('--check')) {
  const wrong = stale();
  if (wrong.length) {
    console.error(`docs/brand is out of date (${wrong.join(', ')}): node tools/brand/make-flux-redux-logos.mjs`);
    process.exit(1);
  }
  console.log(`docs/brand/flux and docs/brand/redux: ${count} SVG and ${pngFiles.length} PNG files up to date (a PNG is checked by its kind and its size)`);
} else if (isMain) {
  process.exit(await make({ svgOnly: process.argv.includes('--svg-only') }));
}
