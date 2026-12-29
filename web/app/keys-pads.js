// The tab Pads of the keyboard dock (M25, contract part 8): the pads of a device as they lie on it, and which drum each plays. Click a pad and then a drum, or drag a drum on a pad. @ample:pads
import { el, showMenu } from './ui.js';
import { S, subscribe, subscribeSelection, undo } from './store.js';
import { devices } from './midi-devices.js';
import { drums } from './keys-drums.js';
import { player } from './keys-play.js';
import { midiActive, onMidiRaw } from './midi-hub.js';
import { mappings } from './midi-learn.js';
import { FAMILIES, TWO_BY_EIGHT, VOICES, drumOf, padNote } from '../lib/pad-map.mjs';
import { loadedText, padsFor, readPreset, writePads } from '../lib/midi-presets.mjs';
import { EXTENSIONS, MISSING, PAD_COLOURS, isOwnOnly, isPlayed, padSounds, soundName } from '../lib/pad-sounds.mjs';
import { removePadSound, usePadSound } from './pad-sound-files.js';
import { readLive } from '../lib/midi-message.mjs';
import { pitchLabel } from '../lib/lite-grid.mjs';
import { padGrid } from './controls/pad-grid.js';
import { UNDO_MS, inlineMessage } from './controls/inline-message.js';
import { openPreset, savePreset } from './midi-preset-files.js';

const NAMES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'], pitchName = (note) => `${NAMES[note % 12]}${Math.floor(note / 12) - 1}`;
const button = (text, onclick, title = '') => el('button', { type: 'button', className: 'mc-button', textContent: text, title, onclick });

export function padsTab() {
  const message = inlineMessage(), title = el('strong'), layout = el('span', { className: 'mc-note' }), line = el('output', { className: 'mc-note' });
  const choices = el('div', { className: 'mc-drums', role: 'group', 'aria-label': 'Drums' });
  let picked = null, others = new Set(), values = { velocity: null, pressure: null };   // picked: a drum that waits for its pad
  // the block that holds sound files only has no kit of its own: the pads are those of the General MIDI kit
  const name = () => drums.name() ?? '', isKit = () => drums.name() !== null && !isOwnOnly(drums.block());
  const kit = () => devices.kitKey(name()), map = () => devices.padsOf(kit());
  const all = () => [...TWO_BY_EIGHT, ...[...others].map((note) => ({ place: `${note}`, note }))];
  const say = (text, undo) => message.show('done', text, { action: undo ? 'Undo' : null, act: undo ?? undefined, until: UNDO_MS });
  const keep = (next, text) => { const old = map(), of = kit(); devices.setPads(of, next); say(text, () => devices.setPads(of, old)); };
  function give(i, drum) {   // drum: the id of a button below
    const pad = all()[i], to = isKit() && !/^\d+$/.test(drum) ? { drum } : { pitch: Number(drum) }, next = { ...map(), [pad.note]: to };
    if (padNote(next, pad.note) === pad.note) delete next[pad.note];   // its own drum is no mapping
    picked = null;
    keep(next, `Pad ${pad.place} plays ${nameOf(drum)}.`);
  }
  const reset = (i) => { const pad = all()[i], next = { ...map() }; if (!next[pad.note]) return; delete next[pad.note]; keep(next, `Pad ${pad.place} plays its own drum.`); };
  const isOwn = (drum) => /^\d+$/.test(drum) && ownName(Number(drum)) !== null;   // a drum of the kit has a name, a sound file its note
  const nameOf = (drum) => (isOwn(drum) ? ownName(Number(drum)) : isKit() ? drum : pitchLabel(Number(drum)));
  const ownName = (note) => (drums.isGone(note) ? MISSING : soundName(drums.block(), note));
  /** The note of the pad's own sound, or null when it plays a drum of the kit. */
  const ownPitch = (note) => { const plays = padNote(map(), note); return padSounds(drums.block()).some((one) => one.pitch === plays) ? plays : null; };

  // ---- a sound file on a pad ----
  let adding = false;
  /** A change of the song and of the pads together: one Undo for both. */
  function withSong(text, kitNow, change) {
    const before = devices.padsOf(kitNow), after = S.doc?.text;
    change();
    say(text, async () => {
      if (S.doc?.text !== after) { message.show('info', 'The song changed since. Undo in the editor goes back step by step.'); return; }
      await undo(); devices.setPads(kitNow, before);
    });
  }
  async function useFiles(i, files) {
    if (adding || !files.length) return;
    if (files.length > 1) { message.show('info', 'A pad takes one file.', { until: UNDO_MS }); return; }
    const [file] = files, pad = all()[i], node = drums.block(), from = kit(), own = ownPitch(pad.note);
    // the sound of this pad alone makes room for the new one; one that another pad or the pattern of the song plays too stays
    const takes = own !== null && !isPlayed(node, own) && Object.values(map()).filter((to) => to.pitch === own).length === 1 ? own : null;
    adding = true; picked = null; message.show('info', `Adding ${file.name}…`); paint();
    try {
      const made = await usePadSound(file, node, takes, Object.values(map()).map((to) => to.pitch));
      const now = devices.kitKey(made.block);
      if (!node) devices.copyKit(from, now);   // the pads of the General MIDI kit keep their drums on the new block
      withSong(`Pad ${pad.place} plays ${made.name}.`, now, () => devices.setPads(now, { ...devices.padsOf(now), [pad.note]: { pitch: made.pitch } }));
    } catch (error) { message.show('error', error.message || String(error)); } finally { adding = false; paint(); }
  }
  async function removeSound(i) {
    const pitch = ownPitch(all()[i].note), node = drums.block(), of = kit();
    if (pitch === null || adding) return;
    const called = ownName(pitch);
    if (!await removePadSound(node, pitch)) return;
    // every pad that played it has the drum of its own note again
    const left = Object.fromEntries(Object.entries(devices.padsOf(of)).filter(([, to]) => to.pitch !== pitch));
    withSong(`${called === MISSING ? 'The sound' : called} is removed. Its file stays in the project.`, of, () => devices.setPads(of, left));
  }
  const file = el('input', { type: 'file', accept: EXTENSIONS.join(','), hidden: true, 'aria-label': 'Sound of the pad' });
  file.onchange = () => { const files = [...file.files]; file.value = ''; useFiles(grid.selected, files); };
  const chooseSound = (i) => { grid.selected = i; file.click(); };
  function colourPad(i, id) {
    const { note } = all()[i], next = { ...devices.coloursOf(kit()) };
    if (id) next[note] = id; else delete next[note];
    devices.setColours(kit(), next);
  }
  const COLOURS = [['', 'By kind of drum'], ...PAD_COLOURS];
  const colour = el('select', { className: 'vkb-mode', 'aria-label': 'Colour of the pad' }, COLOURS.map(([id, name]) => el('option', { value: id, textContent: name })));
  colour.onchange = () => colourPad(grid.selected, colour.value);
  const soundButton = button('Choose sound…', () => chooseSound(grid.selected), 'A sound file for the chosen pad; or drop one on a pad');
  const removeButton = button('Back to the standard sound', () => removeSound(grid.selected));
  const listen = (i) => { const note = padNote(map(), all()[i].note); player.on(note, 100, 10); setTimeout(() => player.off(note, 10), 200); };

  let grid = null;
  const area = el('div', { className: 'mc-pad-area' });
  function makeGrid() {
    const chosen = grid?.selected ?? 8;
    grid = padGrid(all(), {
      onPick(i) { if (picked !== null) give(i, picked); paint(); }, onDrop: give, onFiles: useFiles,
      onMenu: (i, event) => showMenu(event.clientX, event.clientY, [
        { label: 'Listen', fn: () => listen(i) }, { label: 'Choose sound…', fn: () => chooseSound(i) },
        ...(ownPitch(all()[i].note) === null ? [] : [{ label: 'Back to the standard sound', fn: () => removeSound(i) }]),
        { label: 'Colour', children: COLOURS.map(([id, name]) => ({ label: name, fn: () => colourPad(i, id) })) },
        { label: 'MIDI Learn: next block', fn: () => mappings.learn({ command: 'nextBlock' }) }, { label: 'Reset this pad', fn: () => reset(i) },
      ], { plan: 'plain' }),
    });
    grid.selected = Math.min(chosen, all().length - 1);
    grid.addEventListener('keydown', (event) => { if (event.key === 'Delete') { event.preventDefault(); reset(grid.selected); } });
    area.replaceChildren(grid);
  }
  const drumButton = (id, text) => {
    const one = el('button', { type: 'button', className: 'mc-drum', textContent: text, draggable: true, 'data-drum': String(id) });
    one.onclick = () => {
      if (picked === String(id)) picked = null;
      else if (picked === null && chosenByHand) give(grid.selected, String(id));   // the pad that was clicked takes it
      else picked = String(id);
      paint();
    };
    one.ondragstart = (event) => event.dataTransfer.setData('text/plain', String(id));
    return one;
  };
  let chosenByHand = false;
  area.addEventListener('pointerdown', () => { chosenByHand = true; }); area.addEventListener('keydown', () => { chosenByHand = true; });
  let shown = '';
  function paint() {
    title.textContent = isKit() ? `Kit: ${name()}` : `Kit: General MIDI kit${name() ? ` + ${name()}` : ''}`;
    layout.textContent = midiActive() ? '2 x 8 pads' : '2 x 8 pads, no pads connected';
    if (!name() && message.hidden) line.dataset.kit = 'No drums in this song. The pads play the General MIDI kit. '; else delete line.dataset.kit;
    const sounds = padSounds(drums.block()), notes = sounds.map(({ pitch }) => pitch), list = JSON.stringify([isKit(), sounds, notes.filter(drums.isGone)]);
    if (shown !== list) {
      shown = list;
      const general = FAMILIES.map(([family, some]) => el('span', { className: 'mc-family' }, [
        el('span', { className: 'mc-label', textContent: family }), ...some.map(([note, called]) => drumButton(note, called)),
      ]));
      choices.replaceChildren(...(isKit() ? VOICES.map(([voice]) => drumButton(voice, voice)) : general), ...notes.map((pitch) => drumButton(pitch, ownName(pitch))));
      if (notes.length) drums.prepare(notes).then(paint);   // they sound at the first hit, and a file that is gone is seen
    }
    const now = map();
    all().forEach((pad, i) => {
      const drum = drumOf(now, pad.note, isKit(), ownName);
      grid.face(i, {
        drum: drum ?? '', note: pitchName(pad.note), own: Boolean(now[pad.note]), silent: drum === null || drum === MISSING, missing: drum === MISSING, waiting: picked !== null && i === grid.selected,
        colour: devices.padLook(pad.note).colour,
      });
    });
    for (const one of choices.querySelectorAll('.mc-drum')) one.setAttribute('aria-pressed', String(one.dataset.drum === picked));
    const pad = all()[grid.selected], drum = drumOf(now, pad.note, isKit(), ownName);
    colour.value = devices.coloursOf(kit())[pad.note] ?? ''; removeButton.disabled = ownPitch(pad.note) === null; soundButton.disabled = adding;
    const plays = `Pad ${pad.place} plays ${drum ?? 'nothing in this kit'}. Note ${pitchName(pad.note)} (${pad.note}).`;
    line.textContent = `${line.dataset.kit ?? ''}${picked !== null ? `Hit or click the pad that plays ${nameOf(picked)}.` : plays}${
      values.velocity === null ? '' : ` Velocity ${values.velocity}${values.pressure ? `, pressure ${values.pressure}` : ''}.`}`;
  }
  const resetAll = async () => {
    const count = Object.keys(map()).length;
    if (!count) { say('Every pad plays its own drum.'); return; }
    const question = `Reset ${count} ${count === 1 ? 'pad' : 'pads'} of ${isKit() ? name() : 'the General MIDI kit'}?`;
    message.show('warning', question, { action: 'Reset', act: () => keep({}, 'The pads play their own drums.'), cancel: true });
  };
  const load = async () => {
    const text = await openPreset();
    if (text === null) return;
    const preset = readPreset(text);
    if (preset.kind !== 'pads') { message.show('error', preset.error === 'newer version' ? 'This preset is of a newer AMPLE.' : 'This is no pad preset of AMPLE.'); return; }
    const { pads, used } = padsFor(preset.items, isKit() ? VOICES.map(([voice]) => voice) : null);
    keep(pads, loadedText(used, preset.total, 'pads'));
  };
  const save = () => {
    const items = Object.entries(map()).map(([note, to]) => ({ note: Number(note), ...to }));
    savePreset(`${isKit() ? name() : 'general-midi'}.pads.json`, writePads({ name: isKit() ? name() : 'General MIDI kit', layout: 'launchkey-mini-37', items }));
  };
  const element = el('div', { className: 'mc-panel mc-padsheet' }, [
    el('div', { className: 'mc-toolbar' }, [
      title, layout, el('i', { className: 'mc-space' }), button('Load preset', load), button('Save preset', save), button('Reset pads', resetAll),
    ]), message, area, el('div', { className: 'mc-toolbar' }, [
      soundButton, removeButton, el('label', { className: 'keys-choice' }, [el('span', { textContent: 'Colour' }), colour]), file,
    ]), choices, line,
  ]);
  // a pad that is hit is chosen, lights, and takes the drum that waits
  const stopRaw = onMidiRaw((port, bytes, out) => {
    if (out || !element.isConnected || element.hidden) return;
    const heard = readLive(bytes);
    if (!heard || heard.channel !== 10 || !['on', 'off', 'pressure'].includes(heard.kind)) return;
    let i = all().findIndex((pad) => pad.note === heard.number);
    if (i < 0 && heard.kind === 'on') { others.add(heard.number); makeGrid(); i = all().findIndex((pad) => pad.note === heard.number); }   // a pad outside the sixteen
    if (heard.kind === 'on') { values = { velocity: heard.value, pressure: null }; grid.selected = i; grid.hit(i, heard.value); if (picked !== null) give(i, picked); }
    else if (heard.kind === 'pressure') { values.pressure = heard.value; grid.press(i, heard.value); } else grid.release(i);
    paint();
  });
  makeGrid(); paint();
  const stops = [stopRaw, devices.onChange(paint), subscribe(paint), subscribeSelection(paint), drums.onChange(paint)];
  return { element, dispose: () => stops.forEach((stop) => stop?.()) };
}
