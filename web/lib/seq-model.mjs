// What the sequencer workspace reads from a .seq text and from the lanes of the block, to draw them. Twin of SequenceFile in src/Ample.Language (the same grammar).
// Nothing here writes a sequence: every edit is a song edit of src/Ample.Language/SongEdits (docs/song-edits.md), asked through web/app/text-edits.js. @ample:sequencer

export const TYPES = ['drum', 'loop', 'notes', 'bass', 'piano', 'guitar', 'gm', 'llama'];
export const LANES = 8;
/** The last bar and the highest track of a clip (SequenceEdits.MaxBar, MaxTrack): a drag stops there, a number that is typed past it is refused by the edit. */
export const MAX_BAR = 99999;
export const MAX_TRACK = 999;
/** The bar nearest to one that a drag or a key asks for. */
export const barInside = (bar) => Math.max(1, Math.min(MAX_BAR, Math.round(bar)));
/** The whole number that a person typed (twin of SequenceEdits.WholeOf), or null when it is none. */
export const wholeOf = (typed) => {
  const text = String(typed ?? '').trim(), n = Number(text);
  return /^[+-]?\d{1,10}$/.test(text) && text.length <= 10 && Math.abs(n) < 2 ** 31 ? n : null;
};
export const NAME = /^[A-Za-z0-9_-]{1,60}$/;

const words = (line) => {
  const out = [];
  let cur = '', quoted = false;
  for (const c of line) {
    // quotes-ok: a sequence has no escape
    if (c === '"') { quoted = !quoted; cur += c; } else if (/\s/.test(c) && !quoted) { if (cur) { out.push(cur); cur = ''; } } else cur += c;
  }
  if (cur) out.push(cur);
  return out;
};

/** A whole number as the engine reads it: digits only (no sign, no point, no exponent); anything else is NaN. */
const whole = (text) => (/^\d+$/.test(String(text ?? '')) ? Number(text) : NaN);

function settingsOf(list, line) {
  const settings = {};
  for (const w of list) {
    const eq = w.indexOf('=');
    if (eq <= 0) throw new Error(`line ${line}: '${w}' must look like key=value`);
    settings[w.slice(0, eq)] = w.slice(eq + 1).replace(/^"+|"+$/g, '');
  }
  return settings;
}

/** Reads a .seq text. Returns { seq } or { error } with the line of the mistake. */
export function parseSeq(text) {
  const seq = { channels: [], patterns: [], clips: [], sections: [], markers: [], loop: null, intro: [], playlistNotes: [], footer: [] };
  let pending = [];   // comment lines wait here for the line they stand above
  const take = () => { if (!pending.length) return undefined; const t = pending; pending = []; return t; };
  const withNotes = (item, notes) => (notes ? { ...item, notes } : item);
  try {
    let mode = 'top', header = false, n = 0;
    for (const raw of String(text ?? '').replace(/\r\n/g, '\n').split('\n')) {
      n++;
      const line = raw.replace(/\s+$/, ''), trimmed = line.trim();
      if (!trimmed) continue;
      if (trimmed.startsWith('#')) { pending.push(trimmed); continue; }
      if (!header) { if (trimmed !== 'sequencer 1') throw new Error('the file must start with the line: sequencer 1'); header = true; seq.intro = take() ?? []; continue; }
      const w = words(trimmed);
      if (!/^\s/.test(line)) {
        if (w[0] === 'channel') {
          if (w.length < 3 || !NAME.test(w[1]) || !TYPES.includes(w[2])) throw new Error(`line ${n}: a channel looks like: channel kick drum sample=samples/kick.wav`);
          if (seq.channels.some((c) => c.name === w[1])) throw new Error(`line ${n}: the channel '${w[1]}' is defined twice`);
          seq.channels.push(withNotes({ name: w[1], type: w[2], settings: settingsOf(w.slice(3), n) }, take()));
          mode = 'top';
        } else if (w[0] === 'pattern') {
          if (w.length < 2 || !NAME.test(w[1])) throw new Error(`line ${n}: a pattern looks like: pattern verse bars=4`);
          if (seq.patterns.some((p) => p.name === w[1])) throw new Error(`line ${n}: the pattern '${w[1]}' is defined twice`);
          const s = settingsOf(w.slice(2), n);
          const from = s.from ?? '';
          if (from) {
            const base = seq.patterns.find((x) => x.name === from);
            if (!base) throw new Error(`line ${n}: the pattern '${w[1]}' is a variation of '${from}', which must be defined before it`);
            if (base.from) throw new Error(`line ${n}: '${from}' is itself a variation: a variation starts from a plain pattern`);
          }
          const bars = s.bars === undefined ? (from ? seq.patterns.find((x) => x.name === from).bars : 1) : whole(s.bars);
          if (!Number.isInteger(bars) || bars < 1 || bars > 999) throw new Error(`line ${n}: bars must be a whole number from 1 to 999`);
          seq.patterns.push(withNotes({ name: w[1], bars, color: s.color ?? '', rows: {}, from }, take()));
          mode = 'pattern';
        } else if (w[0] === 'playlist') { seq.playlistNotes = take() ?? []; mode = 'playlist'; }
        else throw new Error(`line ${n}: unknown line '${w[0]}': channel, pattern or playlist`);
        continue;
      }
      if (mode === 'pattern') {
        const space = trimmed.indexOf(' ');
        const pattern = seq.patterns[seq.patterns.length - 1], channel = space < 0 ? trimmed : trimmed.slice(0, space);
        pattern.rows[channel] = space < 0 ? '' : trimmed.slice(space + 1).trim();
        const rowNotes = take();
        if (rowNotes) (pattern.rowNotes ??= {})[channel] = rowNotes;
      } else if (mode === 'playlist') {
        const s = settingsOf(w.slice(w[0] === 'loop' ? 1 : 2), n);
        const int = (k) => { const v = whole(s[k]); return v >= 1 && v <= 99999 ? v : null; };
        if (w[0] === 'clip') {
          if (!NAME.test(w[1] ?? '') || int('at') === null || int('for') === null) throw new Error(`line ${n}: a clip looks like: clip verse track=1 at=1 for=4`);
          seq.clips.push(withNotes({ pattern: w[1], track: int('track') ?? 1, at: int('at'), bars: int('for') }, take()));
        } else if (w[0] === 'marker') {
          if (!w[1] || int('at') === null) throw new Error(`line ${n}: a marker looks like: marker Drop at=9`);
          seq.markers.push(withNotes({ name: w[1], at: int('at') }, take()));
        } else if (w[0] === 'loop') {
          if (int('at') === null || int('for') === null) throw new Error(`line ${n}: the loop looks like: loop at=1 for=4`);
          if (seq.loop) throw new Error(`line ${n}: there can be only one loop line`);
          seq.loop = withNotes({ at: int('at'), bars: int('for') }, take());
        } else if (w[0] === 'section') {
          if (!w[1] || int('at') === null || int('for') === null) throw new Error(`line ${n}: a section looks like: section Verse at=1 for=8 color=#4a90d9`);
          seq.sections.push(withNotes({ name: w[1], at: int('at'), bars: int('for'), color: s.color ?? '' }, take()));
        } else throw new Error(`line ${n}: unknown playlist line '${w[0]}': clip, section, marker or loop`);
      } else throw new Error(`line ${n}: an indented line belongs under a pattern or the playlist`);
    }
    seq.footer = pending;
    if (!header) throw new Error('the file must start with the line: sequencer 1');
  } catch (e) { return { error: String(e.message || e) }; }
  return { seq };
}

/** The lanes text of the block as { 1: ['kick'], 2: ['hat', 'lead'] }; `all` means every channel. */
export function parseLanes(text, channels) {
  const lanes = {};
  for (const part of String(text ?? '').trim().replace(/^"|"$/g, '').split(/[\s,]+/).filter(Boolean)) {
    const m = /^lane(\d)=(.+)$/.exec(part);
    if (!m || Number(m[1]) < 1 || Number(m[1]) > LANES) continue;
    const names = m[2].split('+').filter(Boolean);
    lanes[Number(m[1])] = names.includes('all') ? channels.map((c) => c.name) : names;
  }
  return lanes;
}

/** Whether the build plays a channel: it is not muted, and when a channel has solo on, it is one of those. */
export const isHeard = (seq, channel) => channel.settings.mute !== 'on' && (channel.settings.solo === 'on' || !seq.channels.some((c) => c.settings.solo === 'on'));

/** The rows a pattern really plays: the rows of its base with its own rows on top (a row that is just - silences the channel). */
export function rowsOf(seq, pattern) {
  const rows = {};
  const base = pattern.from ? seq.patterns.find((p) => p.name === pattern.from) : null;
  if (base) Object.assign(rows, base.rows);
  for (const [k, v] of Object.entries(pattern.rows)) { if (pattern.from && v.trim() === '-') delete rows[k]; else rows[k] = v; }
  return rows;
}

/** The song bar that plays at an output bar: inside or after the loop range the range repeats. */
export const sourceBar = (seq, bar) => (seq.loop && bar >= seq.loop.at ? seq.loop.at + ((bar - seq.loop.at) % seq.loop.bars) : bar);

/** The names that leave with a pattern: the pattern, its variations and the variations of those (a variation cannot outlive its base). */
function patternFamily(seq, name) {
  const gone = new Set([name]);
  for (let grew = true; grew;) {
    grew = false;
    for (const p of seq.patterns) if (p.from && gone.has(p.from) && !gone.has(p.name)) { gone.add(p.name); grew = true; }
  }
  return gone;
}

/** What deleting a pattern takes with it, for the question before it happens: the variations (names) and the number of clips in the playlist. */
export function deletePatternImpact(seq, name) {
  const gone = patternFamily(seq, name);
  return { variations: seq.patterns.filter((p) => gone.has(p.name) && p.name !== name).map((p) => p.name), clips: seq.clips.filter((c) => gone.has(c.pattern)).length };
}

/** The bars of a drum row as written, whitespace removed; a missing bar repeats from the first one, as the server reads them. */
const writtenBars = (row, bars) => {
  const groups = String(row ?? '').split('|').map((g) => g.replace(/\s+/g, ''));
  return Array.from({ length: bars }, (_, i) => groups[i % groups.length] || '');
};

/** How many steps the server plays for a bar as written: 12, 24 or 32 characters are that many steps (triplets, thirty-seconds), any other bar has the steps of the meter. */
export const stepsOfBar = (written, sixteenths = 16) => (written.length === 12 || written.length === 24 || written.length === 32 ? written.length : Math.max(1, sixteenths));

/**
 * The steps of a drum row as one string per bar, each as long as the server plays it (Sequencer.cs: `stepsOfBar`, a shorter bar repeats); a missing bar
 * repeats from the first one. `sixteenths` is the number of sixteenths in a bar of the song (16 in 4/4, 12 in 3/4, 20 in 5/4: meter.mjs stepsPerBar).
 */
export function barsOfRow(row, bars, sixteenths = 16) {
  return writtenBars(row, bars).map((g) => Array.from({ length: stepsOfBar(g, sixteenths) }, (_, s) => g[s % (g.length || 1)] ?? '.').join(''));
}

/** The look of a step cell: 'beat' on a beat, 'eighth' half way between beats, else 'sixteenth'; for any number of steps in a bar (12 triplets, 32nds, 3/4). */
export function stepClass(step, steps, beats = 4) {
  const perBeat = steps / Math.max(1, beats);
  const near = (value) => Math.abs(value - Math.round(value)) < 1e-9;
  if (near(step / perBeat)) return 'beat';
  return near((step * 2) / perBeat) ? 'eighth' : 'sixteenth';
}

/** The number of bars the playlist covers (the end of the last clip, at least 1). */
export const songBars = (seq) => seq.clips.reduce((m, c) => Math.max(m, c.at + c.bars - 1), 1);

/** Problems the engine would report: a clip of a pattern that does not exist, a row of a channel that does not exist. */
export function check(seq) {
  const problems = [];
  for (const c of seq.clips) if (!seq.patterns.some((p) => p.name === c.pattern)) problems.push(`a clip names the pattern '${c.pattern}', which is not defined`);
  for (const p of seq.patterns) for (const k of Object.keys(p.rows)) if (!seq.channels.some((c) => c.name === (k.endsWith('.events') ? k.slice(0, -'.events'.length) : k))) problems.push(`the pattern '${p.name}' has a row for '${k}', which is not a channel`);
  return problems;
}

/** The playlist track numbers in use, at least `min` of them. */
export const trackCount = (seq, min = 4) => Math.max(min, ...seq.clips.map((c) => c.track));
