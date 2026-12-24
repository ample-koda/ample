// Makes the files of AMPLE Tracker that both languages must share to the bit and that no person writes: the band-limited steps of the Amiga's
// sound chip (Paula), and the places of every number in the state of the player (src/Ample.Tracker/Playing/layout.json).
// Run: node tools/gen-tracker-tables.mjs; node tools/gen-tracker-tables.mjs --check says what is out of date.
// After OpenMPT soundlib/Paula.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt): the filters and the way to make a step without delay.
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { exp, sin, cos } from '../web/lib/deterministic-math.mjs';
import { logsLog2 } from '../web/lib/tracker/foundations/logs.mjs';

const CLOCK = 3546895;      // Hz, a PAL Amiga
export const STEPS = 2048;  // clocks that a step takes to settle
export const SCALE = 1 << 17;

function bessel(y) {
  let sum = 1, term = 1;
  const half = y * y / 4;
  for (let k = 1; k <= 40; k++) {
    term *= half / (k * k);
    sum += term;
  }
  return sum;
}

// A sinc of 2048 clocks under a Kaiser window that lets through what is below the cutoff.
function kaiser(hertz, beta) {
  const cutoff = hertz / CLOCK * 2, all = bessel(beta), turn = Math.PI * cutoff, middle = STEPS / 2, out = new Float64Array(STEPS);
  for (let i = 0; i < STEPS; i++) {
    const x = i - middle;
    const value = x === 0 ? 1 : sin(x * turn) * bessel(beta * Math.sqrt(Math.max(0, 1 - x * x / (middle * middle)))) / (all * x * turn);
    out[i] = value * cutoff;
  }
  return out;
}

// The Fourier transform in place; way -1 goes there and 1 goes back (without the division by the length).
export function fourier(re, im, way) {
  const n = re.length;
  for (let i = 1, j = 0; i < n; i++) {
    let bit = n >> 1;
    for (; j & bit; bit >>= 1) j ^= bit;
    j ^= bit;
    if (i < j) {
      [re[i], re[j]] = [re[j], re[i]];
      [im[i], im[j]] = [im[j], im[i]];
    }
  }
  for (let size = 2; size <= n; size *= 2) {
    const half = size / 2;
    for (let k = 0; k < half; k++) {
      const c = cos(2 * Math.PI * k / size), s = way * sin(2 * Math.PI * k / size);
      for (let a = k; a < n; a += size) {
        const b = a + half, x = re[b] * c - im[b] * s, y = re[b] * s + im[b] * c;
        re[b] = re[a] - x;
        im[b] = im[a] - y;
        re[a] += x;
        im[a] += y;
      }
    }
  }
}

// The filter with the same loudness at every pitch and its energy as early as it can be, by the real cepstrum.
function early(filter) {
  const n = 16384, re = new Float64Array(n), im = new Float64Array(n);
  re.set(filter);
  fourier(re, im, -1);
  for (let i = 0; i < n; i++) {
    const loud = Math.max(1e-30, re[i] * re[i] + im[i] * im[i]);
    re[i] = logsLog2(loud) / 2 * Math.LN2;
    im[i] = 0;
  }
  fourier(re, im, 1);
  for (let i = 0; i < n; i++) {
    const keep = i === 0 || i === n / 2 ? 1 : i < n / 2 ? 2 : 0;
    re[i] = re[i] / n * keep;
    im[i] = 0;
  }
  fourier(re, im, -1);
  for (let i = 0; i < n; i++) {
    const loud = exp(re[i]), turn = im[i];
    re[i] = loud * cos(turn);
    im[i] = loud * sin(turn);
  }
  fourier(re, im, 1);
  return Float64Array.from({ length: STEPS }, (_, i) => re[i] / n);
}

// A filter of two poles that has settled on the first value before it runs.
function run(filter, [b0, b1, b2, a1, a2]) {
  let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
  const step = (x) => {
    const y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
    [x2, x1, y2, y1] = [x1, x, y1, y];
    return y;
  };
  for (let i = 0; i < 10000; i++) step(filter[0]);
  return filter.map(step);
}

function lowpass(hertz) {
  const turn = 2 * Math.PI * hertz / CLOCK, part = 1 / (1 + 1 / turn);
  return [part, 0, 0, part - 1, 0];
}

// The filter behind the power light: 3275 Hz, two poles, 0.7 dB flatter than Butterworth at its corner.
function light() {
  const x = Math.PI * 3275 / CLOCK, w = sin(x) / cos(x), damp = Math.SQRT2 * exp(0.7 / 20 * Math.LN10);
  const down = 1 + damp * w + w * w;
  return [w * w / down, 2 * w * w / down, w * w / down, 2 * (w * w - 1) / down, (1 - damp * w + w * w) / down];
}

// The step that is left after so many clocks: from the whole step to nothing.
function step(filter) {
  const total = filter.reduce((sum, x) => sum + x, 0);
  let sum = -total;
  const line = Array.from(filter, (x) => (sum += x)), scale = SCALE / (line.at(-1) - line[0]);
  return line.map((x) => {
    const value = Math.floor(-x * scale + 0.5);
    return value === 0 ? 0 : value;
  });
}

export function paulaTables() {
  const a500 = early(kaiser(21000, 8)), a1200 = early(kaiser(21000, 9));
  const off500 = run(a500, lowpass(4900)), off1200 = run(a1200, lowpass(32000));
  return {
    A500: step(off500), A500Light: step(run(off500, light())), A1200: step(off1200), A1200Light: step(run(off1200, light())), Plain: step(a1200),
  };
}

const TABLES = {
  A500: 'An Amiga 500: its fixed filter of 4.9 kHz.',
  A500Light: 'An Amiga 500 with the filter of the power light on.',
  A1200: 'An Amiga 1200: a little loss above 32 kHz.',
  A1200Light: 'An Amiga 1200 with the filter of the power light on.',
  Plain: 'The chip without the filters of a computer.',
};
const FROM = 'tools/gen-tracker-tables.mjs';

function wrap(numbers, indent) {
  const lines = [];
  let line = indent;
  for (const x of numbers) {
    const next = `${x},`;
    if (line.length + next.length > 138) {
      lines.push(line.trimEnd());
      line = indent;
    }
    line += next + ' ';
  }
  lines.push(line.trimEnd());
  return lines.join('\n');
}

function tablesCs(tables) {
  const parts = Object.entries(tables).map(([name, t]) =>
    `    /// <summary>${TABLES[name]}</summary>\n    internal static readonly int[] ${name} =\n    [\n${wrap(t, '        ')}\n    ];\n`);
  return `// <auto-generated> ${FROM} </auto-generated>\n// After OpenMPT soundlib/Paula.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).\nnamespace Ample.Tracker.Playing;\n\n`
    + `/// <summary>What is left of a step of the Amiga's sound chip after 0 to ${STEPS - 1} clocks, out of ${SCALE}.</summary>\n`
    + `internal static class PaulaTables\n{\n    /// <summary>The clocks that a step takes to settle.</summary>\n    internal const int Length = ${STEPS};\n\n${parts.join('\n')}}\n`;
}

function tablesJs(tables) {
  const parts = Object.entries(tables).map(([name, t]) => `  // ${TABLES[name]}\n  ${name}: Int32Array.of(\n${wrap(t, '    ')}\n  ),\n`);
  return `// Made by ${FROM}. Do not edit.\n// After OpenMPT soundlib/Paula.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).\n`
    + `export const PaulaTables = {\n  Length: ${STEPS},\n${parts.join('')}};\n`;
}

// Every record of the layout with the place of each number: { name, doc, count, fields: [{ name, count, doc, at }] }.
export function places(layout) {
  return layout.records.map((r) => {
    let at = 0;
    const fields = r.fields.map(([name, count, doc]) => {
      const f = { name, count, doc, at };
      at += count;
      return f;
    });
    const names = new Set(fields.map((f) => f.name));
    if (names.size !== fields.length) throw new Error(`${r.name} has a name twice`);
    return { name: r.name, doc: r.doc, count: at, fields };
  });
}

function layoutCs(records) {
  const text = records.map((r) => `/// <summary>${r.doc}</summary>\ninternal static class ${r.name}\n{\n`
    + r.fields.map((f) => `    /// <summary>${f.doc}</summary>\n    internal const int ${f.name} = ${f.at};\n\n`).join('')
    + `    /// <summary>The numbers of one record.</summary>\n    internal const int Size = ${r.count};\n}\n`);
  return `// <auto-generated> ${FROM} from layout.json </auto-generated>\nnamespace Ample.Tracker.Playing;\n\n${text.join('\n')}`;
}

function layoutJs(records) {
  const text = records.map((r) => `// ${r.doc}\nexport const ${r.name} = Object.freeze({\n`
    + r.fields.map((f) => `  ${f.name}: ${f.at}, // ${f.doc}\n`).join('') + `  Size: ${r.count},\n});\n`);
  return `// Made by ${FROM} from src/Ample.Tracker/Playing/layout.json. Do not edit.\n${text.join('\n')}`;
}

const root = new URL('../', import.meta.url);

export function files() {
  const layout = places(JSON.parse(readFileSync(new URL('src/Ample.Tracker/Playing/layout.json', root), 'utf8'))), tables = paulaTables();
  return {
    'src/Ample.Tracker/Playing/PaulaTables.g.cs': tablesCs(tables),
    'src/Ample.Tracker/Playing/Layout.g.cs': layoutCs(layout),
    'web/lib/tracker/playing/paula-tables.g.mjs': tablesJs(tables),
    'web/lib/tracker/playing/layout.g.mjs': layoutJs(layout),
  };
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const check = process.argv.includes('--check');
  let wrong = 0;
  for (const [name, text] of Object.entries(files())) {
    const path = new URL(name, root);
    if (!check) {
      writeFileSync(path, text);
      console.log(`written ${name}`);
      continue;
    }
    let now = '';
    try {
      now = readFileSync(path, 'utf8').replaceAll('\r\n', '\n');
    } catch {
      // a file that is not there is out of date
    }
    if (now === text) continue;
    console.log(`error   ${name} is not what ${FROM} makes: run it`);
    wrong++;
  }
  if (check && !wrong) console.log('the tables of AMPLE Tracker are up to date');
  process.exitCode = wrong ? 1 : 0;
}
