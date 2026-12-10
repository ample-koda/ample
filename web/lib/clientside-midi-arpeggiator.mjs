import { StableRng } from './stable-rng.mjs';
import { continuedPieces } from './note-frames.mjs';

const integer = (value, fallback) => Number.isFinite(Number.parseInt(value, 10)) ? Number.parseInt(value, 10) : fallback;
const upDown = (index, count) => { const cycle = Math.max(1, (count * 2) - 2), position = index % cycle; return position < count ? position : cycle - position; };

// the notes with every tied piece joined to the note of its pitch and channel that ends where it starts (twin of MidiEffects.JoinTied)
function joinTied(notes, barBeats) {
  const at = (n) => ((integer(n.bar, 1) - 1) * barBeats) + Number(n.beat || 0), pieces = continuedPieces(notes, barBeats), held = new Map(), kept = [];
  for (const note of [...notes].sort((a, b) => at(a) - at(b))) {
    const head = pieces.get(note);
    if (!head) { const copy = { ...note }; held.set(note, copy); kept.push(copy); continue; }
    const first = held.get(head);
    held.set(note, first);
    first.beats = Number(first.beats ?? 4) + Number(note.beats ?? 4);
    delete first.ticks;
  }
  return kept;
}

/**
 * Applies AMPLE's deterministic arpeggiator. Random mode requires the exact effective block seed. params are the played values (stepParams: an ample 1
 * arpeggiator gets ties join). ties join gives every step the tie mark of its first note, as 0.1.32; restrike joins a tied piece to its note first, so the
 * run goes on over the bar line (barBeats, the song's bar), and no step is tied (twin of MidiEffects.Arpeggio).
 */
export function arpeggiateMidiEvents(input, params, seed, barBeats = 4) {
  const root = JSON.parse(JSON.stringify(typeof input === 'string' ? JSON.parse(input) : input));
  if (params.enabled === 'off') return root;
  const step = ({ '1/4': 1, '1/8': 0.5, '1/32': 0.125 })[params.rate] || 0.25;
  const octaves = Math.max(1, Math.min(4, integer(params.octaves, 1))), gate = Math.max(10, Math.min(100, integer(params.gate, 80))), pattern = params.pattern || 'up';
  const rng = pattern === 'random' ? new StableRng(BigInt.asUintN(64, BigInt(seed)) ^ 0x415250454747494Fn) : null;
  const join = String(params.ties ?? 'restrike').trim().replace(/^"|"$/g, '') === 'join', bar = join ? 4 : barBeats;
  const groups = new Map();
  for (const note of join ? root.notes || [] : joinTied(root.notes || [], bar)) {
    const bar = integer(note.bar, 1), beat = Number(note.beat || 0), key = `${bar}:${beat}`;
    if (!groups.has(key)) groups.set(key, { bar, beat, notes: [] });
    groups.get(key).notes.push(note);
  }
  const output = [];
  for (const group of [...groups.values()].sort((a, b) => a.bar - b.bar || a.beat - b.beat)) {
    const pitches = [...new Set(group.notes.map((note) => integer(note.pitch, 60)))].sort((a, b) => a - b);
    const pool = Array.from({ length: octaves }, (_, octave) => pitches.map((pitch) => pitch + (12 * octave))).flat(), template = group.notes[0];
    const total = Number(template.beats ?? 4), count = Math.floor(total / step);
    for (let index = 0; index < count && (!join || group.beat + (index * step) < 4); index++) {
      if (output.length >= 20000) throw new RangeError('The local arpeggiator preview exceeds 20,000 notes.');
      const pitchIndex = pattern === 'down' ? pool.length - 1 - (index % pool.length)
        : pattern === 'updown' ? upDown(index, pool.length)
          : pattern === 'random' ? Number(rng.next() >> 40n) % pool.length : index % pool.length;
      const position = group.beat + (index * step), bars = join ? 0 : Math.floor(position / bar);
      const note = { ...template, pitch: Math.max(0, Math.min(127, pool[pitchIndex])), beat: position - (bars * bar), beats: Math.round(step * gate / 100 * 1000) / 1000 };
      if (bars > 0) note.bar = group.bar + bars;
      if (!join) delete note.tie;
      delete note.tick; delete note.ticks; output.push(note);
    }
  }
  return { ...root, notes: output };
}
