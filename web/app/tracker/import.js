// The question for a tracker module that is dropped, picked or put in a song: what it is, and what is done with it. Nothing is written before the button. The same dialog is in
// the Studio and in Remix; what a choice does is up to the page. The twin of src/Ample.Serendipity/Tracker/TrackerImportWindow.cs. @ample:tracker-import
import { choicesFor, describeModule, describeSubsong, factsOf, IMPORT_MODES } from '../../lib/tracker-host/import-model.mjs';
import { TrackerReading } from '../../lib/tracker-host/reading.mjs';
import { choiceRow, shell } from './dialogs.js';
import { el } from './dom.js';
import { line } from './parts.js';

const LANES = [['none', 'One output: the mix'], ['channels', 'A lane for every channel (up to 8)'], ['instruments', 'A lane for every instrument (up to 8)']];
let made = 0;

/** What a module holds, read away from the page. It throws when the file is no module or is damaged. */
export async function readModule(bytes, name, signal = null) {
  const reading = new TrackerReading(async () => null);
  try {
    const load = await reading.moduleFile(bytes, name, signal);
    if (!load.module) throw new Error(load.message);
    return { module: load.module, facts: factsOf(load, signal) };
  } finally { reading.close(); }
}

function select(name, options) {
  return el('select', { 'aria-label': name }, options.map(([value, text]) => el('option', { value, textContent: text })));
}

/** A box with a tick and its words; the words are a label, because the box is a plain input. */
function tick(name, text) {
  const box = el('input', { type: 'checkbox', 'aria-label': name });
  return { box, element: el('label', { className: 'tktick' }, [box, el('span', { textContent: text })]) };
}

/**
 * Asks what is done with a module. modes: the ids that this page can do; song: the name of the open song, or null; onlyNew: this page always makes a new song; extras: whether the
 * page has the lanes and FLAC. Gives { mode, subsong ('all' or a number from 1), lanes, takeTempo, inline, flac, newSong }, or null when it is cancelled.
 */
export async function askImport(file, facts, { song = null, modes = IMPORT_MODES.map((m) => m.id), onlyNew = false, extras = true } = {}) {
  const group = `tkimport-${++made}`, radios = [];
  const radio = (set, value, title, more, checked) => {
    const input = el('input', { type: 'radio', name: `${group}-${set}`, value, checked, 'aria-label': title });
    radios.push(input);
    return el('label', { className: 'tkchoose' }, [input, el('span', {}, [el('b', { textContent: title }), ...(more ? [el('small', { textContent: more })] : [])])]);
  };
  const of = (set) => radios.find((r) => r.name === `${group}-${set}` && r.checked)?.value;
  const inline = tick('Keep the text in the song', 'Keep the text in the song instead of in a file'), flac = tick('Samples as FLAC', 'Samples as FLAC files instead of WAV');
  const tempo = tick('Take the tempo of the module', 'Give the song the tempo and the meter of the module');
  const kinds = IMPORT_MODES.filter((m) => modes.includes(m.id)).flatMap((m, i) => [
    radio('mode', m.id, m.title, m.more, i === 0), ...(m.id === 'edit' && extras ? [el('div', { className: 'tkunder' }, [inline.element, flac.element])] : []),
  ]);
  const places = onlyNew ? [] : [
    radio('song', 'open', song ? `Into ${song}` : 'Into the open song (open a song first)', '', Boolean(song)), radio('song', 'new', 'Into a new song', '', !song),
  ];
  const subsong = select('Song in the module', [...facts.subsongs.map((s) => [String(s.number), describeSubsong(s)]),
    ...(facts.subsongs.length > 1 && extras ? [['all', 'All of them, a block for each']] : [])]);
  const lanes = select('Outputs', LANES);
  const below = el('div', { className: 'tkfields one' }, [
    ...places, ...(facts.subsongs.length > 1 ? [choiceRow('Song in the module', subsong)] : []), ...(extras ? [choiceRow('Outputs', lanes)] : []), ...(onlyNew ? [] : [tempo.element]),
  ]);
  const ok = el('button', { type: 'button', className: 'primary', textContent: 'Import' }), cancel = el('button', { type: 'button', textContent: 'Cancel' });
  const follow = () => {
    const can = choicesFor(of('mode'), of('song') === 'open');
    for (const r of radios.filter((x) => x.name === `${group}-song`)) r.disabled = !can.song || (r.value === 'open' && !song);
    subsong.disabled = !can.subsong;
    lanes.disabled = !can.lanes;
    tempo.box.disabled = !can.takeTempo;   // a new song has the tempo of the module anyway
    inline.box.disabled = !can.inline;
    flac.box.disabled = !can.flac;
    ok.textContent = can.button;
  };
  for (const r of radios) r.onchange = follow;
  follow();
  const window = shell('Import a tracker module', [...describeModule(file, facts).map((text) => line(text)), ...kinds, below], [ok, cancel], true);
  ok.onclick = () => {
    const mode = of('mode'), can = choicesFor(mode, of('song') === 'open');
    window.close({
      mode, subsong: subsong.value === 'all' ? 'all' : Number(subsong.value), lanes: can.lanes ? lanes.value : 'none', takeTempo: can.takeTempo && tempo.box.checked,
      inline: can.inline && inline.box.checked, flac: can.flac && flac.box.checked, newSong: onlyNew || of('song') !== 'open',
    });
  };
  cancel.onclick = () => window.close(null);
  radios[0].focus();
  return (await window.ended) ?? null;
}
