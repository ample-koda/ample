// What the tempo lane and the tempo box show and ask for, without a page: the later tempos and meters of a song as chips on the bars, which of them is in force
// at a place, and the text of an entry that was moved or changed. The song is written by the server (TimelineEdits); this makes no edits. Pure.
import { entryText, inOrder, tempoAt, tempoText } from './song-timeline.mjs';

const beatsIn = (entry) => entry.beat.numerator / entry.beat.denominator - 1;

/** Where an entry begins, as a bar with a fraction. */
export const placeOf = (places, entry) => (beatsIn(entry) === 0 ? entry.bar : places.barsOfQuarters(places.quartersAt(entry.bar) + beatsIn(entry)));

/** The later tempo or meter in force at a place, or null when the composition line gives it (SongTimeline.InForce). */
export function inForce(places, bar, kind) {
  const here = places.quartersAt(bar) + 1e-6;
  return inOrder(places.project.timeline ?? []).findLast((e) => e.kind === kind && places.quartersAt(e.bar) + beatsIn(e) <= here) ?? null;
}

/**
 * The chips of the lane, in the order of the song: the tempo and the meter the song starts with (entry null) and every later one.
 * place: where it begins; until: where a tempo that takes its time has arrived; label: what the chip says;
 * beside: whether another chip begins at the same place, so this one lies next to it.
 */
export function laneItems(places) {
  const project = places.project, [top, bottom] = [project.meterNumerator ?? 4, project.meterDenominator ?? 4];
  const first = [
    { kind: 'tempo', entry: null, place: 1, until: 1, label: numberText(places.tempo), tip: `The song starts at ${numberText(places.tempo)} BPM.` },
    { kind: 'meter', entry: null, place: 1, until: 1, label: `${top}/${bottom}`, tip: `The song starts in ${top}/${bottom}.` },
  ];
  const items = [...first, ...inOrder(project.timeline ?? []).map((entry) => {
    const place = placeOf(places, entry), glide = entry.over ? ` It gets there in ${entry.over} bar${entry.over === 1 ? '' : 's'}.` : '';
    return entry.kind === 'meter'
      ? { kind: 'meter', entry, place, until: place, label: `${entry.top}/${entry.bottom}`, tip: `${entry.top}/${entry.bottom} from bar ${entry.bar}.` }
      : { kind: 'tempo', entry, place, until: entry.over ? place + entry.over : place, label: tempoText(entry.tempo), tip: `${tempoText(entry.tempo)} BPM from bar ${entry.bar}.${glide}` };
  })];
  return items.map((item, i) => ({ ...item, beside: items.slice(0, i).some((other) => other.place === item.place) }));
}

/** What the tempo box says it changes, with the cursor in a bar. */
export function tempoBoxTip(places, bar) {
  const entry = inForce(places, bar, 'tempo');
  return entry ? `The tempo in bar ${bar}: this changes "${entryText(entry)}".` : `The tempo in bar ${bar}: this changes the tempo the song starts with.`;
}

/** The number the tempo box shows for a bar: the tempo written there, not the one halfway to it. */
export function tempoBoxValue(places, bar) {
  const entry = inForce(places, bar, 'tempo');
  return entry ? tempoText(entry.tempo) : numberText(places.tempo);
}

/** The text of an entry at another bar (its beat stays), or null when nothing changes. */
export function movedText(entry, bar) {
  const to = Math.min(65536, Math.max(1, Math.round(bar)));   // SongTimeline.LastBar
  return to === entry.bar ? null : entryText({ ...entry, bar: to });
}

/** The text of a tempo as the dialog gives it; entry: the one that is changed, or null for a new one. */
export const tempoEntryText = ({ tempo, bar, over = 0, entry = null }) => entryText({ ...tempoAt(bar, tempo, { over }), beat: entry?.beat ?? { numerator: 1, denominator: 1 } });

/** A meter as it is typed: 7/8 as [7, 8], or null when there is no such meter. */
export function readMeter(text) {
  const m = /^\s*(\d{1,2})\s*\/\s*(\d{1,2})\s*$/.exec(text ?? '');
  const top = Number(m?.[1]), bottom = Number(m?.[2]);
  return m && top >= 1 && top <= 16 && [2, 4, 8, 16].includes(bottom) ? [top, bottom] : null;
}

const numberText = (value) => String(Math.round(value * 10000) / 10000);
