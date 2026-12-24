// The twin of src/Ample.Tracker/Notes/ClipNotes.cs: the same names, the same order of work, the same bits.

// One note as it sounds: the pieces that a glide or a vibrato made of it are one note with a line of pitches.
export class ClipNote {
  channel = 0;
  instrument = 0;
  pitch = 0;
  fine = 0;
  velocity = 0;
  pan = 0;
  from = 0;
  to = 0;
  places = [];
  cents = [];

}

// Joins the pieces of notes and writes the text of a `midi-clip`.
export const ClipNotes = {
  // The most points of a pitch curve, and the most characters of it, that a clip takes.
  MostPoints: 16,
  MostCurve: 256,
  // The latest place of a point, in millionths of a beat.
  MostPlace: 1_000_000_000,
};

// The pieces of one note put together, in the order the notes start.
export function clipNotesJoined(events) {
  let notes = [];
  let last = new Map();
  for (let i = 0; i < events.length; i++) {
    let e = events[i];
    if (e.tied && last.has(e.channel)) {
      let open = notes[last.get(e.channel)];
      open.places.push(e.frame);
      open.cents.push((e.pitch - open.pitch) * 100 + e.cents - open.fine);
      open.to = e.frame + e.frames;
      continue;
    }

    let note = new ClipNote();
    note.channel = e.channel;
    note.instrument = e.instrument;
    note.pitch = e.pitch;
    note.fine = e.cents;
    note.velocity = e.velocity;
    note.pan = e.pan;
    note.from = e.frame;
    note.to = e.frame + e.frames;
    note.places.push(e.frame);
    note.cents.push(0);
    last.set(e.channel, notes.length);
    notes.push(note);
  }

  return notes;
}

// One note as words, a piece in every bar it sounds in. The pieces share a tie, and the first has the curve.
export function clipNotesTextOf(note, grid, range, tie) {
  let from = grid.tickOf(note.from), to = Math.max(from + 1, grid.tickOf(note.to)), bar = grid.barTicks;
  let parts = Math.trunc(from / bar) !== Math.trunc((to - 1) / bar);
  let words = [];
  for (let at = from; at < to; ) {
    let line = (Math.trunc(at / bar) + 1) * bar, end = Math.min(to, line);
    let word = `${Math.trunc(at / bar) + 1}:${at % bar}:${end - at}:${note.pitch}:${note.velocity}`, more = '';
    if (note.pan !== 0) more += `;pan=${note.pan}`;
    if (note.fine !== 0) more += `;fine=${note.fine}`;
    if (parts) more += `;tie=${tie}`;
    let curve = at === from ? clipNotesCurveOf(note, grid, from, range) : '';
    if (curve.length > 0) more += `;pitchcurve=${curve}`;
    words.push(word + more);
    at = end;
  }

  return words.join(' ');
}

// The pitches after the start as a curve; empty when the pitch stays.
export function clipNotesCurveOf(note, grid, from, range) {
  let places = [];
  let cents = [];
  let moves = false;
  for (let i = 0; i < note.places.length; i++) {
    let place = Math.min(ClipNotes.MostPlace, Math.max(0, grid.microOf(note.places[i]) - grid.microOfTick(from)));
    let value = Math.min(range * 100, Math.max(-range * 100, note.cents[i]));
    moves = moves || value !== 0;
    let end = places.length - 1;
    if (end >= 0 && places[end] >= place) cents[end] = value;
    else {
      places.push(place);
      cents.push(value);
    }
  }

  if (!moves) return '';
  clipNotesThin(places, cents);
  return clipNotesWrite(places, cents);
}

export function clipNotesWrite(places, cents) {
  let points = [];
  for (let i = 0; i < places.length; i++) points.push(`${clipNotesBeats(places[i])}:${cents[i]}`);
  return `auto(${points.join(',')})`;
}

// Takes out the point that says least, again and again, until the curve fits in a clip and every point says something. A line over 256
// points is first cut to pieces of that size, so the work stays small.
export function clipNotesThin(places, cents) {
  let step = Math.trunc(places.length / 256) + 1, kept = 0;
  for (let i = 0; i < places.length; i++) {
    if (i % step !== 0 && i !== places.length - 1) continue;
    places[kept] = places[i];
    cents[kept] = cents[i];
    kept++;
  }

  while (places.length > kept) {
    places.splice(places.length - 1, 1);
    cents.splice(cents.length - 1, 1);
  }

  while (places.length > 2) {
    let least = 1;
    let error = Number.MAX_VALUE;
    for (let i = 1; i < places.length - 1; i++) {
      let part = (places[i] - places[i - 1]) / (places[i + 1] - places[i - 1]);
      let off = Math.abs(cents[i] - (cents[i - 1] + (cents[i + 1] - cents[i - 1]) * part));
      if (off < error) {
        least = i;
        error = off;
      }
    }

    if (error > 0.5 && places.length <= ClipNotes.MostPoints && clipNotesWrite(places, cents).length <= ClipNotes.MostCurve) return;
    places.splice(least, 1);
    cents.splice(least, 1);
  }
}

// Millionths of a beat as a number without zeros at its end.
export function clipNotesBeats(micro) {
  let whole = `${Math.trunc(micro / 1_000_000)}`, rest = `${micro % 1_000_000 + 1_000_000}`.slice(1, 1 + 6);
  while (rest.length > 0 && rest[rest.length - 1] === '0') rest = rest.slice(0, rest.length - 1);
  return rest.length === 0 ? whole : `${whole}.${rest}`;
}
